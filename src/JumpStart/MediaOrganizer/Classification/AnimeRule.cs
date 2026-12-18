using System;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Classification;

/// <summary>
/// Decides whether identified metadata is anime, so an inbox item can go to the Anime root.
/// </summary>
internal static class AnimeRule
{
    /// <summary>
    /// Returns true for a Japanese-language title that the provider files under animation.
    /// </summary>
    /// <param name="record">The merged metadata of the movie or series.</param>
    /// <returns><c>true</c> when the title counts as anime.</returns>
    public static bool IsAnime(ProviderRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.IsAnimation && string.Equals(record.OriginalLanguage, "ja", StringComparison.OrdinalIgnoreCase);
    }
}
