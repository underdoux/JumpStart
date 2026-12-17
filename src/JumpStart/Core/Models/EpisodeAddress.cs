namespace JumpStart.Core.Models;

/// <summary>
/// The season and episode number of an episode.
/// </summary>
/// <param name="SeasonNumber">The season number; 0 is specials.</param>
/// <param name="EpisodeNumber">The episode number within the season.</param>
public sealed record EpisodeAddress(int SeasonNumber, int EpisodeNumber);
