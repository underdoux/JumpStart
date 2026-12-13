using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// Why the scanner left an entry out.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every skip has a reason; zero is deliberately invalid.")]
public enum ScanSkipReason
{
    /// <summary>A symbolic link or junction; links are never followed.</summary>
    SymbolicLink = 1,

    /// <summary>The file is still downloading (partial-download extension, marker file or unpack folder).</summary>
    IncompleteDownload = 2,

    /// <summary>The entry could not be read.</summary>
    Inaccessible = 3,

    /// <summary>The folder is nested deeper than the scanner descends.</summary>
    TooDeep = 4,

    /// <summary>A per-video trickplay preview folder; directory trees are not moved yet.</summary>
    TrickplayFolder = 5,
}
