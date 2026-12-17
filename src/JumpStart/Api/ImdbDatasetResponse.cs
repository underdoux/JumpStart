using System;
using JumpStart.Core.Enums;

namespace JumpStart.Api;

/// <summary>
/// The state of the IMDb ratings file, or the outcome of an import.
/// </summary>
public sealed class ImdbDatasetResponse
{
    /// <summary>Gets a value indicating whether the setting is on.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets a value indicating whether an import is running.</summary>
    public bool Running { get; init; }

    /// <summary>Gets when the stored file was imported; <c>null</c> if none is stored.</summary>
    public DateTimeOffset? ImportedAt { get; init; }

    /// <summary>Gets how many titles the stored file holds.</summary>
    public long TitleCount { get; init; }

    /// <summary>Gets the outcome of the import just requested; <see cref="ImdbImportStatus.None"/> for a status read.</summary>
    public ImdbImportStatus Status { get; init; }

    /// <summary>Gets a message that is safe to show, or <c>null</c>.</summary>
    public string? Message { get; init; }

    /// <summary>Gets the last failure message, or <c>null</c>.</summary>
    public string? LastError { get; init; }
}
