using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// The kind of item being identified or enriched.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every query has a kind; zero is deliberately invalid.")]
public enum MediaKind
{
    /// <summary>A movie.</summary>
    Movie = 1,

    /// <summary>A series.</summary>
    Series = 2,

    /// <summary>A season of a series.</summary>
    Season = 3,

    /// <summary>An episode of a series.</summary>
    Episode = 4,
}
