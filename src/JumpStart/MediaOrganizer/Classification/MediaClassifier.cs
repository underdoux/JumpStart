using System;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Classification;

/// <summary>
/// Assigns a content type to a parsed name (ARCHITECTURE §6, first matching rule wins).
/// A file is never a movie merely because it is a video.
/// </summary>
internal static class MediaClassifier
{
    /// <summary>
    /// Classifies a parsed name.
    /// </summary>
    /// <param name="name">The parsed name.</param>
    /// <param name="rootKind">The kind of root the file was found in.</param>
    /// <returns>The class, whether it is anime, and the rule that decided.</returns>
    public static (MediaClass Class, bool IsAnime, string Reason) Classify(ParsedMediaName name, OrganizerRootKind rootKind)
    {
        ArgumentNullException.ThrowIfNull(name);
        var isAnime = rootKind == OrganizerRootKind.Anime;

        if (name.ExtraType is not null)
        {
            return (MediaClass.Extra, isAnime, $"Jellyfin naming rules mark it as an extra ({name.ExtraType})");
        }

        var episodeSignal = name.HasEpisodePattern
            || name.AirDate is not null
            || (name.EpisodeNumber is not null && name.InSeasonFolder)
            || (name.AbsoluteNumber is not null && rootKind is OrganizerRootKind.Tv or OrganizerRootKind.Anime);
        if (episodeSignal && rootKind != OrganizerRootKind.Movies)
        {
            return name.SeasonNumber == 0
                ? (MediaClass.Special, isAnime, "season 0 or a specials folder")
                : (MediaClass.Episode, isAnime, name.HasEpisodePattern ? "episode pattern in the file name" : "episode number inside a series folder");
        }

        if (string.IsNullOrWhiteSpace(name.Title))
        {
            return (MediaClass.Unknown, isAnime, "no title could be read from the name");
        }

        if (rootKind == OrganizerRootKind.Tv)
        {
            return (MediaClass.Unknown, isAnime, "no season and episode number in a TV root");
        }

        if (name.Part is not null)
        {
            return (MediaClass.MultiPartMovie, isAnime, "one part of a stacked movie");
        }

        // Outside a movies root, a bare title is too weak: a year or a provider ID must back it up.
        if (rootKind is OrganizerRootKind.Movies or OrganizerRootKind.Anime || name.Year is not null || !name.Ids.IsEmpty)
        {
            return (MediaClass.Movie, isAnime, rootKind == OrganizerRootKind.Movies ? "video in the movies root" : "title with a year or provider ID");
        }

        return (MediaClass.Unknown, isAnime, "a title without a year or ID is not enough to call it a movie");
    }
}
