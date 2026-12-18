using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Models;

namespace JumpStart.Core.Interfaces;

/// <summary>
/// Finds an episode by the day it first aired, for episodes named by date. Implemented by a metadata source
/// that lists the air date of each episode.
/// </summary>
public interface IEpisodeDateLookup
{
    /// <summary>
    /// Finds the one episode of a series that first aired on a day.
    /// </summary>
    /// <param name="seriesId">The series ID at this provider.</param>
    /// <param name="airDate">The day the episode first aired.</param>
    /// <param name="query">The lookup; its language and refresh setting are used.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The season and episode, or <c>null</c> when no episode aired that day or more than one did, because
    /// the date alone then does not say which file this is.
    /// </returns>
    Task<EpisodeAddress?> FindEpisodeByAirDateAsync(string seriesId, DateOnly airDate, MediaQuery query, CancellationToken cancellationToken);
}
