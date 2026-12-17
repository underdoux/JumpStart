using System;
using System.Collections.Generic;
using System.IO;
using JumpStart.Configuration;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Decides whether a file in the inbox has finished arriving (ARCHITECTURE §7, "File stability").
/// A file is stable when no partial-download marker applies, its size and modification time stayed the same over
/// <see cref="PluginConfiguration.FileStabilityChecks"/> checks at least <see cref="PluginConfiguration.FileStabilityIntervalSeconds"/>
/// apart, <see cref="PluginConfiguration.FileSettleDelaySeconds"/> have passed since the last change, it is at least
/// <see cref="PluginConfiguration.MinimumVideoSizeMegabytes"/>, and no other program is writing it.
/// The monitor only reads; callers check the same path again until it is stable or gone.
/// </summary>
public sealed class FileStabilityMonitor
{
    private const long BytesPerMegabyte = 1024L * 1024L;

    private readonly IPluginConfigurationAccessor _configuration;
    private readonly IFileProbe _probe;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, Observation> _observations;
    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="FileStabilityMonitor"/> class.
    /// </summary>
    /// <param name="configuration">Configuration accessor; read on every check.</param>
    /// <param name="probe">Reads the file.</param>
    /// <param name="timeProvider">Clock.</param>
    public FileStabilityMonitor(IPluginConfigurationAccessor configuration, IFileProbe probe, TimeProvider timeProvider)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _observations = new Dictionary<string, Observation>(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    /// <summary>Gets the number of files currently being watched.</summary>
    public int TrackedCount
    {
        get
        {
            lock (_gate)
            {
                return _observations.Count;
            }
        }
    }

    /// <summary>
    /// Checks a file once and records what was seen.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>The verdict and when to look again.</returns>
    public FileStabilityResult Check(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var key = Path.GetFullPath(path);
        var config = _configuration.Current;
        var requiredChecks = Math.Max(1, config.FileStabilityChecks);
        var interval = TimeSpan.FromSeconds(Math.Max(0, config.FileStabilityIntervalSeconds));
        var settleDelay = TimeSpan.FromSeconds(Math.Max(0, config.FileSettleDelaySeconds));
        var minimumBytes = Math.Max(0, config.MinimumVideoSizeMegabytes) * BytesPerMegabyte;
        var now = _timeProvider.GetUtcNow();

        var snapshot = _probe.Probe(key);
        lock (_gate)
        {
            if (snapshot is null)
            {
                _observations.Remove(key);
                return new FileStabilityResult { Status = FileStabilityStatus.Missing };
            }

            if (snapshot.HasIncompleteMarker)
            {
                // The download is still running: start counting again once the marker is gone.
                _observations.Remove(key);
                return new FileStabilityResult { Status = FileStabilityStatus.IncompleteDownload, NextCheckAt = now + interval };
            }

            var observation = Observe(key, snapshot, now, interval);
            if (observation.UnchangedChecks < requiredChecks)
            {
                return new FileStabilityResult
                {
                    Status = FileStabilityStatus.Changing,
                    UnchangedChecks = observation.UnchangedChecks,
                    NextCheckAt = observation.CountedAt + interval,
                };
            }

            // Settle from the later of the first sighting of this size and time and the modification time.
            // A modification time in the future (clock skew) is ignored, so it cannot hold the file back for ever.
            var lastWrite = snapshot.LastWriteTimeUtc;
            var lastChange = lastWrite > now || lastWrite < observation.ChangedAt ? observation.ChangedAt : lastWrite;
            if (now - lastChange < settleDelay)
            {
                return new FileStabilityResult
                {
                    Status = FileStabilityStatus.Settling,
                    UnchangedChecks = observation.UnchangedChecks,
                    NextCheckAt = lastChange + settleDelay,
                };
            }

            if (snapshot.Length < minimumBytes)
            {
                return new FileStabilityResult { Status = FileStabilityStatus.TooSmall, UnchangedChecks = observation.UnchangedChecks };
            }
        }

        if (!_probe.IsFreeOfWriters(key))
        {
            return new FileStabilityResult
            {
                Status = FileStabilityStatus.InUse,
                UnchangedChecks = CurrentChecks(key),
                NextCheckAt = now + interval,
            };
        }

        return new FileStabilityResult { Status = FileStabilityStatus.Stable, UnchangedChecks = CurrentChecks(key) };
    }

    /// <summary>Stops watching a file, for example after it was planned or moved.</summary>
    /// <param name="path">The file's path.</param>
    public void Forget(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            _observations.Remove(Path.GetFullPath(path));
        }
    }

    private Observation Observe(string key, FileSnapshot snapshot, DateTimeOffset now, TimeSpan interval)
    {
        if (!_observations.TryGetValue(key, out var observation)
            || observation.Length != snapshot.Length
            || observation.LastWriteTimeUtc != snapshot.LastWriteTimeUtc)
        {
            observation = new Observation(snapshot.Length, snapshot.LastWriteTimeUtc, 1, now, now);
        }
        else if (now - observation.CountedAt >= interval)
        {
            // Only checks at least one interval apart count; a burst of checks proves nothing.
            observation = observation with { UnchangedChecks = observation.UnchangedChecks + 1, CountedAt = now };
        }

        _observations[key] = observation;
        return observation;
    }

    private int CurrentChecks(string key)
    {
        lock (_gate)
        {
            return _observations.TryGetValue(key, out var observation) ? observation.UnchangedChecks : 0;
        }
    }

    private sealed record Observation(long Length, DateTimeOffset LastWriteTimeUtc, int UnchangedChecks, DateTimeOffset ChangedAt, DateTimeOffset CountedAt);
}
