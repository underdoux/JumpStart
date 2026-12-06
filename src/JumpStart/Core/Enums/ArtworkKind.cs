using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// The kind of an artwork candidate.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every image has a kind; zero is deliberately invalid.")]
public enum ArtworkKind
{
    /// <summary>Poster, or still for episodes.</summary>
    Primary = 1,

    /// <summary>Background art.</summary>
    Backdrop = 2,

    /// <summary>Transparent title logo.</summary>
    Logo = 3,
}
