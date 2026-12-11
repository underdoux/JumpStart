using System;

namespace JumpStart.Storage;

/// <summary>Query limits for the operation history.</summary>
public sealed record OperationHistoryQuery
{
    /// <summary>Gets the maximum number of entries to return.</summary>
    public int Limit { get; init; } = 50;

    /// <summary>Gets the number of entries to skip, for paging by recency.</summary>
    public int Offset { get; init; }
}
