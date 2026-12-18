using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// What is known about an item before it is identified.
/// </summary>
public sealed record MediaQuery
{
    /// <summary>Gets the kind of item.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets the title parsed from the file or folder name, or the series title for seasons and episodes.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the path of the file or folder, if known. Used only as a lookup key, never opened.</summary>
    public string? Path { get; init; }

    /// <summary>Gets the year parsed from the name, if any.</summary>
    public int? Year { get; init; }

    /// <summary>Gets identifiers already known for the item itself.</summary>
    public ExternalIds Ids { get; init; } = ExternalIds.Empty;

    /// <summary>Gets identifiers of the parent series (seasons and episodes).</summary>
    public ExternalIds SeriesIds { get; init; } = ExternalIds.Empty;

    /// <summary>
    /// Gets the season number (seasons and episodes). On a series lookup made for an episode file,
    /// the season and episode of the file, which the series candidates are checked for.
    /// </summary>
    public int? SeasonNumber { get; init; }

    /// <summary>Gets the episode number (episodes, or a series lookup made for an episode file).</summary>
    public int? EpisodeNumber { get; init; }

    /// <summary>
    /// Gets the day an episode first aired, for an episode named by date (such as a daily show) that has no
    /// season and episode number. The episode is then looked up by this date. Also kept on a series lookup made
    /// for such a file, so the series candidates are checked for an episode on that day.
    /// </summary>
    public DateOnly? AirDate { get; init; }

    /// <summary>Gets the preferred metadata language as an ISO 639-1 code, such as <c>en</c>.</summary>
    public string Language { get; init; } = "en";

    /// <summary>Gets the preferred metadata country as an ISO 3166-1 code, such as <c>US</c>.</summary>
    public string? Country { get; init; }

    /// <summary>
    /// Gets a value indicating whether cached provider responses are skipped and fetched again.
    /// Set for a refresh that a person started from the dashboard; the fresh responses refill the cache.
    /// </summary>
    public bool RefreshCache { get; init; }

    /// <summary>
    /// Gets a value indicating whether the length of the movie file at <see cref="Path"/> may be compared with each
    /// candidate's runtime when the search alone is not confident. Set by the organizer for a movie file that is not
    /// one part of a movie split into several files.
    /// </summary>
    public bool CompareRuntime { get; init; }

    /// <summary>Gets the language tag for providers that accept one, such as <c>en-US</c>.</summary>
    public string LanguageTag => string.IsNullOrEmpty(Country) ? Language : Language + "-" + Country;

    /// <summary>
    /// Gets a stable key for the subject of this query: the item's TMDB identity where known.
    /// </summary>
    /// <param name="tmdbId">The identified TMDB ID of the movie or series.</param>
    /// <returns>A key such as <c>movie:tmdb:603</c> or <c>episode:tmdb:1399:1:2</c>.</returns>
    public string SubjectKey(string tmdbId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tmdbId);
        return Kind switch
        {
            MediaKind.Movie => "movie:tmdb:" + tmdbId,
            MediaKind.Series => "series:tmdb:" + tmdbId,
            MediaKind.Season => FormattableString.Invariant($"season:tmdb:{tmdbId}:{SeasonNumber}"),
            _ => FormattableString.Invariant($"episode:tmdb:{tmdbId}:{SeasonNumber}:{EpisodeNumber}"),
        };
    }
}
