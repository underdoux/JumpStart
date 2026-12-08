namespace JumpStart.Core.Models;

/// <summary>
/// Release details read from a file name (resolution, source, codecs, edition). Values are canonical spellings,
/// for example "2160p", "WEB-DL", "x265", "EAC3", "Director's Cut".
/// </summary>
public sealed record MediaProperties
{
    /// <summary>Gets an instance with no values.</summary>
    public static MediaProperties Empty { get; } = new();

    /// <summary>Gets the resolution, for example "1080p".</summary>
    public string? Resolution { get; init; }

    /// <summary>Gets the source, for example "BluRay".</summary>
    public string? Source { get; init; }

    /// <summary>Gets the video codec, for example "x264".</summary>
    public string? Codec { get; init; }

    /// <summary>Gets the audio codec, for example "DTS-HD MA".</summary>
    public string? AudioCodec { get; init; }

    /// <summary>Gets the edition, for example "Extended Edition".</summary>
    public string? Edition { get; init; }
}
