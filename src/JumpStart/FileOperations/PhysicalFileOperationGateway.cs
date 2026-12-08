using System;
using System.IO;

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

    private static bool IsCrossDevice(IOException exception)
    {
        var code = exception.HResult & 0xFFFF;
        return OperatingSystem.IsWindows() ? code == 17 : code == 18;
    }
}
