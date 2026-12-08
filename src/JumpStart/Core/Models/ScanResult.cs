using System.Collections.Generic;

namespace JumpStart.Core.Models;

/// <summary>
/// The result of a read-only scan of one root.
/// </summary>
public sealed record ScanResult
{
    /// <summary>Gets the scanned root.</summary>
    public required string Root { get; init; }

    /// <summary>Gets the videos with their sidecars.</summary>
    public required IReadOnlyList<ScannedVideo> Videos { get; init; }

    /// <summary>Gets subtitle, NFO, artwork and chapter files that match no video by name.</summary>
    public required IReadOnlyList<ScannedFile> OrphanSidecars { get; init; }

    /// <summary>Gets the entries that were left out.</summary>
    public required IReadOnlyList<ScanSkip> Skipped { get; init; }

    /// <summary>Gets a value indicating whether the scan stopped at the file limit before the whole tree was read.</summary>
    public bool Truncated { get; init; }
}
