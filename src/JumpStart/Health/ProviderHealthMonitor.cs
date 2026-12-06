using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;

namespace JumpStart.Health;

/// <summary>
/// Per-provider health for the dashboard: last success, last error and quota state. Messages never contain credentials.
/// </summary>
public sealed class ProviderHealthMonitor
{
    private readonly System.Threading.Lock _lock = new();
    private readonly Dictionary<MetadataSource, ProviderHealth> _state = [];
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderHealthMonitor"/> class.
    /// </summary>
    /// <param name="timeProvider">Clock.</param>
    public ProviderHealthMonitor(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>Records a successful request.</summary>
    /// <param name="source">Provider.</param>
    public void ReportSuccess(MetadataSource source)
        => Update(source, h => h with { LastSuccess = _timeProvider.GetUtcNow() });

    /// <summary>Records a failed request.</summary>
    /// <param name="source">Provider.</param>
    /// <param name="message">A message safe to show to administrators.</param>
    public void ReportFailure(MetadataSource source, string message)
        => Update(source, h => h with { LastFailure = _timeProvider.GetUtcNow(), LastError = message });

    /// <summary>Blocks requests to a provider until its quota resets.</summary>
    /// <param name="source">Provider.</param>
    /// <param name="until">When requests may resume.</param>
    public void ReportQuotaExhausted(MetadataSource source, DateTimeOffset until)
        => Update(source, h => h with { BlockedUntil = until, LastFailure = _timeProvider.GetUtcNow(), LastError = "Daily request limit reached" });

    /// <summary>Checks whether requests to a provider are blocked.</summary>
    /// <param name="source">Provider.</param>
    /// <returns><c>true</c> while the quota is exhausted.</returns>
    public bool IsBlocked(MetadataSource source)
    {
        lock (_lock)
        {
            return _state.TryGetValue(source, out var h) && h.BlockedUntil > _timeProvider.GetUtcNow();
        }
    }

    /// <summary>Gets a snapshot of every provider that has made a request.</summary>
    /// <returns>Health per provider.</returns>
    public IReadOnlyList<ProviderHealth> Snapshot()
    {
        lock (_lock)
        {
            return _state.Values.OrderBy(h => h.Source).ToList();
        }
    }

    private void Update(MetadataSource source, Func<ProviderHealth, ProviderHealth> change)
    {
        lock (_lock)
        {
            _state[source] = change(_state.TryGetValue(source, out var h) ? h : new ProviderHealth(source));
        }
    }
}
