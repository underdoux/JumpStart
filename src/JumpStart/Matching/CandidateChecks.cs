using System;
using System.Collections.Generic;

namespace JumpStart.Matching;

/// <summary>
/// What was checked about one search candidate beyond its search result.
/// </summary>
internal sealed record CandidateChecks
{
    /// <summary>Gets whether the candidate series has the file's season and episode; <c>null</c> when not checked.</summary>
    public bool? EpisodeFound { get; init; }

    /// <summary>Gets the length of the file; <c>null</c> when it was not read.</summary>
    public TimeSpan? FileLength { get; init; }

    /// <summary>Gets the candidate's runtime in minutes from the provider; <c>null</c> when unknown.</summary>
    public int? RuntimeMinutes { get; init; }

    /// <summary>Gets the candidate's other titles from the provider; <c>null</c> when not checked.</summary>
    public IReadOnlyList<string>? AlternativeTitles { get; init; }
}
