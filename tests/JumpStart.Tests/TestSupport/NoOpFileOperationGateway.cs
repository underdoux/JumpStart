using System;
using System.IO;
using JumpStart.FileOperations;

namespace JumpStart.Tests.TestSupport;

/// <summary>
/// A gateway that performs the real filesystem work without fault injection.
/// Shared by tests that only exercise journal-backed behavior.
/// </summary>
public sealed class NoOpFileOperationGateway : IFileOperationGateway
{
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void AfterFileVerified(string path)
    {
    }

    public void ProbeWriteAccess(string directoryPath)
    {
        var probe = Path.Combine(directoryPath, ".jumpstart-write-probe-" + Guid.NewGuid().ToString("N"));
        using (File.Create(probe))
        {
        }

        File.Delete(probe);
    }

    public long GetAvailableFreeSpace(string directoryPath)
        => new DirectoryInfo(directoryPath).Root is { } root ? new DriveInfo(root.FullName).AvailableFreeSpace : 0;

    public void MoveFile(string sourcePath, string destinationPath) => File.Move(sourcePath, destinationPath);

    public void DeleteFile(string path) => File.Delete(path);

    public void DeleteVerifiedSource(string path) => File.Delete(path);

    public bool DeleteEmptyDirectory(string path)
    {
        if (!Directory.Exists(path) || Directory.GetFileSystemEntries(path).Length > 0)
        {
            return false;
        }

        Directory.Delete(path);
        return true;
    }
}
