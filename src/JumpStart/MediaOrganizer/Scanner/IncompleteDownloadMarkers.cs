using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JumpStart.MediaOrganizer.Scanner;

/// <summary>
/// Names that show a download is not finished: a partial-download extension on the file, a sibling marker such as
/// "movie.mkv.part", or a downloader's unpack or failure folder.
/// </summary>
internal static class IncompleteDownloadMarkers
{
    private static readonly string[] _extensions = [".part", ".partial", ".!qb", ".!ut", ".crdownload", ".download", ".tmp", ".bc!", ".aria2"];
    private static readonly string[] _folderPrefixes = ["_UNPACK_", "_FAILED_"];

    /// <summary>Gets the partial-download extensions, with the leading dot.</summary>
    public static IReadOnlyList<string> Extensions => _extensions;

    /// <summary>Returns true when a folder name marks an unpack or a failed download.</summary>
    /// <param name="folderName">The folder's own name.</param>
    /// <returns>True for a marker folder.</returns>
    public static bool IsMarkerFolder(string folderName)
        => _folderPrefixes.Any(p => folderName.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns true when the file has a partial-download extension or a sibling marker.</summary>
    /// <param name="fileName">The file's own name.</param>
    /// <param name="siblingNames">Names of the other entries in the same folder.</param>
    /// <returns>True when the download looks unfinished.</returns>
    public static bool IsIncomplete(string fileName, ISet<string> siblingNames)
    {
        ArgumentNullException.ThrowIfNull(siblingNames);
        return HasIncompleteExtension(fileName) || _extensions.Any(e => siblingNames.Contains(fileName + e));
    }

    /// <summary>Checks one file on disk: its extension, sibling markers, and marker folders above it.</summary>
    /// <param name="path">The full file path.</param>
    /// <returns>True when the download looks unfinished.</returns>
    public static bool IsIncompleteOnDisk(string path)
    {
        var fileName = Path.GetFileName(path);
        if (HasIncompleteExtension(fileName))
        {
            return true;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
        {
            // Same rule as the scanner: a sibling such as "movie.mkv.part", compared without case.
            var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true, RecurseSubdirectories = false };
            var siblings = Directory.EnumerateFiles(directory, fileName + ".*", options)
                .Select(Path.GetFileName)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (IsIncomplete(fileName, siblings))
            {
                return true;
            }
        }

        for (var folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            if (IsMarkerFolder(Path.GetFileName(folder)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasIncompleteExtension(string fileName)
        => _extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
}
