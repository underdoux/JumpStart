using System;
using System.Collections.Generic;

namespace JumpStart.Core.Models;

/// <summary>
/// Ratings and provenance stored for one subject.
/// </summary>
/// <param name="Ratings">Ratings.</param>
/// <param name="Provenance">Field provenance.</param>
/// <param name="UpdatedAt">When they were stored.</param>
public sealed record StoredEnrichment(IReadOnlyList<ProviderRating> Ratings, IReadOnlyList<FieldProvenance> Provenance, DateTimeOffset UpdatedAt);
