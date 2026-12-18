using System.Collections.Generic;
using JumpStart.Storage;

namespace JumpStart.Api;

/// <summary>Facts about Jump Start's own database and provider cache for the dashboard's Maintenance tab.</summary>
public sealed class MaintenanceResponse
{
    /// <summary>Gets the database state.</summary>
    public required DatabaseState DatabaseState { get; init; }

    /// <summary>Gets the applied schema version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Gets the size of the database files in bytes.</summary>
    public required long DatabaseBytes { get; init; }

    /// <summary>Gets the configured size limit of the provider cache in megabytes.</summary>
    public required int CacheLimitMegabytes { get; init; }

    /// <summary>Gets the number of cached provider responses.</summary>
    public required long CacheEntries { get; init; }

    /// <summary>Gets the approximate size of the cached provider responses in bytes.</summary>
    public required long CacheBytes { get; init; }

    /// <summary>Gets the cache use of each provider.</summary>
    public IReadOnlyList<ProviderCacheUsage> Providers { get; init; } = [];
}
