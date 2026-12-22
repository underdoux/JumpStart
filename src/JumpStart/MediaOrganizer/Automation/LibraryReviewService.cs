using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Plans films and episodes that Jellyfin has added to a library root, for approval on the Organize tab. Items are
/// collected while Jellyfin scans, and once no item has arrived for a short while one plan is prepared per root,
/// covering only the added items. Nothing is moved here: this class has no way to move a file. With a plan store,
/// each root's newest plan summary is kept across a restart. Runs only while <see cref="PluginConfiguration.EnableLibraryItemPlanning"/> is on.
/// </summary>
public sealed partial class LibraryReviewService : BackgroundService
{
    /// <summary>The name under which the plan store keeps this service's state.</summary>
    internal const string StateKey = "library";

    /// <summary>How long no item may arrive before a plan is made. Jellyfin adds items one by one during a scan.</summary>
    internal static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(60);

    /// <summary>How long to wait before trying again after planning failed.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);

    private const int MaxWaitingItems = 10_000;
    private static readonly TimeSpan _tick = TimeSpan.FromSeconds(5);
    private static readonly OrganizerRootKind[] _libraryRoots = [OrganizerRootKind.Movies, OrganizerRootKind.Tv, OrganizerRootKind.Anime];
    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly OrganizationPlanner _planner;
    private readonly PlanRegistry _plans;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LibraryReviewService> _logger;
    private readonly IPlanStore? _store;
    private readonly SemaphoreSlim _restoreLock = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<OrganizerRootKind, HashSet<string>> _waiting = [];
    private readonly Dictionary<OrganizerRootKind, LibraryReviewState> _latest = [];
    private DateTimeOffset _lastArrival;
    private DateTimeOffset _retryAt;
    private string? _lastError;
    private volatile bool _restored;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryReviewService"/> class.
    /// </summary>
    /// <param name="planner">The read-only planner.</param>
    /// <param name="plans">The registry the Organize tab approves items from.</param>
    /// <param name="configuration">Plugin configuration.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="store">Keeps the newest plan summaries across a restart, or null to keep them in memory only.</param>
    public LibraryReviewService(OrganizationPlanner planner, PlanRegistry plans, IPluginConfigurationAccessor configuration, TimeProvider timeProvider, ILogger<LibraryReviewService> logger, IPlanStore? store = null)
    {
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _store = store;
        _restored = store is null;
    }

    /// <summary>Gets how many added items are not yet in a prepared plan.</summary>
    public int WaitingCount
    {
        get
        {
            lock (_gate)
            {
                return _waiting.Values.Sum(paths => paths.Count);
            }
        }
    }

    /// <summary>Gets a user-safe reason why the last attempt to prepare a plan failed, or null.</summary>
    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    /// <summary>Gets the newest prepared plan for each library root that has one.</summary>
    /// <returns>The prepared plans, in the order Movies, TV, Anime.</returns>
    public IReadOnlyList<LibraryReviewState> GetLatest()
    {
        lock (_gate)
        {
            return [.. _libraryRoots.Where(_latest.ContainsKey).Select(kind => _latest[kind])];
        }
    }

    /// <summary>
    /// Reads back each root's newest plan summary, once, after a restart. Until the database is ready this does
    /// nothing and is tried again on the next call.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the state is restored or cannot be restored yet.</returns>
    public async Task RestoreAsync(CancellationToken cancellationToken)
    {
        if (_restored || _store is not { IsAvailable: true } store)
        {
            return;
        }

        await _restoreLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_restored)
            {
                return;
            }

            var stored = Read(await store.GetReviewStateAsync(StateKey, cancellationToken).ConfigureAwait(false));
            lock (_gate)
            {
                foreach (var state in stored)
                {
                    // A plan prepared since the restart is newer than the stored one.
                    _latest.TryAdd(state.RootKind, state);
                }
            }

            _restored = true;
        }
        finally
        {
            _restoreLock.Release();
        }
    }

    /// <summary>
    /// Records a video Jellyfin has added. It is kept only when the setting is on and the file lies in a configured
    /// Movies, TV or Anime root; anything else (the inbox, other libraries) is ignored.
    /// </summary>
    /// <param name="path">The video's path as Jellyfin reports it.</param>
    /// <returns>True when the item will be planned.</returns>
    public bool Add(string? path)
    {
        var configuration = _configuration.Current;
        if (!configuration.EnableLibraryItemPlanning)
        {
            return false;
        }

        var canonical = PathValidator.Canonicalize(path);
        if (canonical is null)
        {
            return false;
        }

        var rootKind = RootOf(configuration, canonical);
        if (rootKind is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (WaitingCountLocked() >= MaxWaitingItems)
            {
                return false;
            }

            if (!_waiting.TryGetValue(rootKind.Value, out var paths))
            {
                paths = new HashSet<string>(PathValidator.Comparer);
                _waiting[rootKind.Value] = paths;
            }

            paths.Add(canonical);
            _lastArrival = _timeProvider.GetUtcNow();
            _retryAt = DateTimeOffset.MinValue;
        }

        return true;
    }

    /// <summary>
    /// Prepares one plan per library root for the waiting items once none has arrived for <see cref="QuietPeriod"/>.
    /// Never moves anything.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when every waiting root was planned.</returns>
    public async Task<bool> PrepareIfDueAsync(CancellationToken cancellationToken)
    {
        List<(OrganizerRootKind Kind, string[] Paths)> batch;
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_waiting.Count == 0 || now < _lastArrival + QuietPeriod || now < _retryAt)
            {
                return false;
            }

            batch = [.. _waiting.Select(pair => (pair.Key, pair.Value.ToArray()))];
        }

        var allPlanned = true;
        foreach (var (kind, paths) in batch)
        {
            allPlanned &= await PrepareRootAsync(kind, paths, now, cancellationToken).ConfigureAwait(false);
        }

        return allPlanned;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _restoreLock.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The loop must survive any single failure.")]
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RestoreAsync(stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await PrepareIfDueAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_tick, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Server shutdown.
        }
    }

    private static LibraryReviewState[] Read(string? json)
    {
        if (json is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<LibraryReviewState[]>(json, _json) ?? [];
        }
        catch (JsonException)
        {
            // Written by another build: forget it.
            return [];
        }
    }

    private static OrganizerRootKind? RootOf(PluginConfiguration configuration, string path)
    {
        var inbox = PathValidator.Canonicalize(configuration.InboxRootPath);
        if (inbox is not null && (PathValidator.IsBelow(inbox, path) || string.Equals(inbox, path, PathValidator.Comparison)))
        {
            return null;
        }

        foreach (var kind in _libraryRoots)
        {
            var root = PathValidator.Canonicalize(kind switch
            {
                OrganizerRootKind.Movies => configuration.MoviesRootPath,
                OrganizerRootKind.Tv => configuration.TvRootPath,
                _ => configuration.AnimeRootPath,
            });
            if (root is not null && PathValidator.IsBelow(root, path))
            {
                return kind;
            }
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Prepared a plan for {NewItems} item(s) Jellyfin added to the {Root} root: {Ready} ready, {Review} to review, {Blocked} blocked. Nothing moves until it is approved on the Organize tab")]
    private static partial void LogPrepared(ILogger logger, int newItems, OrganizerRootKind root, int ready, int review, int blocked);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{NewItems} item(s) Jellyfin added to the {Root} root are already organized")]
    private static partial void LogNothingToDo(ILogger logger, int newItems, OrganizerRootKind root);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Planning the items Jellyfin added to the {Root} root failed; it will be tried again later")]
    private static partial void LogPlanFailed(ILogger logger, Exception exception, OrganizerRootKind root);

    private int WaitingCountLocked() => _waiting.Values.Sum(paths => paths.Count);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed plan is reported on the dashboard and retried later; it must not stop the service.")]
    private async Task<bool> PrepareRootAsync(OrganizerRootKind kind, string[] paths, DateTimeOffset now, CancellationToken cancellationToken)
    {
        OrganizationPlan plan;
        try
        {
            plan = await _planner.PlanConfiguredRootItemsAsync(kind, paths, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = ex is InvalidOperationException or System.IO.IOException
                ? ex.Message
                : "The new library items could not be planned. See the server log for details.";
            lock (_gate)
            {
                _lastError = message;
                _retryAt = now + RetryDelay;
            }

            LogPlanFailed(_logger, ex, kind);
            return false;
        }

        await RestoreAsync(cancellationToken).ConfigureAwait(false);
        var ready = plan.Items.Count(item => item.Status == PlanItemStatus.Ready);
        var review = plan.Items.Count(item => item.Status == PlanItemStatus.RequiresReview);
        var blocked = plan.Items.Count(item => item.Status == PlanItemStatus.Blocked);
        var hasWork = ready + review + blocked > 0;
        if (hasWork)
        {
            // Keep the plan before the dashboard can see its summary, so it can always be opened.
            await _plans.StoreAsync(plan, cancellationToken).ConfigureAwait(false);
        }

        string? stateJson = null;
        lock (_gate)
        {
            if (_waiting.TryGetValue(kind, out var waiting))
            {
                waiting.ExceptWith(paths);
                if (waiting.Count == 0)
                {
                    _waiting.Remove(kind);
                }
            }

            _lastError = null;
            if (hasWork)
            {
                // A plan with nothing to do (for example the new path of a file Jump Start just moved) does not
                // replace one that still waits for approval.
                _latest[kind] = new LibraryReviewState(kind, plan.Id, plan.CreatedAt, paths.Length, ready, review, blocked);
                stateJson = JsonSerializer.Serialize(_libraryRoots.Where(_latest.ContainsKey).Select(root => _latest[root]).ToArray(), _json);
            }
        }

        if (!hasWork)
        {
            LogNothingToDo(_logger, paths.Length, kind);
            return true;
        }

        if (_store is not null && stateJson is not null)
        {
            await _store.SaveReviewStateAsync(StateKey, stateJson, cancellationToken).ConfigureAwait(false);
        }

        LogPrepared(_logger, paths.Length, kind, ready, review, blocked);
        return true;
    }
}
