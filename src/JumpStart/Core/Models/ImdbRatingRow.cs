namespace JumpStart.Core.Models;

/// <summary>
/// One row of IMDb's official ratings file (<c>title.ratings.tsv.gz</c>).
/// </summary>
/// <param name="TitleId">The IMDb title ID (<c>tt</c> followed by digits).</param>
/// <param name="Rating">The weighted average rating, 1–10.</param>
/// <param name="Votes">The number of votes.</param>
public readonly record struct ImdbRatingRow(string TitleId, double Rating, long Votes);
