namespace JumpStart.Core.Enums;

/// <summary>
/// The content type assigned to a video file by the classifier.
/// </summary>
public enum MediaClass
{
    /// <summary>No rule matched; the file needs manual review. A video is never a movie just because it is a video.</summary>
    Unknown = 0,

    /// <summary>A feature film.</summary>
    Movie = 1,

    /// <summary>One part of a movie split across several files (cd1, part2, …).</summary>
    MultiPartMovie = 2,

    /// <summary>An episode of a series.</summary>
    Episode = 3,

    /// <summary>A season 0 episode.</summary>
    Special = 4,

    /// <summary>A trailer, featurette or other extra.</summary>
    Extra = 5,
}
