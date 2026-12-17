using System;

namespace JumpStart.Core.Models;

/// <summary>
/// The IMDb ratings file currently stored in the plugin database.
/// </summary>
/// <param name="ImportedAt">When the file was imported.</param>
/// <param name="TitleCount">How many titles it holds.</param>
public sealed record ImdbDatasetState(DateTimeOffset ImportedAt, long TitleCount);
