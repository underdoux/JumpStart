using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// The approval gate of automatic mode. Finished downloads are collected, and once the inbox has been quiet for a
/// short while one plan is prepared for it and kept for the Organize tab. Nothing is moved here: this class has no
/// way to move a file, and every move still needs a person's approval through the executor. With a plan store, the
/// newest plan's summary and the files it covered are kept, so a restart neither loses the plan nor plans the same
/// unchanged files again.
/// </summary>
public sealed partial class InboxReviewService : BackgroundService, IStableFileHandler
{
    /// <summary>The name under which the plan store keeps this service's state.</summary>
    internal const string StateKey = "inbox";

    /// <summary>How long the inbox must be quiet after the last finished download before a plan is made.</summary>
    internal static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);

    /// <summary>How long to wait before trying again after planning failed.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);

    private const int MaxRememberedFiles = 10_000;
    private static readonly TimeSpan _tick = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly OrganizationPlanner _planner;
    private readonly PlanRegistry _plans;
    private readonly IFileProbe _probe;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InboxReviewService> _logger;
    private readonly IPlanStore? _store;
    private readonly SemaphoreSlim _restoreLock = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, FileSnapshot> _waiting = new(PathValidator.Comparer);
    private readonly Dictionary<string, FileSnapshot> _planned = new(PathValidator.Comparer);
    private DateTimeOffset _lastArrival;
    private DateTimeOffset _retryAt;
    private InboxReviewState? _latest;
    private string? _lastError;
    private volatile bool _restored;

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxReviewService"/> class.
    /// </summary>
    /// <param name="planner">The read-only planner.</param>
    /// <param name="plans">The registry the Organize tab approves items from.</param>
    /// <param name="probe">Reads a file's size and modification time.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="store">Keeps the newest plan's summary across a restart, or null to keep it in memory only.</param>
    public InboxReviewService(OrganizationPlanner planner, PlanRegistry plans, IFileProbe probe, TimeProvider timeProvider, ILogger<InboxReviewService> logger, IPlanStore? store = null)
    {
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _store = store;
        _restored = store is null;
    }

    /// <summary>Gets how many finished downloads are not yet in a prepared plan.</summary>
    public int WaitingCount
    {
        get
        {
            lock (_gate)
            {
                return _waiting.Count;
            }
        }
    }

    /// <summary>Gets the newest prepared plan, or null before the first one.</summary>
    public InboxReviewState? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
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

    /// <summary>Lists the finished downloads that are not yet in a prepared plan, by path.</summary>
    /// <returns>A copy of the waiting paths.</returns>
    public IReadOnlyList<string> GetWaitingPaths()
    {
        lock (_gate)
        {
            return [.. _waiting.Keys.Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Reads back the newest prepared plan's summary and the files it covered, once, after a restart. Until the
    /// database is ready this does nothing and is tried again on the next call.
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

            var memory = Read(await store.GetReviewStateAsync(StateKey, cancellationToken).ConfigureAwait(false));
            if (memory is not null)
            {
                lock (_gate)
                {
                    // A plan prepared since the restart is newer than the stored one.
                    _latest ??= memory.Latest;
                    foreach (var file in memory.Planned)
                    {
                        var snapshot = new FileSnapshot(file.Length, file.LastWriteTimeUtc, false);
                        if (!_planned.TryAdd(file.Path, snapshot))
                        {
                            continue;
                        }

                        // The startup scan may already have offered a file the stored plan covers; unchanged, it
                        // needs no new plan.
                        if (_waiting.TryGetValue(file.Path, out var waiting) && SameFile(waiting, snapshot))
                        {
                            _waiting.Remove(file.Path);
                        }
                    }
                }
            }

            _restored = true;
        }
        finally
        {
            _restoreLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task HandleAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await RestoreAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = _probe.Probe(path);
        if (snapshot is null)
        {
            return;
        }

        lock (_gate)
        {
            // The full inbox scan offers every file again; one already in a prepared plan and unchanged since
            // does not need another plan.
            if (_planned.TryGetValue(path, out var planned) && SameFile(planned, snapshot))
            {
                return;
            }

            _waiting[path] = snapshot;
            _lastArrival = _timeProvider.GetUtcNow();
            _retryAt = DateTimeOffset.MinValue;
        }

        LogWaiting(_logger, path);
    }

    /// <summary>
    /// Prepares one plan for the inbox when finished downloads are waiting and the inbox has been quiet for
    /// <see cref="QuietPeriod"/>. Never moves anything.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when a plan was prepared.</returns>
    public Task<bool> PrepareIfDueAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, FileSnapshot> batch;
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_waiting.Count == 0 || now < _lastArrival + QuietPeriod || now < _retryAt)
            {
                return Task.FromResult(false);
            }

            batch = new Dictionary<string, FileSnapshot>(_waiting, PathValidator.Comparer);
        }

        return PrepareAsync(batch, now, cancellationToken);
    }

    /// <summary>
    /// Prepares an inbox plan now, whether or not downloads are waiting, for the scheduled task. Never moves anything.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The prepared plan's summary.</returns>
    /// <exception cref="InvalidOperationException">The inbox could not be planned; the message is safe to show.</exception>
    public async Task<InboxReviewState> PrepareNowAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, FileSnapshot> batch;
        lock (_gate)
        {
            batch = new Dictionary<string, FileSnapshot>(_waiting, PathValidator.Comparer);
        }

        if (!await PrepareAsync(batch, _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(LastError ?? "The inbox could not be planned.");
        }

        return Latest!;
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

    private static bool SameFile(FileSnapshot a, FileSnapshot b)
        => a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;

    private static InboxReviewMemory? Read(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<InboxReviewMemory>(json, _json);
        }
        catch (JsonException)
        {
            // Written by another build: forget it. The startup scan plans the inbox again.
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Inbox file {Path} has finished arriving and will be planned for your approval; it was not moved")]
    private static partial void LogWaiting(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Prepared an inbox plan for {NewFiles} new file(s): {Ready} ready, {Review} to review, {Blocked} blocked. Nothing moves until it is approved on the Organize tab")]
    private static partial void LogPrepared(ILogger logger, int newFiles, int ready, int review, int blocked);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Preparing the inbox plan failed; it will be tried again later")]
    private static partial void LogPlanFailed(ILogger logger, Exception exception);

    private string WriteLocked()
        => JsonSerializer.Serialize(
            new InboxReviewMemory(_latest, [.. _planned.Select(pair => new PlannedFile(pair.Key, pair.Value.Length, pair.Value.LastWriteTimeUtc))]),
            _json);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed plan is reported on the dashboard and retried later; it must not stop automatic mode.")]
    private async Task<bool> PrepareAsync(Dictionary<string, FileSnapshot> batch, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await RestoreAsync(cancellationToken).ConfigureAwait(false);
        Core.Models.OrganizationPlan plan;
        try
        {
            plan = await _planner.PlanConfiguredRootAsync(OrganizerRootKind.Inbox, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = ex is InvalidOperationException or System.IO.IOException
                ? ex.Message
                : "The inbox could not be planned. See the server log for details.";
            lock (_gate)
            {
                _lastError = message;
                _retryAt = now + RetryDelay;
            }

            LogPlanFailed(_logger, ex);
            return false;
        }

        await _plans.StoreAsync(plan, cancellationToken).ConfigureAwait(false);
        var state = new InboxReviewState(
            plan.Id,
            plan.CreatedAt,
            batch.Count,
            plan.Items.Count(item => item.Status == PlanItemStatus.Ready),
            plan.Items.Count(item => item.Status == PlanItemStatus.RequiresReview),
            plan.Items.Count(item => item.Status == PlanItemStatus.Blocked));
        string stateJson;
        lock (_gate)
        {
            if (_planned.Count + batch.Count > MaxRememberedFiles)
            {
                _planned.Clear();
            }

            foreach (var (path, snapshot) in batch)
            {
                // A file that changed while the plan was being made waits for the next plan.
                if (_waiting.TryGetValue(path, out var current) && SameFile(current, snapshot))
                {
                    _waiting.Remove(path);
                }

                _planned[path] = snapshot;
            }

            _latest = state;
            _lastError = null;
            stateJson = WriteLocked();
        }

        if (_store is not null)
        {
            await _store.SaveReviewStateAsync(StateKey, stateJson, cancellationToken).ConfigureAwait(false);
        }

        LogPrepared(_logger, batch.Count, state.ReadyCount, state.ReviewCount, state.BlockedCount);
        return true;
    }

    /// <summary>What is kept across a restart.</summary>
    /// <param name="Latest">The newest prepared plan's summary.</param>
    /// <param name="Planned">The files covered by prepared plans, as they were when planned.</param>
    internal sealed record InboxReviewMemory(InboxReviewState? Latest, IReadOnlyList<PlannedFile> Planned);

    /// <summary>A file a prepared plan covered.</summary>
    /// <param name="Path">The file's path.</param>
    /// <param name="Length">Its size when planned.</param>
    /// <param name="LastWriteTimeUtc">Its modification time when planned.</param>
    internal sealed record PlannedFile(string Path, long Length, DateTimeOffset LastWriteTimeUtc);
}
