using System;

namespace JumpStart.Core.Models;

/// <summary>
/// The configured roots one file operation is confined to: every source path must lie inside
/// <see cref="Source"/> and every destination inside <see cref="Destination"/>. Both are the same root except when an
/// inbox item moves into a library root.
/// </summary>
/// <param name="Source">The root the files come from.</param>
/// <param name="Destination">The root the files go to.</param>
public readonly record struct OperationRoots(string Source, string Destination)
{
    /// <summary>Gets a value indicating whether the operation moves files from one root into another.</summary>
    public bool IsCrossRoot => !string.Equals(Source, Destination, StringComparison.Ordinal);

    /// <summary>Converts a single root into roots for an operation that stays inside it.</summary>
    /// <param name="root">The root.</param>
    public static implicit operator OperationRoots(string root) => FromString(root);

    /// <summary>Creates roots for an operation that stays inside one root.</summary>
    /// <param name="root">The root.</param>
    /// <returns>The roots.</returns>
    public static OperationRoots FromString(string root) => new(root, root);
}
