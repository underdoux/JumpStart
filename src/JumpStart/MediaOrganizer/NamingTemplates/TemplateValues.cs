using System.Globalization;
using System.Linq;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// The values a naming template can use. Empty or null values make conditional sections disappear.
/// </summary>
internal sealed record TemplateValues
{
    public string? Title { get; init; }

    public string? OriginalTitle { get; init; }

    public int? Year { get; init; }

    public string? SeriesTitle { get; init; }

    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    public int? EpisodeNumberEnd { get; init; }

    public int? AbsoluteNumber { get; init; }

    public string? EpisodeTitle { get; init; }

    public string? Edition { get; init; }

    public string? Resolution { get; init; }

    public string? Source { get; init; }

    public string? Codec { get; init; }

    public string? AudioCodec { get; init; }

    public int? Part { get; init; }

    public string? TmdbId { get; init; }

    /// <summary>Gets the source and resolution together, for example "WEB-DL 1080p".</summary>
    public string? Quality => string.Join(' ', new[] { Source, Resolution }.Where(v => !string.IsNullOrWhiteSpace(v))) is { Length: > 0 } q ? q : null;

    /// <summary>Gets the Jellyfin-style ID tag, for example "[tmdbid-603]".</summary>
    public string? ProviderId => string.IsNullOrEmpty(TmdbId) ? null : "[tmdbid-" + TmdbId + "]";

    /// <summary>
    /// Returns the value of a token as text, formatted with <paramref name="format"/> for numbers.
    /// </summary>
    /// <param name="token">A token from <see cref="TemplateTokens"/>.</param>
    /// <param name="format">A validated numeric format, or null.</param>
    /// <returns>The text, or null if the value is empty.</returns>
    public string? Get(string token, string? format) => token switch
    {
        TemplateTokens.Title => Title,
        TemplateTokens.OriginalTitle => OriginalTitle,
        TemplateTokens.Year => Number(Year, format),
        TemplateTokens.SeriesTitle => SeriesTitle,
        TemplateTokens.SeasonNumber => Number(SeasonNumber, format),
        TemplateTokens.EpisodeNumber => Number(EpisodeNumber, format),
        TemplateTokens.EpisodeNumberEnd => Number(EpisodeNumberEnd, format),
        TemplateTokens.AbsoluteNumber => Number(AbsoluteNumber, format),
        TemplateTokens.EpisodeTitle => EpisodeTitle,
        TemplateTokens.Edition => Edition,
        TemplateTokens.Resolution => Resolution,
        TemplateTokens.Quality => Quality,
        TemplateTokens.Source => Source,
        TemplateTokens.Codec => Codec,
        TemplateTokens.AudioCodec => AudioCodec,
        TemplateTokens.Part => Number(Part, format),
        TemplateTokens.ProviderId => ProviderId,
        _ => null,
    };

    private static string? Number(int? value, string? format)
        => value?.ToString(format, CultureInfo.InvariantCulture);
}
