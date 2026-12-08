namespace JumpStart.Core.Enums;

/// <summary>
/// How anime episodes are numbered in file names.
/// </summary>
public enum AnimeNumbering
{
    /// <summary>Season and episode numbers (<c>S01E01</c>), like other series.</summary>
    SeasonBased = 0,

    /// <summary>Absolute episode numbers (<c>Anime Name - 001</c>) in a single season folder.</summary>
    Absolute = 1,
}
