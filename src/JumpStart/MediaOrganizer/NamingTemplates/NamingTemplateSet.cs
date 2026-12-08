using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// The validated templates the planner uses. A template that fails validation is replaced by its default.
/// </summary>
internal sealed class NamingTemplateSet
{
    private readonly Dictionary<TemplateKind, NamingTemplate> _templates;

    private NamingTemplateSet(Dictionary<TemplateKind, NamingTemplate> templates)
    {
        _templates = templates;
    }

    public static NamingTemplateSet Default { get; } = Create(new Dictionary<TemplateKind, string?>());

    public NamingTemplate this[TemplateKind kind] => _templates[kind];

    public static string DefaultText(TemplateKind kind) => kind switch
    {
        TemplateKind.MovieFolder => NamingTemplateDefaults.MovieFolder,
        TemplateKind.MovieFile => NamingTemplateDefaults.MovieFile,
        TemplateKind.SeriesFolder => NamingTemplateDefaults.SeriesFolder,
        TemplateKind.SeasonFolder => NamingTemplateDefaults.SeasonFolder,
        TemplateKind.EpisodeFile => NamingTemplateDefaults.EpisodeFile,
        TemplateKind.AnimeAbsoluteEpisodeFile => NamingTemplateDefaults.AnimeAbsoluteEpisodeFile,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// Builds a set from configured texts; missing or invalid texts use the defaults.
    /// </summary>
    /// <param name="texts">Template text per kind.</param>
    /// <returns>The set.</returns>
    public static NamingTemplateSet Create(IReadOnlyDictionary<TemplateKind, string?> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var templates = new Dictionary<TemplateKind, NamingTemplate>();
        foreach (var kind in Enum.GetValues<TemplateKind>())
        {
            texts.TryGetValue(kind, out var text);
            if (TemplateValidator.Validate(kind, text, out var template).Count > 0)
            {
                TemplateValidator.Validate(kind, DefaultText(kind), out template);
            }

            templates[kind] = template!;
        }

        return new NamingTemplateSet(templates);
    }
}
