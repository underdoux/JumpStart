namespace JumpStart.Storage;

/// <summary>How much of the provider cache one provider uses.</summary>
public sealed record ProviderCacheUsage
{
    /// <summary>Gets the provider name, such as <c>Tmdb</c>.</summary>
    public required string Provider { get; init; }

    /// <summary>Gets the number of cached responses.</summary>
    public required long Entries { get; init; }

    /// <summary>Gets the approximate size of the cached responses in bytes.</summary>
    public required long Bytes { get; init; }
}
