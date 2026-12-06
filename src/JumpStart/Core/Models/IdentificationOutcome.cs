using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// How an item was identified, or why it was not.
/// </summary>
public sealed record IdentificationOutcome
{
    /// <summary>Gets a key for the lookup: the item path if known, otherwise kind, title and year.</summary>
    public required string LookupKey { get; init; }

    /// <summary>Gets the kind of item.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets the title that was searched.</summary>
    public string? QueryTitle { get; init; }

    /// <summary>Gets the year that was searched.</summary>
    public int? QueryYear { get; init; }

    /// <summary>Gets a value indicating whether the item was matched with enough confidence.</summary>
    public required bool Matched { get; init; }

    /// <summary>Gets the subject key of the chosen match, if matched.</summary>
    public string? SubjectKey { get; init; }

    /// <summary>Gets the confidence of the best candidate (0 if there was none).</summary>
    public required int Confidence { get; init; }

    /// <summary>Gets the scored candidates, best first.</summary>
    public IReadOnlyList<ScoredCandidate> Candidates { get; init; } = [];
}
