using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// A regular file found by the scanner.
/// </summary>
/// <param name="Path">The full path.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="LastWriteTimeUtc">The last write time.</param>
/// <param name="Kind">The file kind.</param>
public sealed record ScannedFile(string Path, long Size, DateTime LastWriteTimeUtc, MediaFileKind Kind)
{
    /// <summary>Gets the file name with extension.</summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Gets the containing folder.</summary>
    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    /// <summary>Gets the file name without its last extension.</summary>
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Gets the last extension including the dot, for example ".mkv".</summary>
    public string Extension => System.IO.Path.GetExtension(Path);
}
