using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// The configured folder a scan starts from.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every root has a kind; zero is deliberately invalid.")]
public enum OrganizerRootKind
{
    /// <summary>The movies root.</summary>
    Movies = 1,

    /// <summary>The TV root.</summary>
    Tv = 2,

    /// <summary>The anime root.</summary>
    Anime = 3,

    /// <summary>An inbox folder for incoming files of any kind.</summary>
    Inbox = 4,
}
