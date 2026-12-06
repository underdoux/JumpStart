using System;
using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// One person credited on a title.
/// </summary>
/// <param name="Name">Person name.</param>
/// <param name="Role">Credit role.</param>
public sealed record PersonCredit(string Name, PersonRole Role)
{
    /// <summary>Gets the character name (actors) or job (crew).</summary>
    public string? Character { get; init; }

    /// <summary>Gets the billing order.</summary>
    public int? Order { get; init; }

    /// <summary>Gets a profile picture URL.</summary>
    public Uri? ImageUrl { get; init; }

    /// <summary>Gets the person's TMDB ID.</summary>
    public string? TmdbId { get; init; }
}
