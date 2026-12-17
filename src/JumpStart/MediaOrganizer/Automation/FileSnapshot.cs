using System;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// What one look at a file on disk showed.
/// </summary>
/// <param name="Length">The size in bytes.</param>
/// <param name="LastWriteTimeUtc">The last modification time.</param>
/// <param name="HasIncompleteMarker">True when a partial-download extension, sibling marker or unpack folder applies.</param>
public sealed record FileSnapshot(long Length, DateTimeOffset LastWriteTimeUtc, bool HasIncompleteMarker);
