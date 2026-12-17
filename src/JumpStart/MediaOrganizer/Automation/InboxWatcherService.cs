using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using JumpStart.Configuration;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Scanner;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Watches the inbox while automatic organization is on (ARCHITECTURE §7). A <see cref="FileSystemWatcher"/> reports
/// new and changed video files, and a full scan every ten minutes finds what the watcher missed. Event handlers only
/// queue paths; one worker checks each file with <see cref="InboxPipeline"/>. When the setting is off, or no inbox is
/// configured, the service watches nothing.
/// </summary>
public sealed partial class InboxWatcherService : BackgroundService
{
    private static readonly TimeSpan _scanInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan _tick = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _startRetryDelay = TimeSpan.FromSeconds(30);

    private readonly IPluginConfigurationAccessor _configuration;
    private readonly InboxWorkChannel _queue;
    private readonly InboxPipeline _pipeline;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InboxWatcherService> _logger;
    private readonly HashSet<string> _videoExtensions;
    private readonly MediaScanner _scanner;

    private FileSystemWatcher? _watcher;
    private string? _activeRoot;
    private DateTimeOffset _nextScanAt;
    private DateTimeOffset _nextStartAttemptAt;
    private int _scanRequested;

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxWatcherService"/> class.
    /// </summary>
    /// <param name="configuration">Configuration accessor; read on every tick.</param>
    /// <param name="queue">Work queue.</param>
    /// <param name="pipeline">Stability pipeline.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="logger">Logger.</param>
    public InboxWatcherService(
        IPluginConfigurationAccessor configuration,
        InboxWorkChannel queue,
        InboxPipeline pipeline,
        TimeProvider timeProvider,
        ILogger<InboxWatcherService> logger)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        var options = new NamingOptions();
        _videoExtensions = new HashSet<string>(options.VideoFileExtensions, StringComparer.OrdinalIgnoreCase);
        _scanner = new MediaScanner(options);
    }

    /// <summary>Gets the inbox currently being watched, or null.</summary>
    public string? ActiveRoot => Volatile.Read(ref _activeRoot);

    /// <inheritdoc />
    public override void Dispose()
    {
        StopWatching();
        _watcher?.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var worker = ConsumeAsync(stoppingToken);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                Tick(stoppingToken);
                await Task.Delay(_tick, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Server shutdown.
        }
        finally
        {
            StopWatching();
        }

        await worker.ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Watching inbox {Root} for finished downloads")]
    private static partial void LogWatching(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped watching inbox {Root}")]
    private static partial void LogStopped(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot watch inbox {Root}; trying again later")]
    private static partial void LogWatchFailed(ILogger logger, Exception exception, string root);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Scanned inbox {Root}: {Count} videos")]
    private static partial void LogScanned(ILogger logger, string root, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Scanning inbox {Root} failed")]
    private static partial void LogScanFailed(ILogger logger, Exception exception, string root);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking inbox file {Path} failed")]
    private static partial void LogProcessFailed(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The inbox watcher lost events; the whole inbox will be scanned")]
    private static partial void LogEventsLost(ILogger logger, Exception exception);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing scan must not stop the inbox watcher or fault Jellyfin's hosted-service task.")]
    private void Tick(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var desired = DesiredRoot();
        if (!string.Equals(desired, _activeRoot, PathValidator.Comparison))
        {
            StopWatching();
            if (desired is not null && now >= _nextStartAttemptAt)
            {
                StartWatching(desired, now);
            }
        }

        var root = _activeRoot;
        if (root is null)
        {
            return;
        }

        if (now >= _nextScanAt || Interlocked.Exchange(ref _scanRequested, 0) == 1)
        {
            _nextScanAt = now + _scanInterval;
            try
            {
                var scan = _scanner.Scan(root, Math.Max(1, _configuration.Current.MaxScanFiles), cancellationToken);
                foreach (var video in scan.Videos)
                {
                    _queue.TryEnqueue(video.File.Path);
                }

                LogScanned(_logger, root, scan.Videos.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogScanFailed(_logger, ex, root);
            }
        }

        foreach (var path in _pipeline.TakeDue())
        {
            _queue.TryEnqueue(path);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "One file's failure is logged and must not stop the worker.")]
    private async Task ConsumeAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var path = await _queue.DequeueAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var root = _activeRoot;
                    if (root is not null && PathValidator.IsBelow(root, path))
                    {
                        await _pipeline.ProcessAsync(path, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogProcessFailed(_logger, ex, path);
                }
                finally
                {
                    _queue.Release(path);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Server shutdown.
        }
    }

    private string? DesiredRoot()
    {
        var config = _configuration.Current;
        if (!config.EnableAutomaticOrganization || string.IsNullOrWhiteSpace(config.InboxRootPath))
        {
            return null;
        }

        var root = PathValidator.Canonicalize(config.InboxRootPath);
        return root is not null && Directory.Exists(root) ? root : null;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A folder that cannot be watched is retried later and must not stop the service.")]
    private void StartWatching(string root, DateTimeOffset now)
    {
        try
        {
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += OnChanged;
            watcher.Changed += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            Volatile.Write(ref _activeRoot, root);
            _nextScanAt = now;
            LogWatching(_logger, root);
        }
        catch (Exception ex)
        {
            _nextStartAttemptAt = now + _startRetryDelay;
            LogWatchFailed(_logger, ex, root);
        }
    }

    private void StopWatching()
    {
        var watcher = Interlocked.Exchange(ref _watcher, null);
        if (watcher is not null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Created -= OnChanged;
            watcher.Changed -= OnChanged;
            watcher.Renamed -= OnRenamed;
            watcher.Error -= OnError;
            watcher.Dispose();
            LogStopped(_logger, _activeRoot ?? string.Empty);
        }

        if (Volatile.Read(ref _activeRoot) is not null)
        {
            Volatile.Write(ref _activeRoot, null);
            _pipeline.Clear();
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => Offer(e.FullPath);

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        // A downloader often renames "movie.mkv.part" to "movie.mkv" when it finishes.
        Offer(e.FullPath);
        if (Directory.Exists(e.FullPath))
        {
            Interlocked.Exchange(ref _scanRequested, 1);
        }
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        // Events were lost (buffer overflow): scan the whole inbox on the next tick.
        Interlocked.Exchange(ref _scanRequested, 1);
        LogEventsLost(_logger, e.GetException());
    }

    private void Offer(string path)
    {
        if (_videoExtensions.Contains(Path.GetExtension(path)))
        {
            _queue.TryEnqueue(path);
        }
        else if (IncompleteDownloadMarkers.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            // A marker such as "movie.mkv.part" appeared or went away: recheck the video it belongs to.
            var video = Path.ChangeExtension(path, null);
            if (_videoExtensions.Contains(Path.GetExtension(video)))
            {
                _queue.TryEnqueue(video);
            }
        }
    }
}
