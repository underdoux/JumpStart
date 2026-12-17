using System;
using System.IO;
using System.Security;
using JumpStart.MediaOrganizer.Scanner;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Reads files from the real filesystem. Opening for the writer check is read-only.
/// </summary>
public sealed class FileSystemFileProbe : IFileProbe
{
    /// <inheritdoc />
    public FileSnapshot? Probe(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.LinkTarget is not null)
            {
                return null;
            }

            return new FileSnapshot(file.Length, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), IncompleteDownloadMarkers.IsIncompleteOnDisk(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool IsFreeOfWriters(string path)
    {
        // Windows: sharing nothing fails while a downloader still has the file open.
        // Elsewhere advisory locks are unreliable, so read access plus the unchanged checks must do.
        var share = OperatingSystem.IsWindows() ? FileShare.None : FileShare.ReadWrite;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
