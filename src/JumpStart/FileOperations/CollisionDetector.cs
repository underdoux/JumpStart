using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.FileOperations;

/// <summary>
/// Read-only collision checks for a planned destination (FILE_OPERATION_SAFETY §5). Jump Start never overwrites;
/// this decides what the user is offered instead.
/// </summary>
internal static class CollisionDetector
{
    /// <summary>
    /// Checks whether a destination is taken.
    /// </summary>
    /// <param name="sourcePath">The file that would move.</param>
    /// <param name="destinationPath">Where it would go.</param>
    /// <param name="destinationIsSameMedia">True when the destination folder is known to hold the same title (matched by provider ID).</param>
    /// <param name="versionLabel">A label for a version suffix, such as "2160p"; null if none is known.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The collision, or null if the destination is free (or is the source itself).</returns>
    public static async Task<PlanCollision?> CheckAsync(
        string sourcePath,
        string destinationPath,
        bool destinationIsSameMedia,
        string? versionLabel,
        CancellationToken cancellationToken)
    {
        if (string.Equals(sourcePath, destinationPath, PathValidator.Comparison))
        {
            return null;
        }

        if (Directory.Exists(destinationPath))
        {
            return new PlanCollision(CollisionKind.DifferentMedia, destinationPath, "A folder with this name already exists at the destination.");
        }

        if (!File.Exists(destinationPath))
        {
            return null;
        }

        // On a case-insensitive volume "movie.mkv" and "Movie.mkv" are the same file: renaming only the case is not a collision.
        if (string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase) && IsSameFile(sourcePath, destinationPath))
        {
            return null;
        }

        if (await IsIdenticalAsync(sourcePath, destinationPath, cancellationToken).ConfigureAwait(false))
        {
            return new PlanCollision(CollisionKind.IdenticalFile, destinationPath, "An identical copy (same size and SHA-256) is already organized; nothing will be moved.");
        }

        if (destinationIsSameMedia)
        {
            return new PlanCollision(CollisionKind.SameMedia, destinationPath, "Another file of the same title is already there; it can be kept as a separate version.")
            {
                SuggestedPath = FreePath(destinationPath, " - " + (string.IsNullOrWhiteSpace(versionLabel) ? "version" : versionLabel)),
            };
        }

        return new PlanCollision(CollisionKind.DifferentMedia, destinationPath, "A file with this name already exists and its media identity could not be verified. Choose a new name, skip, or set the destination by hand.")
        {
            SuggestedPath = FreePath(destinationPath, " (2)"),
        };
    }

    /// <summary>
    /// Returns a path that does not exist yet by adding a suffix before the extension, then a counter if needed.
    /// </summary>
    /// <param name="path">The taken path.</param>
    /// <param name="suffix">The suffix, for example " - 2160p".</param>
    /// <returns>A free path.</returns>
    public static string FreePath(string path, string suffix)
    {
        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        var candidate = Path.Combine(folder, stem + suffix + extension);
        for (var n = 2; (File.Exists(candidate) || Directory.Exists(candidate)) && n < 100; n++)
        {
            candidate = Path.Combine(folder, FormattableString.Invariant($"{stem}{suffix} ({n}){extension}"));
        }

        return candidate;
    }

    private static bool IsSameFile(string first, string second)
    {
        // Same directory entry seen through different case: equal size and write time are the read-only evidence available.
        var a = new FileInfo(first);
        var b = new FileInfo(second);
        return a.Exists && b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc && a.CreationTimeUtc == b.CreationTimeUtc;
    }

    private static async Task<bool> IsIdenticalAsync(string first, string second, CancellationToken cancellationToken)
    {
        if (new FileInfo(first).Length != new FileInfo(second).Length)
        {
            return false;
        }

        var a = await HashAsync(first, cancellationToken).ConfigureAwait(false);
        var b = await HashAsync(second, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static async Task<byte[]> HashAsync(string path, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }
}
