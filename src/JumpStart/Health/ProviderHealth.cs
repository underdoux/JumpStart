using System;
using JumpStart.Core.Enums;

namespace JumpStart.Health;

/// <summary>
/// Health of one provider.
/// </summary>
/// <param name="Source">Provider.</param>
public sealed record ProviderHealth(MetadataSource Source)
{
    /// <summary>Gets the time of the last successful request.</summary>
    public DateTimeOffset? LastSuccess { get; init; }

    /// <summary>Gets the time of the last failed request.</summary>
    public DateTimeOffset? LastFailure { get; init; }

    /// <summary>Gets the last error, safe to display.</summary>
    public string? LastError { get; init; }

    /// <summary>Gets when a exhausted quota resets, if it is exhausted.</summary>
    public DateTimeOffset? BlockedUntil { get; init; }
}
