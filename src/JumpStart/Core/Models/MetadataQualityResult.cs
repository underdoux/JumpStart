using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// How complete an item's metadata is.
/// </summary>
/// <param name="Score">0–100: the share of the weighted checks the item passes.</param>
/// <param name="Missing">The checks it fails, the most important first.</param>
public sealed record MetadataQualityResult(int Score, IReadOnlyList<QualityCheck> Missing);
