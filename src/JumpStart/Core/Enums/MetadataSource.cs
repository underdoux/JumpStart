using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// A metadata provider Jump Start can read from. Values are persisted by name; never renumber.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "There is no 'no provider'; zero is deliberately invalid.")]
public enum MetadataSource
{
    /// <summary>The Movie Database.</summary>
    Tmdb = 1,

    /// <summary>The Open Movie Database (IMDb, Rotten Tomatoes and Metacritic ratings).</summary>
    Omdb = 2,

    /// <summary>TheTVDB.</summary>
    Tvdb = 3,

    /// <summary>Trakt.</summary>
    Trakt = 4,

    /// <summary>AniList.</summary>
    AniList = 5,

    /// <summary>Fanart.tv.</summary>
    FanartTv = 6,

    /// <summary>IMDb's official non-commercial ratings file (<c>title.ratings.tsv.gz</c>), imported into the plugin database.</summary>
    ImdbDataset = 7,
}
