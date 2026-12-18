using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Providers.Tmdb;

/// <summary>
/// Converts TMDB wire types into normalized records.
/// </summary>
internal static class TmdbMapper
{
    /// <summary>Base URL of full-size TMDB images.</summary>
    public const string ImageBase = "https://image.tmdb.org/t/p/original";

    /// <summary>At most this many alternative titles are kept per item, so a long list cannot slow identification.</summary>
    private const int MaxAlternativeTitles = 50;

    /// <summary>TMDB's genre ID for animation, the same for movies and series in every language.</summary>
    private const int AnimationGenreId = 16;

    private static readonly HashSet<string> _writerJobs = new(StringComparer.OrdinalIgnoreCase) { "Screenplay", "Writer", "Story", "Novel", "Author", "Teleplay" };
    private static readonly HashSet<string> _producerJobs = new(StringComparer.OrdinalIgnoreCase) { "Producer", "Executive Producer" };
    private static readonly HashSet<string> _composerJobs = new(StringComparer.OrdinalIgnoreCase) { "Original Music Composer", "Music", "Composer" };

    public static MatchCandidate ToCandidate(TmdbSearchItem item, MediaKind kind)
    {
        var date = ParseDate(kind == MediaKind.Movie ? item.ReleaseDate : item.FirstAirDate);
        var title = (kind == MediaKind.Movie ? item.Title : item.Name) ?? string.Empty;
        return new MatchCandidate(MetadataSource.Tmdb, item.Id.ToString(CultureInfo.InvariantCulture), title)
        {
            OriginalTitle = kind == MediaKind.Movie ? item.OriginalTitle : item.OriginalName,
            PremiereDate = date,
            Year = date?.Year,
            Overview = NullIfEmpty(item.Overview),
            ImageUrl = ImageUrl(item.PosterPath),
        };
    }

    public static ProviderRecord FromMovie(TmdbMovie movie, MediaQuery query)
    {
        var id = movie.Id.ToString(CultureInfo.InvariantCulture);
        return new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Movie,
            Ids = new ExternalIds { Tmdb = id, Imdb = movie.ImdbId ?? movie.ExternalIds?.ImdbId },
            Language = query.Language,
            Title = NullIfEmpty(movie.Title),
            OriginalTitle = NullIfEmpty(movie.OriginalTitle),
            OriginalLanguage = NullIfEmpty(movie.OriginalLanguage),
            Overview = NullIfEmpty(movie.Overview),
            Tagline = NullIfEmpty(movie.Tagline),
            PremiereDate = ParseDate(movie.ReleaseDate),
            RuntimeMinutes = movie.Runtime is > 0 ? movie.Runtime : null,
            Genres = Names(movie.Genres),
            IsAnimation = movie.Genres.Exists(g => g.Id == AnimationGenreId),
            Studios = Names(movie.ProductionCompanies),
            ProductionLocations = movie.ProductionCountries.Select(c => c.Name).OfType<string>().ToList(),
            Tags = Names(movie.Keywords?.Keywords ?? []),
            AlternativeTitles = AlternativeTitles(movie.AlternativeTitles?.Titles),
            OfficialRating = MovieCertification(movie, query.Country),
            HomePage = WebUrl(movie.Homepage),
            CollectionName = NullIfEmpty(movie.BelongsToCollection?.Name),
            CollectionId = movie.BelongsToCollection is { Id: > 0 } c ? c.Id.ToString(CultureInfo.InvariantCulture) : null,
            People = People(movie.Credits?.Cast ?? [], movie.Credits?.Crew ?? [], [], []),
            Artwork = Artwork(movie.Images, ArtworkKind.Primary, i => i.Posters)
                .Concat(Artwork(movie.Images, ArtworkKind.Backdrop, i => i.Backdrops))
                .Concat(Artwork(movie.Images, ArtworkKind.Logo, i => i.Logos))
                .ToList(),
            Ratings = Rating(movie.VoteAverage, movie.VoteCount, "movie/" + id),
        };
    }

    public static ProviderRecord FromSeries(TmdbSeries series, MediaQuery query)
    {
        var id = series.Id.ToString(CultureInfo.InvariantCulture);
        return new ProviderRecord
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Series,
            Ids = new ExternalIds
            {
                Tmdb = id,
                Imdb = series.ExternalIds?.ImdbId,
                Tvdb = series.ExternalIds?.TvdbId?.ToString(CultureInfo.InvariantCulture),
            },
            Language = query.Language,
            Title = NullIfEmpty(series.Name),
            OriginalTitle = NullIfEmpty(series.OriginalName),
            OriginalLanguage = NullIfEmpty(series.OriginalLanguage),
            Overview = NullIfEmpty(series.Overview),
            Tagline = NullIfEmpty(series.Tagline),
            PremiereDate = ParseDate(series.FirstAirDate),
            EndDate = SeriesState(series.Status) == Core.Enums.SeriesState.Ended ? ParseDate(series.LastAirDate) : null,
            RuntimeMinutes = series.EpisodeRunTime.FirstOrDefault(m => m > 0) is var m and > 0 ? m : null,
            Genres = Names(series.Genres),
            IsAnimation = series.Genres.Exists(g => g.Id == AnimationGenreId),
            Studios = Names(series.Networks.Count > 0 ? series.Networks : series.ProductionCompanies),
            ProductionLocations = series.ProductionCountries.Select(c => c.Name).OfType<string>().ToList(),
            Tags = Names(series.Keywords?.Results ?? []),
            AlternativeTitles = AlternativeTitles(series.AlternativeTitles?.Results),
            OfficialRating = SeriesCertification(series, query.Country),
            HomePage = WebUrl(series.Homepage),
            SeriesStatus = SeriesState(series.Status),
            People = People(series.Credits?.Cast ?? [], series.Credits?.Crew ?? [], [], series.CreatedBy),
            Artwork = Artwork(series.Images, ArtworkKind.Primary, i => i.Posters)
                .Concat(Artwork(series.Images, ArtworkKind.Backdrop, i => i.Backdrops))
                .Concat(Artwork(series.Images, ArtworkKind.Logo, i => i.Logos))
                .ToList(),
            Ratings = Rating(series.VoteAverage, series.VoteCount, "tv/" + id),
        };
    }

    public static ProviderRecord FromSeason(TmdbSeason season, string seriesId, MediaQuery query)
        => new()
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Season,
            Ids = new ExternalIds
            {
                Tmdb = season.Id.ToString(CultureInfo.InvariantCulture),
                Tvdb = season.ExternalIds?.TvdbId?.ToString(CultureInfo.InvariantCulture),
            },
            Language = query.Language,
            Title = NullIfEmpty(season.Name),
            Overview = NullIfEmpty(season.Overview),
            PremiereDate = ParseDate(season.AirDate),
            Artwork = Artwork(season.Images, ArtworkKind.Primary, i => i.Posters).ToList(),
        };

    public static ProviderRecord FromEpisode(TmdbEpisode episode, string seriesId, MediaQuery query)
        => new()
        {
            Source = MetadataSource.Tmdb,
            Kind = MediaKind.Episode,
            Ids = new ExternalIds
            {
                Tmdb = episode.Id.ToString(CultureInfo.InvariantCulture),
                Imdb = episode.ExternalIds?.ImdbId,
                Tvdb = episode.ExternalIds?.TvdbId?.ToString(CultureInfo.InvariantCulture),
            },
            Language = query.Language,
            Title = NullIfEmpty(episode.Name),
            Overview = NullIfEmpty(episode.Overview),
            PremiereDate = ParseDate(episode.AirDate),
            RuntimeMinutes = episode.Runtime is > 0 ? episode.Runtime : null,
            People = People(
                [],
                episode.Credits?.Crew.Count > 0 ? episode.Credits.Crew : episode.Crew,
                episode.Credits?.GuestStars.Count > 0 ? episode.Credits.GuestStars : episode.GuestStars,
                []),
            Artwork = Artwork(episode.Images, ArtworkKind.Primary, i => i.Stills).ToList(),
            Ratings = Rating(
                episode.VoteAverage,
                episode.VoteCount,
                string.Create(CultureInfo.InvariantCulture, $"tv/{seriesId}/season/{episode.SeasonNumber}/episode/{episode.EpisodeNumber}")),
        };

    public static bool HasEnded(TmdbSeries series) => SeriesState(series.Status) == Core.Enums.SeriesState.Ended;

    public static DateOnly? ParseDate(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public static Uri? ImageUrl(string? path)
        => string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.Contains("..", StringComparison.Ordinal)
            ? null
            : new Uri(ImageBase + path, UriKind.Absolute);

    private static SeriesState SeriesState(string? status) => status switch
    {
        "Returning Series" or "In Production" => Core.Enums.SeriesState.Continuing,
        "Ended" or "Canceled" => Core.Enums.SeriesState.Ended,
        "Planned" or "Pilot" => Core.Enums.SeriesState.Unreleased,
        _ => Core.Enums.SeriesState.Unknown,
    };

    private static string? MovieCertification(TmdbMovie movie, string? country)
    {
        var releases = movie.ReleaseDates?.Results ?? [];
        string? For(string code) => releases
            .Where(r => string.Equals(r.Iso31661, code, StringComparison.OrdinalIgnoreCase))
            .SelectMany(r => r.ReleaseDates)
            .OrderBy(d => d.Type == 3 ? 0 : 1) // 3 = theatrical
            .Select(d => NullIfEmpty(d.Certification))
            .FirstOrDefault(c => c is not null);

        return Certification(country, For);
    }

    private static string? SeriesCertification(TmdbSeries series, string? country)
    {
        var ratings = series.ContentRatings?.Results ?? [];
        string? For(string code) => ratings
            .Where(r => string.Equals(r.Iso31661, code, StringComparison.OrdinalIgnoreCase))
            .Select(r => NullIfEmpty(r.Rating))
            .FirstOrDefault(c => c is not null);

        return Certification(country, For);
    }

    private static string? Certification(string? country, Func<string, string?> lookup)
    {
        // Jellyfin understands bare US ratings and "<country>-<rating>" for other countries.
        var code = string.IsNullOrWhiteSpace(country) ? "US" : country.Trim().ToUpperInvariant();
        if (!string.Equals(code, "US", StringComparison.Ordinal) && lookup(code) is string local)
        {
            return code + "-" + local;
        }

        return lookup("US");
    }

    private static List<PersonCredit> People(List<TmdbCast> cast, List<TmdbCrew> crew, List<TmdbCast> guests, List<TmdbCrew> creators)
    {
        var people = new List<PersonCredit>();
        people.AddRange(cast.OrderBy(c => c.Order ?? int.MaxValue).Select(c => Person(c, PersonRole.Actor)).OfType<PersonCredit>());
        people.AddRange(guests.OrderBy(c => c.Order ?? int.MaxValue).Select(c => Person(c, PersonRole.GuestStar)).OfType<PersonCredit>());
        people.AddRange(creators.Select(c => Crew(c, PersonRole.Creator)).OfType<PersonCredit>());

        foreach (var member in crew)
        {
            var job = member.Job ?? string.Empty;
            PersonRole? role = job.Equals("Director", StringComparison.OrdinalIgnoreCase) ? PersonRole.Director
                : _writerJobs.Contains(job) ? PersonRole.Writer
                : _producerJobs.Contains(job) ? PersonRole.Producer
                : _composerJobs.Contains(job) ? PersonRole.Composer
                : null;
            if (role is PersonRole r && Crew(member, r) is PersonCredit credit)
            {
                people.Add(credit);
            }
        }

        return people.DistinctBy(p => (p.Role, p.TmdbId ?? p.Name)).ToList();
    }

    private static PersonCredit? Person(TmdbCast cast, PersonRole role)
        => string.IsNullOrWhiteSpace(cast.Name) ? null : new PersonCredit(cast.Name.Trim(), role)
        {
            Character = NullIfEmpty(cast.Character),
            Order = cast.Order,
            ImageUrl = ImageUrl(cast.ProfilePath),
            TmdbId = cast.Id > 0 ? cast.Id.ToString(CultureInfo.InvariantCulture) : null,
        };

    private static PersonCredit? Crew(TmdbCrew crew, PersonRole role)
        => string.IsNullOrWhiteSpace(crew.Name) ? null : new PersonCredit(crew.Name.Trim(), role)
        {
            Character = NullIfEmpty(crew.Job),
            ImageUrl = ImageUrl(crew.ProfilePath),
            TmdbId = crew.Id > 0 ? crew.Id.ToString(CultureInfo.InvariantCulture) : null,
        };

    private static IEnumerable<ArtworkCandidate> Artwork(TmdbImages? images, ArtworkKind kind, Func<TmdbImages, List<TmdbImage>> select)
        => images is null ? [] : select(images)
            .Select(i => (image: i, url: ImageUrl(i.FilePath)))
            .Where(x => x.url is not null)
            .Select(x => new ArtworkCandidate(MetadataSource.Tmdb, kind, x.url!)
            {
                Width = x.image.Width,
                Height = x.image.Height,
                Language = NullIfEmpty(x.image.Iso6391),
                VoteAverage = x.image.VoteAverage,
                VoteCount = x.image.VoteCount,
            });

    private static List<ProviderRating> Rating(double? average, int? votes, string path)
        => average is double score && votes is > 0
            ? [new ProviderRating(RatingSource.Tmdb, MetadataSource.Tmdb, score, 10) { Votes = votes, Url = new Uri("https://www.themoviedb.org/" + path) }]
            : [];

    private static List<string> AlternativeTitles(List<TmdbAlternativeTitle>? titles)
        => (titles ?? [])
            .Select(t => NullIfEmpty(t.Title))
            .OfType<string>()
            .Where(t => t.Length <= 200)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxAlternativeTitles)
            .ToList();

    private static List<string> Names(List<TmdbNamed> items)
        => items.Select(i => NullIfEmpty(i.Name)).OfType<string>().ToList();

    private static Uri? WebUrl(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
