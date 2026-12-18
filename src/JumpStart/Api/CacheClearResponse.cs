namespace JumpStart.Api;

/// <summary>The result of clearing the provider cache.</summary>
public sealed class CacheClearResponse
{
    /// <summary>Gets the number of cached provider responses that were removed.</summary>
    public required long RemovedEntries { get; init; }
}
