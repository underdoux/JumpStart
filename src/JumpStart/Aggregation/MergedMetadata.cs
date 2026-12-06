using System.Collections.Generic;
using JumpStart.Core.Models;

namespace JumpStart.Aggregation;

/// <summary>
/// The result of a field-level merge: the chosen values and where each came from.
/// </summary>
/// <param name="Values">Merged values. <see cref="ProviderRecord.Source"/> is the identity provider.</param>
/// <param name="Provenance">The provider of each field that has a value.</param>
public sealed record MergedMetadata(ProviderRecord Values, IReadOnlyList<FieldProvenance> Provenance);
