using System;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;

namespace JumpStart.Jellyfin;

/// <summary>
/// Applies "Preserve existing metadata": during a refresh Jellyfin starts by itself, Jump Start returns the item's
/// current value for every field that already has one, so its result changes nothing that is already filled in.
/// </summary>
/// <remarks>
/// Ratings are left out on purpose: keeping them current is what the rating sources are for, and a user who wants
/// their own rating can lock the field in Jellyfin. Provider IDs, season and episode numbers are identity, not
/// metadata, and are never replaced.
/// </remarks>
internal static class ExistingMetadataKeeper
{
    /// <summary>
    /// Returns whether the existing values should be kept for this refresh.
    /// </summary>
    /// <param name="preserveExisting">The "Preserve existing metadata" setting.</param>
    /// <param name="isAutomated">Whether Jellyfin started the refresh by itself (scan, schedule, Identify) rather than an administrator's "Refresh metadata".</param>
    /// <param name="existing">The item already in the library, or <c>null</c> when there is none.</param>
    /// <returns><c>true</c> when filled fields must be kept.</returns>
    /// <remarks>An item that was never refreshed holds only what Jellyfin read from the file name, which providers are meant to replace.</remarks>
    public static bool Applies(bool preserveExisting, bool isAutomated, BaseItem? existing)
        => preserveExisting && isAutomated && existing is not null && existing.DateLastRefreshed != default;

    /// <summary>
    /// Copies every filled field of <paramref name="existing"/> over the matching field of the result.
    /// </summary>
    /// <typeparam name="T">The Jellyfin item type.</typeparam>
    /// <param name="result">Jump Start's result for the item.</param>
    /// <param name="existing">The item already in the library.</param>
    /// <param name="existingHasPeople">Whether the existing item already has cast or crew.</param>
    public static void KeepFilledFields<T>(MetadataResult<T> result, BaseItem existing, bool existingHasPeople)
        where T : BaseItem
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(existing);

        var item = result.Item;
        if (item is null)
        {
            return;
        }

        item.Name = Keep(existing.Name, item.Name);
        item.OriginalTitle = Keep(existing.OriginalTitle, item.OriginalTitle);
        item.Overview = Keep(existing.Overview, item.Overview);
        item.Tagline = Keep(existing.Tagline, item.Tagline);
        item.OfficialRating = Keep(existing.OfficialRating, item.OfficialRating);
        item.HomePageUrl = Keep(existing.HomePageUrl, item.HomePageUrl);
        item.PremiereDate = existing.PremiereDate ?? item.PremiereDate;
        item.ProductionYear = existing.ProductionYear ?? item.ProductionYear;
        item.EndDate = existing.EndDate ?? item.EndDate;
        item.RunTimeTicks = existing.RunTimeTicks ?? item.RunTimeTicks;
        item.Genres = Keep(existing.Genres, item.Genres);
        item.Studios = Keep(existing.Studios, item.Studios);
        item.ProductionLocations = Keep(existing.ProductionLocations, item.ProductionLocations);
        item.Tags = Keep(existing.Tags, item.Tags);

        if (item is Movie movie && existing is Movie existingMovie)
        {
            movie.CollectionName = Keep(existingMovie.CollectionName, movie.CollectionName);
        }

        if (item is Series series && existing is Series existingSeries)
        {
            series.Status = existingSeries.Status ?? series.Status;
        }

        // An empty list lets Jellyfin keep the people it already has.
        if (existingHasPeople)
        {
            result.ResetPeople();
        }
    }

    private static string? Keep(string? existing, string? incoming)
        => string.IsNullOrWhiteSpace(existing) ? incoming : existing;

    private static string[] Keep(string[]? existing, string[]? incoming)
        => existing is { Length: > 0 } ? existing : incoming ?? [];
}
