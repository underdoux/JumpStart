using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// One piece of metadata the quality score looks for. Values are returned by name; never renumber.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every check is a real field; zero is deliberately invalid.")]
public enum QualityCheck
{
    /// <summary>A title.</summary>
    Title = 1,

    /// <summary>A plot summary.</summary>
    Overview = 2,

    /// <summary>A release or first-air date.</summary>
    PremiereDate = 3,

    /// <summary>At least one genre.</summary>
    Genres = 4,

    /// <summary>A primary image: a poster, or an episode's thumbnail.</summary>
    PrimaryImage = 5,

    /// <summary>A backdrop.</summary>
    Backdrop = 6,

    /// <summary>A logo.</summary>
    Logo = 7,

    /// <summary>A community rating.</summary>
    CommunityRating = 8,

    /// <summary>An official (parental) rating.</summary>
    OfficialRating = 9,

    /// <summary>A TMDB, IMDb or TVDB ID.</summary>
    ProviderId = 10,
}
