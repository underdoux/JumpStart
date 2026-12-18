using System;

namespace JumpStart.Api;

/// <summary>A TMDB match a person can choose for an item of an organization plan.</summary>
public sealed class MatchCandidateResponse
{
    /// <summary>Gets the TMDB ID: the movie's, or the series' for an episode.</summary>
    public required string TmdbId { get; init; }

    /// <summary>Gets the title.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the original title, if it differs.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>Gets the release or first-air year, if known.</summary>
    public int? Year { get; init; }

    /// <summary>Gets a short description, if known.</summary>
    public string? Overview { get; init; }

    /// <summary>Gets how well the match fits the search, from 0 to 100.</summary>
    public required int Confidence { get; init; }

    /// <summary>Gets the address of the match's TMDB page, so a person can check it.</summary>
    public required Uri TmdbUrl { get; init; }
}
