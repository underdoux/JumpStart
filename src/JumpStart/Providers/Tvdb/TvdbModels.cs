#pragma warning disable CA1812 // Instantiated by System.Text.Json.
#pragma warning disable SA1402 // One file for all TheTVDB wire types.
#pragma warning disable SA1649
using System.Collections.Generic;

namespace JumpStart.Providers.Tvdb;

// Wire types for https://api4.thetvdb.com/v4/. Every answer wraps its payload in "data".
internal sealed class TvdbEnvelope<T>
    where T : class
{
    public string? Status { get; set; }

    public T? Data { get; set; }
}

internal sealed class TvdbLogin
{
    public string? Token { get; set; }
}

internal sealed class TvdbItem
{
    public long? Id { get; set; }

    public string? Name { get; set; }

    public string? Overview { get; set; }

    public string? OriginalLanguage { get; set; }

    // Series
    public string? FirstAired { get; set; }

    public string? LastAired { get; set; }

    public int? AverageRuntime { get; set; }

    public TvdbStatus? Status { get; set; }

    public List<TvdbNamed>? Genres { get; set; }

    // Episodes
    public string? Aired { get; set; }

    public int? Runtime { get; set; }

    public int? SeasonNumber { get; set; }

    public int? Number { get; set; }

    public List<TvdbRemoteId>? RemoteIds { get; set; }

    public TvdbTranslations? Translations { get; set; }
}

internal sealed class TvdbStatus
{
    public string? Name { get; set; }
}

internal sealed class TvdbNamed
{
    public string? Name { get; set; }
}

internal sealed class TvdbRemoteId
{
    public string? Id { get; set; }

    public string? SourceName { get; set; }
}

internal sealed class TvdbTranslations
{
    public List<TvdbTranslation>? NameTranslations { get; set; }

    public List<TvdbTranslation>? OverviewTranslations { get; set; }
}

internal sealed class TvdbTranslation
{
    public string? Language { get; set; }

    public string? Name { get; set; }

    public string? Overview { get; set; }
}
