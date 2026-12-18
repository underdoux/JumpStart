#pragma warning disable CA1812 // Instantiated by System.Text.Json.
#pragma warning disable SA1402 // One file for all AniList wire types.
#pragma warning disable SA1649
using System.Collections.Generic;

namespace JumpStart.Providers.AniList;

// Wire types for https://graphql.anilist.co/. Property names are camelCase on the wire.
internal sealed class AniListResponse
{
    public AniListData? Data { get; set; }

    public List<AniListError> Errors { get; set; } = [];
}

internal sealed class AniListData
{
    public AniListPage? Page { get; set; }

    public AniListMedia? Media { get; set; }
}

internal sealed class AniListPage
{
    public List<AniListMedia> Media { get; set; } = [];
}

internal sealed class AniListMedia
{
    public int Id { get; set; }

    public string? Format { get; set; }

    public int? AverageScore { get; set; }

    public AniListTitle? Title { get; set; }

    public List<string?> Synonyms { get; set; } = [];

    public AniListDate? StartDate { get; set; }

    public AniListStats? Stats { get; set; }
}

internal sealed class AniListTitle
{
    public string? Romaji { get; set; }

    public string? English { get; set; }

    public string? Native { get; set; }
}

internal sealed class AniListDate
{
    public int? Year { get; set; }
}

internal sealed class AniListStats
{
    public List<AniListScoreCount> ScoreDistribution { get; set; } = [];
}

internal sealed class AniListScoreCount
{
    public long Amount { get; set; }
}

internal sealed class AniListError
{
    public string? Message { get; set; }

    public int? Status { get; set; }
}
