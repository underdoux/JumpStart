#pragma warning disable CA1812 // Instantiated by System.Text.Json.
#pragma warning disable SA1402 // One file for all TMDB wire types keeps the adapter readable.
#pragma warning disable SA1649
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace JumpStart.Providers.Tmdb;

// Wire types for the TMDB v3 API (https://developer.themoviedb.org/reference). They never leave the adapter.
// Property names map with snake_case; only fields Jump Start uses are declared.
internal sealed class TmdbPage<T>
{
    public List<T> Results { get; set; } = [];
}

internal sealed class TmdbSearchItem
{
    public int Id { get; set; }

    public string? Title { get; set; }

    public string? Name { get; set; }

    public string? OriginalTitle { get; set; }

    public string? OriginalName { get; set; }

    public string? ReleaseDate { get; set; }

    public string? FirstAirDate { get; set; }

    public string? Overview { get; set; }

    public string? PosterPath { get; set; }
}

internal sealed class TmdbFindResponse
{
    public List<TmdbSearchItem> MovieResults { get; set; } = [];

    public List<TmdbSearchItem> TvResults { get; set; } = [];
}

internal sealed class TmdbNamed
{
    public int Id { get; set; }

    public string? Name { get; set; }
}

internal sealed class TmdbCountry
{
    [JsonPropertyName("iso_3166_1")]
    public string? Iso31661 { get; set; }

    public string? Name { get; set; }
}

internal sealed class TmdbCast
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Character { get; set; }

    public int? Order { get; set; }

    public string? ProfilePath { get; set; }
}

internal sealed class TmdbCrew
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Job { get; set; }

    public string? Department { get; set; }

    public string? ProfilePath { get; set; }
}

internal sealed class TmdbCredits
{
    public List<TmdbCast> Cast { get; set; } = [];

    public List<TmdbCrew> Crew { get; set; } = [];

    public List<TmdbCast> GuestStars { get; set; } = [];
}

internal sealed class TmdbImage
{
    public string? FilePath { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    [JsonPropertyName("iso_639_1")]
    public string? Iso6391 { get; set; }

    public double? VoteAverage { get; set; }

    public int? VoteCount { get; set; }
}

internal sealed class TmdbImages
{
    public List<TmdbImage> Posters { get; set; } = [];

    public List<TmdbImage> Backdrops { get; set; } = [];

    public List<TmdbImage> Logos { get; set; } = [];

    public List<TmdbImage> Stills { get; set; } = [];
}

internal sealed class TmdbExternalIds
{
    public string? ImdbId { get; set; }

    public int? TvdbId { get; set; }
}

internal sealed class TmdbAlternativeTitles
{
    // Movies use "titles", series use "results".
    public List<TmdbAlternativeTitle> Titles { get; set; } = [];

    public List<TmdbAlternativeTitle> Results { get; set; } = [];
}

internal sealed class TmdbAlternativeTitle
{
    public string? Title { get; set; }
}

internal sealed class TmdbKeywords
{
    // Movies use "keywords", series use "results".
    public List<TmdbNamed> Keywords { get; set; } = [];

    public List<TmdbNamed> Results { get; set; } = [];
}

internal sealed class TmdbReleaseDate
{
    public string? Certification { get; set; }

    public int Type { get; set; }
}

internal sealed class TmdbCountryReleases
{
    [JsonPropertyName("iso_3166_1")]
    public string? Iso31661 { get; set; }

    public List<TmdbReleaseDate> ReleaseDates { get; set; } = [];
}

internal sealed class TmdbContentRating
{
    [JsonPropertyName("iso_3166_1")]
    public string? Iso31661 { get; set; }

    public string? Rating { get; set; }
}

internal sealed class TmdbMovie
{
    public int Id { get; set; }

    public string? Title { get; set; }

    public string? OriginalTitle { get; set; }

    public string? OriginalLanguage { get; set; }

    public string? Overview { get; set; }

    public string? Tagline { get; set; }

    public string? ReleaseDate { get; set; }

    public int? Runtime { get; set; }

    public string? Homepage { get; set; }

    public string? ImdbId { get; set; }

    public double? VoteAverage { get; set; }

    public int? VoteCount { get; set; }

    public List<TmdbNamed> Genres { get; set; } = [];

    public List<TmdbNamed> ProductionCompanies { get; set; } = [];

    public List<TmdbCountry> ProductionCountries { get; set; } = [];

    public TmdbNamed? BelongsToCollection { get; set; }

    public TmdbCredits? Credits { get; set; }

    public TmdbPage<TmdbCountryReleases>? ReleaseDates { get; set; }

    public TmdbImages? Images { get; set; }

    public TmdbKeywords? Keywords { get; set; }

    public TmdbAlternativeTitles? AlternativeTitles { get; set; }

    public TmdbExternalIds? ExternalIds { get; set; }
}

internal sealed class TmdbSeries
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? OriginalName { get; set; }

    public string? OriginalLanguage { get; set; }

    public string? Overview { get; set; }

    public string? Tagline { get; set; }

    public string? FirstAirDate { get; set; }

    public string? LastAirDate { get; set; }

    public string? Status { get; set; }

    public string? Homepage { get; set; }

    public double? VoteAverage { get; set; }

    public int? VoteCount { get; set; }

    public List<int> EpisodeRunTime { get; set; } = [];

    public List<TmdbNamed> Genres { get; set; } = [];

    public List<TmdbNamed> Networks { get; set; } = [];

    public List<TmdbNamed> ProductionCompanies { get; set; } = [];

    public List<TmdbCountry> ProductionCountries { get; set; } = [];

    public List<TmdbCrew> CreatedBy { get; set; } = [];

    public TmdbCredits? Credits { get; set; }

    public TmdbPage<TmdbContentRating>? ContentRatings { get; set; }

    public TmdbImages? Images { get; set; }

    public TmdbKeywords? Keywords { get; set; }

    public TmdbAlternativeTitles? AlternativeTitles { get; set; }

    public TmdbExternalIds? ExternalIds { get; set; }

    public List<TmdbSeasonSummary> Seasons { get; set; } = [];
}

internal sealed class TmdbSeasonSummary
{
    public string? AirDate { get; set; }

    public int SeasonNumber { get; set; }
}

internal sealed class TmdbSeason
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Overview { get; set; }

    public string? AirDate { get; set; }

    public int SeasonNumber { get; set; }

    public double? VoteAverage { get; set; }

    public TmdbImages? Images { get; set; }

    public TmdbExternalIds? ExternalIds { get; set; }

    public List<TmdbEpisode> Episodes { get; set; } = [];
}

internal sealed class TmdbEpisode
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Overview { get; set; }

    public string? AirDate { get; set; }

    public int SeasonNumber { get; set; }

    public int EpisodeNumber { get; set; }

    public int? Runtime { get; set; }

    public double? VoteAverage { get; set; }

    public int? VoteCount { get; set; }

    public List<TmdbCrew> Crew { get; set; } = [];

    public List<TmdbCast> GuestStars { get; set; } = [];

    public TmdbCredits? Credits { get; set; }

    public TmdbImages? Images { get; set; }

    public TmdbExternalIds? ExternalIds { get; set; }
}
