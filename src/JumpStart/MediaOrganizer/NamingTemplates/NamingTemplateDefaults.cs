namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// Default templates (FILE_ORGANIZATION §2).
/// </summary>
public static class NamingTemplateDefaults
{
    /// <summary>Movie folder.</summary>
    public const string MovieFolder = "{Title} ({Year})";

    /// <summary>Movie file name without extension.</summary>
    public const string MovieFile = "{Title} ({Year})[ - Part {Part:00}][ - {Edition}][ - {Resolution}]";

    /// <summary>Series folder.</summary>
    public const string SeriesFolder = "{SeriesTitle} ({Year})";

    /// <summary>Season folder.</summary>
    public const string SeasonFolder = "Season {SeasonNumber:00}";

    /// <summary>Episode file name without extension.</summary>
    public const string EpisodeFile = "{SeriesTitle} - S{SeasonNumber:00}E{EpisodeNumber:00}[ - {EpisodeTitle}]";

    /// <summary>Anime episode file name in absolute numbering mode.</summary>
    public const string AnimeAbsoluteEpisodeFile = "{SeriesTitle} - {AbsoluteNumber:000}[ - {EpisodeTitle}]";
}
