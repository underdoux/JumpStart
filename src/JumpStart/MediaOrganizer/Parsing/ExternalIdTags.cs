using System;
using System.Text.RegularExpressions;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Parsing;

/// <summary>
/// Reads Jellyfin-style provider ID tags from names: <c>[tmdbid-603]</c>, <c>[tmdbid=603]</c>, <c>{tmdb-603}</c>,
/// <c>[imdbid-tt0133093]</c>, <c>{imdb-tt0133093}</c>, <c>[tvdbid-81189]</c>.
/// </summary>
internal static partial class ExternalIdTags
{
    /// <summary>
    /// Extracts the IDs from a name and returns the name without the tags.
    /// </summary>
    /// <param name="name">A file or folder name.</param>
    /// <returns>The IDs found and the remaining name.</returns>
    public static (ExternalIds Ids, string Remainder) Extract(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var ids = ExternalIds.Empty;
        foreach (Match match in Tag().Matches(name))
        {
            var value = match.Groups["value"].Value;
            ids = match.Groups["provider"].Value.ToUpperInvariant() switch
            {
                "TMDB" or "TMDBID" => ids.Merge(new ExternalIds { Tmdb = value }),
                "IMDB" or "IMDBID" => ids.Merge(new ExternalIds { Imdb = value }),
                _ => ids.Merge(new ExternalIds { Tvdb = value }),
            };
        }

        return (ids, Tag().Replace(name, " ").Trim());
    }

    [GeneratedRegex(@"[\[{](?<provider>tmdbid|tmdb|imdbid|imdb|tvdbid|tvdb)[-=](?<value>[a-z0-9]{1,20})[\]}]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tag();
}
