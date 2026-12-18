#pragma warning disable CA1812 // Instantiated by System.Text.Json.
#pragma warning disable SA1402 // One file for all Trakt wire types.
#pragma warning disable SA1649
namespace JumpStart.Providers.Trakt;

// Wire types for https://api.trakt.tv/ (API version 2). Property names are snake_case on the wire.
internal sealed class TraktTitle
{
    public string? Title { get; set; }

    public double? Rating { get; set; }

    public long? Votes { get; set; }

    public TraktIds? Ids { get; set; }
}

internal sealed class TraktEpisode
{
    public int? Season { get; set; }

    public int? Number { get; set; }

    public double? Rating { get; set; }

    public long? Votes { get; set; }
}

internal sealed class TraktIds
{
    public string? Slug { get; set; }
}

internal sealed class TraktSearchResult
{
    public string? Type { get; set; }

    public TraktTitle? Movie { get; set; }

    public TraktEpisode? Episode { get; set; }

    public TraktTitle? Show { get; set; }
}
