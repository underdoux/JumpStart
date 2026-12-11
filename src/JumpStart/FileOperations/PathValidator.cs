using System;
using System.IO;
using System.Linq;

namespace JumpStart.FileOperations;

/// <summary>
/// Read-only path confinement checks (FILE_OPERATION_SAFETY §4). Every source and destination must be inside its
/// root after canonicalization, and no existing folder on the way may be a link that leads out of the root.
/// </summary>
internal static class PathValidator
{
    /// <summary>Gets the comparison used for paths: case-insensitive on Windows, case-sensitive elsewhere.</summary>
    public static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Gets the comparer matching <see cref="Comparison"/>.</summary>
    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Returns the canonical form of an absolute path, without a trailing separator.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The canonical path, or null if the path is relative or malformed.</returns>
    public static string? Canonicalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || HasParentSegment(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks that a path lies strictly inside a root, also after resolving links in the existing part of the path.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="path">The path to check.</param>
    /// <returns>Null if the path is safe to use; otherwise the reason it is not.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "CheckInside is the path trust boundary: it canonicalizes the input, confines it below a configured root, and resolves any existing links before its filesystem probes.")]
    public static string? CheckInside(string root, string path)
    {
        var canonicalRoot = Canonicalize(root);
        var canonicalPath = Canonicalize(path);
        if (canonicalRoot is null || canonicalPath is null)
        {
            return "the path is not a valid absolute path";
        }

        if (string.Equals(canonicalRoot, canonicalPath, Comparison))
        {
            return "the root folder itself cannot be moved or replaced";
        }

        if (!IsBelow(canonicalRoot, canonicalPath))
        {
            return "the path is outside the configured root";
        }

        // The root may itself be a link (for example /media → /mnt/disk); what matters is that nothing below it escapes.
        var resolvedRoot = Resolve(canonicalRoot);
        var current = canonicalRoot;
        foreach (var part in Path.GetRelativePath(canonicalRoot, canonicalPath).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists)
            {
                break;
            }

            if (info.LinkTarget is not null)
            {
                var target = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
                if (target is null || !(IsBelow(resolvedRoot, target) || IsBelow(canonicalRoot, target)))
                {
                    return "a folder or file on the path is a link that leads outside the root";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns true if <paramref name="path"/> is strictly below <paramref name="root"/> (string comparison only).
    /// "/media/movies2" is not below "/media/movies".
    /// </summary>
    /// <param name="root">A canonical root.</param>
    /// <param name="path">A canonical path.</param>
    /// <returns>True if below.</returns>
    public static bool IsBelow(string root, string path)
    {
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, Comparison);
    }

    private static string Resolve(string path)
    {
        var info = new DirectoryInfo(path);
        return info.LinkTarget is null ? path : Path.TrimEndingDirectorySeparator(info.ResolveLinkTarget(true)?.FullName ?? path);
    }

    private static bool HasParentSegment(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(s => s == "..");
}
