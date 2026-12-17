namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Reads the facts the stability monitor needs. Never changes a file.
/// </summary>
public interface IFileProbe
{
    /// <summary>Looks at a file.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The snapshot, or null when the file is missing, is a link, or cannot be read.</returns>
    FileSnapshot? Probe(string path);

    /// <summary>Returns true when no other program appears to be writing the file.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>True when the file could be opened as the platform allows.</returns>
    bool IsFreeOfWriters(string path);
}
