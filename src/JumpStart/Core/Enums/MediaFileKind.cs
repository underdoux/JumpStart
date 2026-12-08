using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// What a file found by the scanner is, judged by its extension.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every scanned file has a kind; Other covers the rest.")]
public enum MediaFileKind
{
    /// <summary>A video file.</summary>
    Video = 1,

    /// <summary>A subtitle file.</summary>
    Subtitle = 2,

    /// <summary>An NFO metadata file.</summary>
    Nfo = 3,

    /// <summary>An image.</summary>
    Artwork = 4,

    /// <summary>A chapter or edit decision list file.</summary>
    Chapter = 5,

    /// <summary>Anything else.</summary>
    Other = 6,
}
