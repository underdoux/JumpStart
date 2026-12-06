namespace JumpStart.Core.Enums;

/// <summary>
/// Which rating fills one of Jellyfin's two rating fields.
/// </summary>
public enum RatingChoice
{
    /// <summary>Leave the field to Jellyfin and other providers.</summary>
    None = 0,

    /// <summary>IMDb rating.</summary>
    Imdb = 1,

    /// <summary>TMDB rating.</summary>
    Tmdb = 2,

    /// <summary>Rotten Tomatoes Tomatometer.</summary>
    RottenTomatoes = 3,

    /// <summary>Metacritic Metascore.</summary>
    Metacritic = 4,

    /// <summary>Trakt rating.</summary>
    Trakt = 5,

    /// <summary>Jump Start's Unified Score.</summary>
    Unified = 6,
}
