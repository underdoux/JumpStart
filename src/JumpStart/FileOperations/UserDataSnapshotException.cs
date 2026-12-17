using System;

namespace JumpStart.FileOperations;

/// <summary>Thrown when Jellyfin has an item for a media file but its users' watch data could not be read.</summary>
public sealed class UserDataSnapshotException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="UserDataSnapshotException"/> class.</summary>
    public UserDataSnapshotException()
        : base("Jump Start could not read the watched status of this item, so nothing was moved. Try again after Jellyfin finishes its current work.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UserDataSnapshotException"/> class.</summary>
    /// <param name="message">The safe message.</param>
    public UserDataSnapshotException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UserDataSnapshotException"/> class.</summary>
    /// <param name="message">The safe message.</param>
    /// <param name="innerException">The underlying failure.</param>
    public UserDataSnapshotException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
