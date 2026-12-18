using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// Whose rating a value is. One provider can deliver several (OMDb delivers IMDb, Rotten Tomatoes and Metacritic).
/// Values are persisted by name; never renumber.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "There is no 'no source'; zero is deliberately invalid.")]
public enum RatingSource
{
    /// <summary>IMDb user rating, 0–10, with votes.</summary>
    Imdb = 1,

    /// <summary>TMDB user rating, 0–10, with votes.</summary>
    Tmdb = 2,

    /// <summary>Rotten Tomatoes Tomatometer, 0–100 %, critics; no vote count.</summary>
    RottenTomatoes = 3,

    /// <summary>Metacritic Metascore, 0–100, critics; no vote count.</summary>
    Metacritic = 4,

    /// <summary>Trakt user rating, 0–10, with votes.</summary>
    Trakt = 5,

    /// <summary>AniList average score, 0–100, weighted by its users; the vote count is the number of scores.</summary>
    AniList = 6,
}
