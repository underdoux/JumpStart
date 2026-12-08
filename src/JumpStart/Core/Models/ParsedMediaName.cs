using System;

namespace JumpStart.Core.Models;

/// <summary>
/// What a file's name and folders say about it, before any provider is asked.
/// </summary>
public sealed record ParsedMediaName
{
    /// <summary>Gets the movie title, or the series title for an episode, with release noise removed.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the release year (movie) or the year in the series folder name (episode).</summary>
    public int? Year { get; init; }

    /// <summary>Gets the season number.</summary>
    public int? SeasonNumber { get; init; }

    /// <summary>Gets the first episode number.</summary>
    public int? EpisodeNumber { get; init; }

    /// <summary>Gets the last episode number of a multi-episode file.</summary>
    public int? EpisodeNumberEnd { get; init; }

    /// <summary>Gets the absolute episode number (anime numbering without a season).</summary>
    public int? AbsoluteNumber { get; init; }

    /// <summary>Gets the air date of a date-named episode.</summary>
    public DateOnly? AirDate { get; init; }

    /// <summary>Gets a value indicating whether the file name itself contains an episode pattern (S01E02, 1x02 or a date).</summary>
    public bool HasEpisodePattern { get; init; }

    /// <summary>Gets a value indicating whether the file is inside a season or specials folder.</summary>
    public bool InSeasonFolder { get; init; }

    /// <summary>Gets the part number of a multi-part movie.</summary>
    public int? Part { get; init; }

    /// <summary>Gets the Jellyfin extra type (for example "Trailer") if the file is an extra.</summary>
    public string? ExtraType { get; init; }

    /// <summary>Gets the provider IDs found in tags such as <c>[tmdbid-603]</c> in the file or folder names.</summary>
    public ExternalIds Ids { get; init; } = ExternalIds.Empty;

    /// <summary>Gets the release details.</summary>
    public MediaProperties Properties { get; init; } = MediaProperties.Empty;
}
