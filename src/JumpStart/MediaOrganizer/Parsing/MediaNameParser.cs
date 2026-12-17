using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Emby.Naming.Common;
using Emby.Naming.TV;
using Emby.Naming.Video;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Parsing;

/// <summary>
/// Parses file and folder names with Jellyfin's own Emby.Naming rules, so Jump Start and Jellyfin read names the
/// same way, and adds what Emby.Naming does not report (release details, ID tags, folder context).
/// </summary>
internal sealed partial class MediaNameParser
{
    private readonly NamingOptions _options = new();
    private readonly EpisodeResolver _episodeResolver;

    public MediaNameParser()
    {
        _episodeResolver = new EpisodeResolver(_options);
    }

    /// <summary>Gets Jellyfin's naming options (video and subtitle extensions, stacking rules).</summary>
    public NamingOptions Options => _options;

    /// <summary>
    /// Parses a video path.
    /// </summary>
    /// <param name="path">The video's full path.</param>
    /// <param name="root">The scanned root that contains it.</param>
    /// <param name="rootKind">The root's kind; absolute episode numbers are only read in TV and anime roots.</param>
    /// <param name="stackName">For a part of a multi-part movie, the stack name from Jellyfin's stack resolver.</param>
    /// <param name="part">The part number, if the file is part of a stack.</param>
    /// <returns>What the names say.</returns>
    public ParsedMediaName Parse(string path, string root, OrganizerRootKind rootKind, string? stackName = null, int? part = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(root);

        var folders = FoldersBelowRoot(path, root);
        var fileStem = Path.GetFileNameWithoutExtension(path);
        var ids = folders.Append(fileStem).Aggregate(ExternalIds.Empty, (acc, name) => ExternalIdTags.Extract(name).Ids.Merge(acc));

        var extra = ExtraRuleResolver.GetExtraInfo(path, _options, root).ExtraType;
        if (extra is not null)
        {
            var extraVideo = VideoResolver.ResolveFile(path, _options, root);
            return new ParsedMediaName { Title = CleanTitle(extraVideo?.Name), ExtraType = extra.ToString(), Ids = ids };
        }

        var seasonFolder = SeasonOf(folders, root, rootKind);
        var episode = rootKind == OrganizerRootKind.Movies
            ? null
            : _episodeResolver.Resolve(path, false, null, null, true, true);

        // In Emby.Naming 12.0, supportsAbsoluteNumbers=false stops "S01E02" and "1x05" from parsing while it reads
        // the year in "The.Matrix.1999" as S19E99, so the resolver always runs with true. An inbox mixes movies and
        // episodes, so there only an explicit marker (S01E02, 1x02), a date or a season folder makes an episode;
        // a bare or absolute number does not.
        if (rootKind == OrganizerRootKind.Inbox
            && episode is not null
            && !episode.IsByDate
            && seasonFolder is null
            && !ExplicitEpisodeMarker().IsMatch(fileStem))
        {
            episode = null;
        }

        var explicitPattern = episode is not null && ((episode.SeasonNumber is not null && episode.EpisodeNumber is not null) || episode.IsByDate);
        var looksLikeEpisode = explicitPattern
            || (episode?.EpisodeNumber is not null && (seasonFolder is not null || rootKind is OrganizerRootKind.Tv or OrganizerRootKind.Anime));

        if (looksLikeEpisode)
        {
            return ParseEpisode(episode!, folders, seasonFolder, fileStem, rootKind, ids, explicitPattern);
        }

        return ParseMovie(path, root, folders, fileStem, stackName, part, ids, rootKind);
    }

    private static List<string> FoldersBelowRoot(string path, string root)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path) ?? root);
        return relative == "."
            ? []
            : relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static string? CleanTitle(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var text = ExternalIdTags.Extract(name).Remainder;
        text = LeadingGroupTag().Replace(text, string.Empty);

        // Release names use dots or underscores for spaces; titles with real spaces keep their dots ("Mr. Robot").
        text = text.Contains(' ', StringComparison.Ordinal) ? text.Replace('_', ' ') : text.Replace('.', ' ').Replace('_', ' ');
        text = Whitespace().Replace(text, " ").Trim(' ', '-');
        return text.Length == 0 ? null : text;
    }

    private static (string Title, int? Year)? FolderTitle(string folder)
    {
        var cleaned = CleanTitle(folder);
        if (cleaned is null)
        {
            return null;
        }

        var match = TitleWithYear().Match(cleaned);
        return match.Success
            ? (match.Groups["title"].Value.Trim(), int.Parse(match.Groups["year"].Value, System.Globalization.CultureInfo.InvariantCulture))
            : (cleaned, null);
    }

    private static int? SeasonOf(List<string> folders, string root, OrganizerRootKind rootKind)
    {
        if (folders.Count == 0 || rootKind == OrganizerRootKind.Movies)
        {
            return null;
        }

        var parent = Path.Combine(root, Path.Combine(folders.ToArray()));
        var parentOfParent = folders.Count > 1
            ? Path.Combine(root, Path.Combine(folders.Take(folders.Count - 1).ToArray()))
            : root;
        var result = SeasonPathParser.Parse(parent, parentOfParent, true, false);
        return result.Success ? result.SeasonNumber : null;
    }

    private static ParsedMediaName ParseEpisode(EpisodeInfo episode, List<string> folders, int? seasonFolder, string fileStem, OrganizerRootKind rootKind, ExternalIds ids, bool explicitPattern)
    {
        // The series folder sits above a season folder, or directly holds the episodes.
        var seriesFolderIndex = seasonFolder is not null ? folders.Count - 2 : folders.Count - 1;
        var seriesFolder = seriesFolderIndex >= 0 ? FolderTitle(folders[seriesFolderIndex]) : null;

        // In a TV or anime root the series folder names the show; in an inbox the file name is more reliable.
        var fromFile = CleanTitle(episode.SeriesName);
        var useFolder = seriesFolder is not null && (rootKind != OrganizerRootKind.Inbox || fromFile is null);
        var title = useFolder ? seriesFolder!.Value.Title : fromFile;
        var year = useFolder ? seriesFolder!.Value.Year : null;

        var season = episode.SeasonNumber ?? seasonFolder;
        var absolute = season is null && !episode.IsByDate ? episode.EpisodeNumber : null;

        return new ParsedMediaName
        {
            Title = title,
            Year = year,
            SeasonNumber = season,
            EpisodeNumber = absolute is null ? episode.EpisodeNumber : null,
            EpisodeNumberEnd = episode.EndingEpisodeNumber,
            AbsoluteNumber = absolute,
            AirDate = episode.IsByDate && episode.Year is int y && episode.Month is int m && episode.Day is int d && IsValidDate(y, m, d) ? new DateOnly(y, m, d) : null,
            HasEpisodePattern = explicitPattern,
            InSeasonFolder = seasonFolder is not null,
            Ids = ids,
            Properties = MediaPropertiesParser.Parse(fileStem, fromFile ?? title),
        };
    }

    private static bool IsValidDate(int year, int month, int day)
        => year is >= 1900 and <= 2200 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    [GeneratedRegex(@"^\s*\[[^\]]{1,60}\]\s*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeadingGroupTag();

    [GeneratedRegex(@"(?<![a-z0-9])s[0-9]{1,4}[ ._-]?e[0-9]{1,4}|(?<![a-z0-9])[0-9]{1,2}x[0-9]{2,3}(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ExplicitEpisodeMarker();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^(?<title>.+?)\s*\(?(?<year>(?:18|19|20)[0-9]{2})\)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TitleWithYear();

    private ParsedMediaName ParseMovie(string path, string root, List<string> folders, string fileStem, string? stackName, int? part, ExternalIds ids, OrganizerRootKind rootKind)
    {
        var video = stackName is null
            ? VideoResolver.ResolveFile(path, _options, root)
            : VideoResolver.ResolveDirectory(Path.Combine(Path.GetDirectoryName(path) ?? root, stackName), _options, true, root);
        var title = CleanTitle(video?.Name);
        var year = video?.Year;

        // A movie folder ("Interstellar (2014)") is the better source when the file name lacks a year or a title.
        if (folders.Count > 0 && rootKind != OrganizerRootKind.Tv)
        {
            var folder = VideoResolver.ResolveDirectory(Path.GetDirectoryName(path)!, _options, true, root);
            var folderTitle = CleanTitle(folder?.Name);
            if (folderTitle is not null && ((folder!.Year is not null && year is null) || title is null))
            {
                title = folderTitle;
                year = folder.Year;
            }
        }

        return new ParsedMediaName
        {
            Title = title,
            Year = year,
            Part = part,
            Ids = ids,
            Properties = MediaPropertiesParser.Parse(fileStem, title),
        };
    }
}
