using System.Collections.Generic;

namespace JumpStart.Core.Models;

/// <summary>
/// A search candidate with its confidence and the signals that produced it.
/// </summary>
/// <param name="Candidate">The candidate.</param>
/// <param name="Confidence">The confidence.</param>
/// <param name="Signals">Human-readable signal contributions, for example <c>year exact +25</c>.</param>
public sealed record ScoredCandidate(MatchCandidate Candidate, ConfidenceScore Confidence, IReadOnlyList<string> Signals);
