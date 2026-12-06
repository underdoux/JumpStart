using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// The tokens templates may use, which template kinds may use them, and which they must contain.
/// </summary>
internal static class TemplateTokens
{
    public const string Title = "Title";
    public const string OriginalTitle = "OriginalTitle";
    public const string Year = "Year";
    public const string SeriesTitle = "SeriesTitle";
    public const string SeasonNumber = "SeasonNumber";
    public const string EpisodeNumber = "EpisodeNumber";
    public const string EpisodeNumberEnd = "EpisodeNumberEnd";
    public const string AbsoluteNumber = "AbsoluteNumber";
    public const string EpisodeTitle = "EpisodeTitle";
    public const string Edition = "Edition";
    public const string Resolution = "Resolution";
    public const string Quality = "Quality";
    public const string Source = "Source";
    public const string Codec = "Codec";
    public const string AudioCodec = "AudioCodec";
    public const string Part = "Part";
    public const string ProviderId = "ProviderID";

    private static readonly string[] _releaseDetails = [Resolution, Quality, Source, Codec, AudioCodec];

    private static readonly Dictionary<TemplateKind, string[]> _allowed = new()
    {
        [TemplateKind.MovieFolder] = [Title, OriginalTitle, Year, ProviderId],
        [TemplateKind.MovieFile] = [Title, OriginalTitle, Year, Edition, Part, ProviderId, .. _releaseDetails],
        [TemplateKind.SeriesFolder] = [SeriesTitle, Year, ProviderId],
        [TemplateKind.SeasonFolder] = [SeasonNumber, SeriesTitle, Year],
        [TemplateKind.EpisodeFile] = [SeriesTitle, Year, SeasonNumber, EpisodeNumber, EpisodeNumberEnd, EpisodeTitle, Edition, .. _releaseDetails],
        [TemplateKind.AnimeAbsoluteEpisodeFile] = [SeriesTitle, Year, AbsoluteNumber, EpisodeTitle, .. _releaseDetails],
    };

    // Tokens that keep two different items from rendering to the same name; they must sit outside optional sections.
    private static readonly Dictionary<TemplateKind, string[]> _required = new()
    {
        [TemplateKind.MovieFolder] = [Title],
        [TemplateKind.MovieFile] = [Title],
        [TemplateKind.SeriesFolder] = [SeriesTitle],
        [TemplateKind.SeasonFolder] = [SeasonNumber],
        [TemplateKind.EpisodeFile] = [SeasonNumber, EpisodeNumber],
        [TemplateKind.AnimeAbsoluteEpisodeFile] = [AbsoluteNumber],
    };

    private static readonly string[] _all = _allowed.Values.SelectMany(v => v).Distinct(StringComparer.Ordinal).ToArray();

    private static readonly string[] _numeric = [Year, SeasonNumber, EpisodeNumber, EpisodeNumberEnd, AbsoluteNumber, Part];

    /// <summary>Gets the tokens whose values are free text and may be shortened to fit the length limit.</summary>
    public static IReadOnlyList<string> Shortenable { get; } = [Title, OriginalTitle, SeriesTitle, EpisodeTitle, Edition];

    public static string? Canonical(string name)
        => Array.Find(_all, t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));

    public static bool IsNumeric(string token) => _numeric.Contains(token, StringComparer.Ordinal);

    public static IReadOnlyList<string> Allowed(TemplateKind kind) => _allowed[kind];

    public static IReadOnlyList<string> Required(TemplateKind kind) => _required[kind];
}
