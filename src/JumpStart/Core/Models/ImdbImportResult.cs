using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// The outcome of an attempt to import IMDb's ratings file.
/// </summary>
/// <param name="Status">What happened.</param>
/// <param name="Message">A message that is safe to show to an administrator.</param>
/// <param name="State">The ratings stored after the attempt; <c>null</c> if none are stored.</param>
public sealed record ImdbImportResult(ImdbImportStatus Status, string Message, ImdbDatasetState? State);
