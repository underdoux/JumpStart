using System.IO;

namespace JumpStart.FileOperations;

/// <summary>The minimal physical filesystem operation that is injected for fault testing.</summary>
internal interface IFileOperationGateway
{
    /// <summary>Creates a directory. Every ancestor stays inside the configured root.</summary>
    /// <param name="path">The destination directory.</param>
    void CreateDirectory(string path);

    /// <summary>Notifies the fault-test seam after a file has passed its expected-content verification.</summary>
    /// <param name="path">The verified file path.</param>
    void AfterFileVerified(string path);

    /// <summary>Creates and removes a temporary file to verify write access to an existing destination directory.</summary>
    /// <param name="directoryPath">The existing destination directory to probe.</param>
    void ProbeWriteAccess(string directoryPath);

    /// <summary>Gets the free bytes available to the current process on a destination volume.</summary>
    /// <param name="directoryPath">An existing directory on the destination volume.</param>
    /// <returns>The currently available byte count.</returns>
    long GetAvailableFreeSpace(string directoryPath);

    /// <summary>Moves a file without overwrite. Throws <see cref="CrossDeviceFileMoveException"/> across volumes.</summary>
    /// <param name="sourcePath">The existing source file.</param>
    /// <param name="destinationPath">The destination path, which must not exist.</param>
    void MoveFile(string sourcePath, string destinationPath);

    /// <summary>Deletes a file that Jump Start itself created and has verified (a retained-source copy or its own staging file).</summary>
    /// <param name="path">The file to delete.</param>
    void DeleteFile(string path);

    /// <summary>
    /// Deletes an original file on another volume after its copy was verified at the destination and the original still
    /// matched its journaled fingerprint. Used only when the user turned on removal of cross-volume originals.
    /// </summary>
    /// <param name="path">The verified original file.</param>
    void DeleteVerifiedSource(string path);

    /// <summary>Deletes a folder that Jump Start created, only when it is empty.</summary>
    /// <param name="path">The folder to delete.</param>
    /// <returns><see langword="true"/> when the folder was removed; <see langword="false"/> when it was absent or not empty.</returns>
    bool DeleteEmptyDirectory(string path);
}

/// <summary>Signals the platform's cross-device move error.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "This internal signal is created only by the filesystem gateway.")]
internal sealed class CrossDeviceFileMoveException : IOException
{
    public CrossDeviceFileMoveException(string message, IOException innerException)
        : base(message, innerException)
    {
    }
}
