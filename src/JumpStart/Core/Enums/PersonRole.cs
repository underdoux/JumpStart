using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// The role of a person in a credit.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Credits without a known role are dropped; zero is deliberately invalid.")]
public enum PersonRole
{
    /// <summary>Cast member.</summary>
    Actor = 1,

    /// <summary>Guest star of an episode.</summary>
    GuestStar = 2,

    /// <summary>Director.</summary>
    Director = 3,

    /// <summary>Writer (screenplay, story, novel).</summary>
    Writer = 4,

    /// <summary>Producer.</summary>
    Producer = 5,

    /// <summary>Composer.</summary>
    Composer = 6,

    /// <summary>Series creator.</summary>
    Creator = 7,
}
