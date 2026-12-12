using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>One skipped scan entry.</summary>
public sealed record ScanSkipResponse
{
    /// <summary>Gets the skipped path.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the skip reason.</summary>
    public required ScanSkipReason Reason { get; init; }
}
