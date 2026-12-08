using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// The path component a naming template produces.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every template has a kind; zero is deliberately invalid.")]
public enum TemplateKind
{
    /// <summary>Movie folder, for example <c>{Title} ({Year})</c>.</summary>
    MovieFolder = 1,

    /// <summary>Movie file name without extension.</summary>
    MovieFile = 2,

    /// <summary>Series folder.</summary>
    SeriesFolder = 3,

    /// <summary>Season folder.</summary>
    SeasonFolder = 4,

    /// <summary>Episode file name without extension.</summary>
    EpisodeFile = 5,

    /// <summary>Anime episode file name in absolute numbering mode.</summary>
    AnimeAbsoluteEpisodeFile = 6,
}
