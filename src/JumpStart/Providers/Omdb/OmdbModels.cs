#pragma warning disable CA1812 // Instantiated by System.Text.Json.
#pragma warning disable SA1402 // One file for all OMDb wire types.
#pragma warning disable SA1649
using System.Collections.Generic;

namespace JumpStart.Providers.Omdb;

// Wire types for https://www.omdbapi.com/. Property names are PascalCase on the wire, except the imdb* fields.
internal sealed class OmdbTitle
{
    public string? Response { get; set; }

    public string? Error { get; set; }

    public string? Title { get; set; }

    public string? Rated { get; set; }

    public string? Released { get; set; }

    public string? Runtime { get; set; }

    public string? Genre { get; set; }

    public string? Country { get; set; }

    public string? Plot { get; set; }

    public string? Metascore { get; set; }

    public string? ImdbRating { get; set; }

    public string? ImdbVotes { get; set; }

    public string? ImdbID { get; set; }

    public string? Type { get; set; }

    public List<OmdbRating> Ratings { get; set; } = [];
}

internal sealed class OmdbRating
{
    public string? Source { get; set; }

    public string? Value { get; set; }
}
