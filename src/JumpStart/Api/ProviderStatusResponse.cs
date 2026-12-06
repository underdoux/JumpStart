using System;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>
/// Status of one metadata provider. Never contains credentials.
/// </summary>
public sealed class ProviderStatusResponse
{
    /// <summary>Gets the provider.</summary>
    public required MetadataSource Source { get; init; }

    /// <summary>Gets a value indicating whether the provider is enabled and has credentials.</summary>
    public required bool Configured { get; init; }

    /// <summary>Gets the time of the last successful request.</summary>
    public DateTimeOffset? LastSuccess { get; init; }

    /// <summary>Gets the time of the last failed request.</summary>
    public DateTimeOffset? LastFailure { get; init; }

    /// <summary>Gets the last error.</summary>
    public string? LastError { get; init; }

    /// <summary>Gets when an exhausted quota resets.</summary>
    public DateTimeOffset? BlockedUntil { get; init; }
}
