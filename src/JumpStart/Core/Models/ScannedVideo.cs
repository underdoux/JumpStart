using System.Collections.Generic;

namespace JumpStart.Core.Models;

/// <summary>
/// A video together with the sidecars that belong to it by name.
/// </summary>
/// <param name="File">The video file.</param>
/// <param name="Sidecars">Files in the same folder named after the video's stem followed by "." or "-".</param>
/// <param name="AmbiguousSidecars">Files that could belong to this video or to another one in the same folder.</param>
public sealed record ScannedVideo(ScannedFile File, IReadOnlyList<ScannedFile> Sidecars, IReadOnlyList<ScannedFile> AmbiguousSidecars);
