using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// Credentials Jump Start can store. Values are never returned through the API.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "No 'None' credential exists; zero is deliberately invalid so an unset value is rejected.")]
public enum SecretKind
{
    /// <summary>TMDB API key (v3) or read access token.</summary>
    TmdbApiKey = 1,

    /// <summary>OMDb API key.</summary>
    OmdbApiKey = 2,

    /// <summary>TheTVDB v4 project API key.</summary>
    TvdbApiKey = 3,

    /// <summary>TheTVDB subscriber PIN.</summary>
    TvdbSubscriberPin = 4,

    /// <summary>Trakt client ID.</summary>
    TraktClientId = 5,

    /// <summary>Fanart.tv project API key.</summary>
    FanartTvApiKey = 6,

    /// <summary>Fanart.tv personal API key.</summary>
    FanartTvPersonalKey = 7,

    /// <summary>MyAnimeList client ID.</summary>
    MyAnimeListClientId = 8,
}
