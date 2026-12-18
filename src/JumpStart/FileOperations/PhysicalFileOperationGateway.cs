using System;
using System.IO;
using System.Linq;

namespace JumpStart.FileOperations;

/// <summary>Physical filesystem implementation of the file operation gateway.</summary>
internal sealed class PhysicalFileOperationGateway : IFileOperationGateway
{
    /// <inheritdoc />
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public void AfterFileVerified(string path)
    {
        // The production gateway has no work at this fault-injection boundary.
    }

    /// <inheritdoc />
    public void ProbeWriteAccess(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException("The destination probe directory does not exist.");
        }

        var probePath = Path.Combine(directoryPath, ".jumpstart-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        finally
        {
            if (File.Exists(probePath))
            {
                File.Delete(probePath);
            }
        }
    }

    /// <inheritdoc />
    public long GetAvailableFreeSpace(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException("The destination volume probe directory does not exist.");
        }

        var canonicalPath = Path.GetFullPath(directoryPath);
        var drive = DriveInfo.GetDrives()
            .Where(candidate =>
            {
                var candidateRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate.Name));
                return string.Equals(candidateRoot, canonicalPath, PathValidator.Comparison)
                    || PathValidator.IsBelow(candidateRoot, canonicalPath);
            })
            .OrderByDescending(candidate => candidate.Name.Length)
            .FirstOrDefault();

        if (drive is null || !drive.IsReady)
        {
            throw new IOException("Jump Start could not determine available space on the destination volume.");
        }

        return drive.AvailableFreeSpace;
    }

    /// <inheritdoc />
    public void MoveFile(string sourcePath, string destinationPath)
    {
        try
        {
            File.Move(sourcePath, destinationPath, overwrite: false);
        }
        catch (IOException ex) when (IsCrossDevice(ex))
        {
            throw new CrossDeviceFileMoveException("The file is on another volume.", ex);
        }
    }

    /// <inheritdoc />
    public void DeleteFile(string path) => File.Delete(path);

    /// <inheritdoc />
    public void DeleteVerifiedSource(string path) => File.Delete(path);

    /// <inheritdoc />
    public bool DeleteEmptyDirectory(string path)
    {
        if (!Directory.Exists(path) || Directory.EnumerateFileSystemEntries(path).Any())
        {
            return false;
        }

        Directory.Delete(path);
        return true;
    }

    private static bool IsCrossDevice(IOException exception)
    {
        var code = exception.HResult & 0xFFFF;
        return OperatingSystem.IsWindows() ? code == 17 : code == 18;
    }
}
