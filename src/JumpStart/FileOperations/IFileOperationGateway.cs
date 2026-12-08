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

    /// <summary>Moves a file without overwrite. Throws <see cref="CrossDeviceFileMoveException"/> across volumes.</summary>
    /// <param name="sourcePath">The existing source file.</param>
    /// <param name="destinationPath">The destination path, which must not exist.</param>
    void MoveFile(string sourcePath, string destinationPath);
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
