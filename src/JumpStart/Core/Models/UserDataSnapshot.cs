using System;

namespace JumpStart.Core.Models;

/// <summary>One Jellyfin user's watch data for a media item, captured before the item's file is moved.</summary>
public sealed record UserDataSnapshot
{
    /// <summary>Gets the Jellyfin user ID.</summary>
    public required Guid UserId { get; init; }

    /// <summary>Gets a value indicating whether the item was marked played.</summary>
    public bool Played { get; init; }

    /// <summary>Gets the play count.</summary>
    public int PlayCount { get; init; }

    /// <summary>Gets the resume position in ticks.</summary>
    public long PlaybackPositionTicks { get; init; }

    /// <summary>Gets a value indicating whether the item was a favorite.</summary>
    public bool IsFavorite { get; init; }

    /// <summary>Gets the user's rating, if any.</summary>
    public double? Rating { get; init; }

    /// <summary>Gets the last time the item was played, in UTC, if known.</summary>
    public DateTime? LastPlayedDate { get; init; }

    /// <summary>Gets a value indicating whether the snapshot holds nothing worth restoring.</summary>
    public bool IsEmpty => !Played && PlayCount == 0 && PlaybackPositionTicks == 0 && !IsFavorite && Rating is null && LastPlayedDate is null;
}
