using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Emby.Naming.Common;
using Emby.Naming.Video;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.MediaOrganizer.Scanner;

/// <summary>
/// Read-only enumeration of a root (ARCHITECTURE §6). Links are never followed, hidden and system entries are
/// ignored, unfinished downloads are reported and left out, and sidecars are grouped with videos by name.
/// </summary>
internal sealed class MediaScanner
{
    /// <summary>Deepest folder level below the root that is read.</summary>
    public const int MaxDepth = 16;

    private static readonly string[] _incompleteExtensions = [".part", ".partial", ".!qb", ".!ut", ".crdownload", ".download", ".tmp", ".bc!", ".aria2"];
    private static readonly string[] _incompleteFolderPrefixes = ["_UNPACK_", "_FAILED_"];
    private static readonly string[] _ignoredFolders = ["@eaDir", "#recycle", "$RECYCLE.BIN", "lost+found", ".trickplay"];
    private static readonly string[] _subtitleExtensions = [".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".sup", ".smi"];
    private static readonly string[] _artworkExtensions = [".jpg", ".jpeg", ".png", ".webp", ".tbn"];
    private static readonly string[] _chapterExtensions = [".edl", ".xml", ".txt"];

    private readonly HashSet<string> _videoExtensions;
    private readonly HashSet<string> _subtitles;
    private readonly NamingOptions _options;

    public MediaScanner(NamingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _videoExtensions = options.VideoFileExtensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _subtitles = options.SubtitleFileExtensions.Concat(_subtitleExtensions).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Scans a root.
    /// </summary>
    /// <param name="root">The root folder; it must exist.</param>
    /// <param name="maxFiles">The number of files after which the scan stops and reports <see cref="ScanResult.Truncated"/>.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The scan result.</returns>
    public ScanResult Scan(string root, int maxFiles, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("The root folder does not exist.");
        }

        var skipped = new List<ScanSkip>();
        var byFolder = new Dictionary<string, List<ScannedFile>>(StringComparer.Ordinal);
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        var count = 0;
        var truncated = false;

        while (pending.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folder, depth) = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions
                {
                    RecurseSubdirectories = false,
                    IgnoreInaccessible = false,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                    ReturnSpecialDirectories = false,
                }).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                skipped.Add(new ScanSkip(folder, ScanSkipReason.Inaccessible));
                continue;
            }

            var names = entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    skipped.Add(new ScanSkip(entry.FullName, ScanSkipReason.SymbolicLink));
                }
                else if (entry is DirectoryInfo directory)
                {
                    if (directory.Name.EndsWith(".trickplay", StringComparison.OrdinalIgnoreCase))
                    {
                        // Trickplay folders belong to one video but are directory trees; skipping avoids partial moves.
                        skipped.Add(new ScanSkip(directory.FullName, ScanSkipReason.TrickplayFolder));
                        continue;
                    }

                    VisitFolder(directory, depth, pending, skipped);
                }
                else if (entry is FileInfo file)
                {
                    if (IsIncomplete(file, names))
                    {
                        skipped.Add(new ScanSkip(file.FullName, ScanSkipReason.IncompleteDownload));
                        continue;
                    }

                    if (++count > maxFiles)
                    {
                        truncated = true;
                        break;
                    }

                    if (!byFolder.TryGetValue(folder, out var files))
                    {
                        byFolder[folder] = files = [];
                    }

                    files.Add(new ScannedFile(file.FullName, file.Length, file.LastWriteTimeUtc, KindOf(file.Extension)));
                }
            }
        }

        var videos = new List<ScannedVideo>();
        var orphans = new List<ScannedFile>();
        foreach (var files in byFolder.Values)
        {
            Group(files, videos, orphans, _options);
        }

        return new ScanResult
        {
            Root = root,
            Videos = videos.OrderBy(v => v.File.Path, StringComparer.Ordinal).ToList(),
            OrphanSidecars = orphans.OrderBy(o => o.Path, StringComparer.Ordinal).ToList(),
            Skipped = skipped,
            Truncated = truncated,
        };
    }

    private static void VisitFolder(DirectoryInfo directory, int depth, Stack<(string Path, int Depth)> pending, List<ScanSkip> skipped)
    {
        if (_ignoredFolders.Any(i => directory.Name.Equals(i, StringComparison.OrdinalIgnoreCase) || directory.Name.EndsWith(i, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        if (_incompleteFolderPrefixes.Any(p => directory.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            skipped.Add(new ScanSkip(directory.FullName, ScanSkipReason.IncompleteDownload));
        }
        else if (depth + 1 > MaxDepth)
        {
            skipped.Add(new ScanSkip(directory.FullName, ScanSkipReason.TooDeep));
        }
        else
        {
            pending.Push((directory.FullName, depth + 1));
        }
    }

    // A partial-download extension on the file itself, or a sibling marker such as "movie.mkv.part".
    private static bool IsIncomplete(FileInfo file, HashSet<string> siblings)
        => _incompleteExtensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)
           || _incompleteExtensions.Any(e => siblings.Contains(file.Name + e));

    private static void Group(List<ScannedFile> files, List<ScannedVideo> videos, List<ScannedFile> orphans, NamingOptions options)
    {
        var folderVideos = files.Where(f => f.Kind == MediaFileKind.Video).ToList();
        var stackParts = StackParts(folderVideos, options);
        var sidecars = new Dictionary<ScannedFile, List<ScannedFile>>();
        var ambiguous = new Dictionary<ScannedFile, List<ScannedFile>>();
        folderVideos.ForEach(v =>
        {
            sidecars[v] = [];
            ambiguous[v] = [];
        });

        foreach (var file in files.Where(f => f.Kind is not MediaFileKind.Video and not MediaFileKind.Other))
        {
            // The most specific video wins: "movie.2160p.en.srt" belongs to "movie.2160p", not to "movie".
            var owner = folderVideos.Where(v => StartsWithStem(file.Name, v.Stem)).MaxBy(v => v.Stem.Length);

            // Folder-level artwork (poster.jpg, fanart.jpg, folder.jpg, backdrop*.jpg) in a single-video folder
            // belongs to that video even though its name carries no stem.
            if (owner is null && file.Kind == MediaFileKind.Artwork && IsFolderLevelArtwork(file.Name) && folderVideos.Count == 1)
            {
                sidecars[folderVideos[0]].Add(file);
                continue;
            }

            if (owner is null)
            {
                // Chapter-like text files that match no video are ordinary files, not orphans.
                if (file.Kind != MediaFileKind.Chapter || file.Extension.Equals(".edl", StringComparison.OrdinalIgnoreCase))
                {
                    orphans.Add(file);
                }

                continue;
            }

            // "movie.srt" next to "movie.mkv" and "movie.2160p.mkv" could belong to either version.
            var isAmbiguous = folderVideos.Any(v => v != owner && StartsWithStem(v.Stem, owner.Stem));
            (isAmbiguous ? ambiguous : sidecars)[owner].Add(file);
        }

        videos.AddRange(folderVideos.Select(v => stackParts.TryGetValue(v.Path, out var stack)
            ? new ScannedVideo(v, sidecars[v], ambiguous[v]) { StackName = stack.Name, Part = stack.Part }
            : new ScannedVideo(v, sidecars[v], ambiguous[v])));
    }

    private static Dictionary<string, (string Name, int Part)> StackParts(List<ScannedFile> videos, NamingOptions options)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, (string Name, int Part)>(comparer);
        foreach (var stack in StackResolver.ResolveFiles(videos.Select(v => v.Path), options))
        {
            if (stack.Files.Count < 2)
            {
                continue;
            }

            for (var index = 0; index < stack.Files.Count; index++)
            {
                result[stack.Files[index]] = (stack.Name, index + 1);
            }
        }

        return result;
    }

    private static bool StartsWithStem(string name, string stem)
        => name.Length > stem.Length
           && name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
           && name[stem.Length] is '.' or '-';

    /// <summary>Jellyfin folder-artwork names that move with the folder's single video.</summary>
    private static bool IsFolderLevelArtwork(string name)
    {
        if (name.StartsWith("backdrop", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var stem = Path.GetFileNameWithoutExtension(name);
        return stem.Equals("poster", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("fanart", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("folder", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("banner", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("logo", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("clearart", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("clearlogo", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("landscape", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("thumb", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("disc", StringComparison.OrdinalIgnoreCase);
    }

    private MediaFileKind KindOf(string extension)
    {
        if (_videoExtensions.Contains(extension))
        {
            return MediaFileKind.Video;
        }

        if (_subtitles.Contains(extension))
        {
            return MediaFileKind.Subtitle;
        }

        if (extension.Equals(".nfo", StringComparison.OrdinalIgnoreCase))
        {
            return MediaFileKind.Nfo;
        }

        if (_artworkExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return MediaFileKind.Artwork;
        }

        return _chapterExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) ? MediaFileKind.Chapter : MediaFileKind.Other;
    }
}
