using JumpStart.Core.Enums;

namespace JumpStart.Ratings;

/// <summary>
/// One provider's contribution to a Unified Score.
/// </summary>
/// <param name="Source">Rating source.</param>
/// <param name="Raw">Raw score.</param>
/// <param name="MaxScore">Highest possible raw score.</param>
/// <param name="Normalized">Score on a 0–10 scale.</param>
/// <param name="Votes">Vote count, if reported.</param>
/// <param name="Adjusted">Score after the Bayesian adjustment.</param>
/// <param name="Weight">Configured weight.</param>
public sealed record UnifiedScoreInput(RatingSource Source, double Raw, double MaxScore, double Normalized, long? Votes, double Adjusted, double Weight);
