using System;
using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;

namespace JumpStart.Aggregation;

/// <summary>
/// The order in which providers are asked for each field (docs/PROVIDER_ANALYSIS.md §4).
/// Providers that are not enabled are simply skipped.
/// </summary>
public sealed class FieldPriorityPolicy
{
    private static readonly MetadataSource[] _textOrder = [MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb];

    private static readonly Dictionary<MetadataFieldKey, MetadataSource[]> _defaults = new()
    {
        [MetadataFieldKey.Title] = [MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb],
        [MetadataFieldKey.OriginalTitle] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.Overview] = _textOrder,
        [MetadataFieldKey.Tagline] = _textOrder,
        [MetadataFieldKey.PremiereDate] = _textOrder,
        [MetadataFieldKey.EndDate] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.Runtime] = _textOrder,
        [MetadataFieldKey.Genres] = [MetadataSource.Tmdb, MetadataSource.Tvdb, MetadataSource.Omdb],
        [MetadataFieldKey.Studios] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.ProductionLocations] = [MetadataSource.Tmdb, MetadataSource.Omdb],
        [MetadataFieldKey.OfficialRating] = [MetadataSource.Tmdb, MetadataSource.Omdb],
        [MetadataFieldKey.People] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.Tags] = [MetadataSource.Tmdb],
        [MetadataFieldKey.HomePage] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.SeriesStatus] = [MetadataSource.Tmdb, MetadataSource.Tvdb],
        [MetadataFieldKey.CollectionName] = [MetadataSource.Tmdb],
    };

    private static readonly Dictionary<MetadataFieldKey, MetadataSource[]> _episodeDefaults = new()
    {
        [MetadataFieldKey.Title] = [MetadataSource.Tvdb, MetadataSource.Tmdb, MetadataSource.Omdb],
        [MetadataFieldKey.PremiereDate] = [MetadataSource.Tvdb, MetadataSource.Tmdb, MetadataSource.Omdb],
    };

    private readonly Dictionary<MetadataFieldKey, MetadataSource[]> _overrides;

    private FieldPriorityPolicy(Dictionary<MetadataFieldKey, MetadataSource[]> overrides)
    {
        _overrides = overrides;
    }

    /// <summary>Gets the built-in policy.</summary>
    public static FieldPriorityPolicy Default { get; } = new([]);

    /// <summary>
    /// Creates a policy with user overrides. Unknown provider names and empty lists are ignored, so a bad entry
    /// falls back to the default instead of disabling the field.
    /// </summary>
    /// <param name="overrides">Field and comma-separated provider names, such as <c>Overview</c> → <c>Omdb, Tmdb</c>.</param>
    /// <returns>The policy.</returns>
    public static FieldPriorityPolicy Create(IEnumerable<KeyValuePair<MetadataFieldKey, string>> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);

        var parsed = new Dictionary<MetadataFieldKey, MetadataSource[]>();
        foreach (var (field, list) in overrides)
        {
            if (!Enum.IsDefined(field) || string.IsNullOrWhiteSpace(list))
            {
                continue;
            }

            var sources = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(name => Enum.TryParse<MetadataSource>(name, ignoreCase: true, out var source) && Enum.IsDefined(source) && !int.TryParse(name, out _) ? source : (MetadataSource?)null)
                .OfType<MetadataSource>()
                .Distinct()
                .ToArray();

            if (sources.Length > 0)
            {
                parsed[field] = sources;
            }
        }

        return new FieldPriorityPolicy(parsed);
    }

    /// <summary>
    /// Gets the provider order for a field.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <param name="kind">The kind of item; episodes prefer episode-numbering specialists for titles and dates.</param>
    /// <returns>Providers, most preferred first.</returns>
    public IReadOnlyList<MetadataSource> For(MetadataFieldKey field, MediaKind kind)
    {
        if (_overrides.TryGetValue(field, out var custom))
        {
            return custom;
        }

        if (kind == MediaKind.Episode && _episodeDefaults.TryGetValue(field, out var episode))
        {
            return episode;
        }

        return _defaults.TryGetValue(field, out var order) ? order : [MetadataSource.Tmdb];
    }
}
