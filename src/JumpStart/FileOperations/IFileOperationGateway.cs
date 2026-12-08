using System.IO;

namespace JumpStart.FileOperations;

/// <summary>The minimal physical filesystem operation that is injected for fault testing.</summary>
internal interface IFileOperationGateway
{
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
