using System;
using System.Text.RegularExpressions;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Parsing;

/// <summary>
/// Reads release details (resolution, source, codecs, edition) from a file name. Jellyfin's own parser removes
/// these words from titles but does not report them.
/// </summary>
internal static partial class MediaPropertiesParser
{
    private static readonly (Regex Pattern, string Value)[] _resolutions =
    [
        (Word("2160p|4k|uhd"), "2160p"),
        (Word("1080[pi]"), "1080p"),
        (Word("720p"), "720p"),
        (Word("576[pi]"), "576p"),
        (Word("480[pi]"), "480p"),
    ];

    private static readonly (Regex Pattern, string Value)[] _sources =
    [
        (Word("remux"), "Remux"),
        (Word("blu-?ray|bdrip|brrip|bd25|bd50"), "BluRay"),
        (Word("web-?dl"), "WEB-DL"),
        (Word("web-?rip"), "WEBRip"),
        (Word("hdtv"), "HDTV"),
        (Word("dvd-?rip"), "DVDRip"),
        (Word("dvd(?:5|9|r)?"), "DVD"),
        (Word("hdrip"), "HDRip"),
        (Word("web"), "WEB"),
    ];

    private static readonly (Regex Pattern, string Value)[] _codecs =
    [
        (Word("x265"), "x265"),
        (Word("x264"), "x264"),
        (Word(@"h\.?265|hevc"), "HEVC"),
        (Word(@"h\.?264|avc"), "H.264"),
        (Word("av1"), "AV1"),
        (Word("xvid"), "XviD"),
        (Word("divx"), "DivX"),
        (Word("vp9"), "VP9"),
    ];

    private static readonly (Regex Pattern, string Value)[] _audioCodecs =
    [
        (Word("truehd"), "TrueHD"),
        (Word(@"dts-?hd[ ._-]?ma"), "DTS-HD MA"),
        (Word("dts-?x"), "DTS-X"),
        (Word("dts"), "DTS"),
        (Word(@"e-?ac-?3|ddp(?:[0-9]\.[0-9])?|dd\+"), "EAC3"),
        (Word(@"ac-?3|dd(?:[0-9]\.[0-9])?"), "AC3"),
        (Word("aac(?:[0-9]\\.[0-9])?"), "AAC"),
        (Word("flac"), "FLAC"),
        (Word("opus"), "Opus"),
        (Word("mp3"), "MP3"),
    ];

    private static readonly (Regex Pattern, string Value)[] _editions =
    [
        (Word(@"director'?s[ ._-]?cut"), "Director's Cut"),
        (Word(@"extended(?:[ ._-](?:cut|edition))?"), "Extended Edition"),
        (Word(@"final[ ._-]cut"), "Final Cut"),
        (Word(@"theatrical(?:[ ._-](?:cut|edition))?"), "Theatrical Cut"),
        (Word(@"ultimate[ ._-](?:cut|edition)"), "Ultimate Edition"),
        (Word(@"special[ ._-]edition"), "Special Edition"),
        (Word(@"collector'?s[ ._-]edition"), "Collector's Edition"),
        (Word(@"anniversary[ ._-]edition"), "Anniversary Edition"),
        (Word("unrated"), "Unrated"),
        (Word("uncut"), "Uncut"),
        (Word("remastered"), "Remastered"),
        (Word("imax"), "IMAX"),
        (Word("criterion"), "Criterion"),
    ];

    /// <summary>
    /// Parses release details.
    /// </summary>
    /// <param name="name">The file name without extension.</param>
    /// <param name="title">The parsed title; edition words inside the title itself are ignored.</param>
    /// <returns>The details found.</returns>
    public static MediaProperties Parse(string name, string? title)
    {
        ArgumentNullException.ThrowIfNull(name);

        // Jellyfin's explicit edition tag wins: "Movie (2024) {edition-Director's Cut}".
        var tagged = EditionTag().Match(name);
        var edition = tagged.Success ? tagged.Groups["edition"].Value.Trim() : null;

        // Look only after the title, so "Charlotte's Web" has no WEB source and "The Extended Family" is no edition.
        var afterTitle = name;
        if (!string.IsNullOrEmpty(title))
        {
            var titleWords = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var index = titleWords.Length > 0 ? name.IndexOf(titleWords[^1], StringComparison.OrdinalIgnoreCase) : -1;
            afterTitle = index < 0 ? name : name[(index + titleWords[^1].Length)..];
        }

        return new MediaProperties
        {
            Resolution = First(_resolutions, afterTitle),
            Source = First(_sources, afterTitle),
            Codec = First(_codecs, afterTitle),
            AudioCodec = First(_audioCodecs, afterTitle),
            Edition = string.IsNullOrEmpty(edition) ? First(_editions, afterTitle) : edition,
        };
    }

    private static string? First((Regex Pattern, string Value)[] rules, string text)
        => Array.Find(rules, r => r.Pattern.IsMatch(text)).Value;

    // Matches a release word delimited by anything that is not a letter or digit (dots, spaces, brackets, dashes).
    private static Regex Word(string pattern)
        => new($"(?<![a-z0-9])(?:{pattern})(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    [GeneratedRegex(@"\{edition-(?<edition>[^}]{1,60})\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EditionTag();
}
