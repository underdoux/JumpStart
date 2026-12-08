using System.Collections.Generic;
using System.Linq;
using JumpStart.Core.Enums;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// Accepts a template only if it parses, uses tokens allowed for its kind, contains the tokens that keep names
/// unique, and renders hostile sample values into valid names (FILE_ORGANIZATION §2, "Validation at save time").
/// </summary>
internal static class TemplateValidator
{
    private static readonly TemplateValues[] _hostileSamples =
    [
        Sample("The Matrix", "Breaking Bad", "Pilot"),
        Sample("../../etc/passwd", "..\\..\\Windows\\System32", "../.."),
        Sample("CON", "aux", "NUL.txt"),
        Sample(new string('Ж', 300), new string('a', 300), string.Concat(Enumerable.Repeat("😀", 100))),
        Sample("🎬 Film 👍🏽", "Série ✨", "第1話"),
        Sample("فيلم عربي", "סדרה בעברית", "פרק"),
        Sample("Movie‮gnp.exe", "Show‏", "⁦Ep⁩"),
        Sample("A\0B\nC\tD", "Line\r\nBreak", "\u0001"),
        Sample(".", "..", " . "),
        Sample("Title...", "Show. ", "End."),
        Sample(":*?<>|\"", "Who? What: Why*", "<Episode>"),
        Sample("Amélie", "Pokémon", "Ä̈"),
        Sample(string.Empty, string.Empty, string.Empty),
    ];

    /// <summary>
    /// Validates a template for a kind.
    /// </summary>
    /// <param name="kind">The template kind.</param>
    /// <param name="text">The template text.</param>
    /// <param name="template">The parsed template, when valid.</param>
    /// <returns>The problems found; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(TemplateKind kind, string? text, out NamingTemplate? template)
    {
        if (!NamingTemplate.TryParse(text, out var parsed, out var error))
        {
            template = null;
            return [error!];
        }

        var errors = new List<string>();
        var allowed = TemplateTokens.Allowed(kind);
        errors.AddRange(parsed!.Tokens.Where(t => !allowed.Contains(t)).Select(t => $"'{{{t}}}' cannot be used in this template."));
        errors.AddRange(TemplateTokens.Required(kind)
            .Where(t => !parsed.RequiredTokens.Contains(t))
            .Select(t => $"The template must contain '{{{t}}}' outside an optional section, so different items cannot get the same name."));

        if (errors.Count == 0)
        {
            var isFileStem = kind is TemplateKind.MovieFile or TemplateKind.EpisodeFile or TemplateKind.AnimeAbsoluteEpisodeFile;
            foreach (var sample in _hostileSamples)
            {
                // Rendering nothing (a title of only dots, say) is caught per item by the planner; what renders must be valid.
                var rendered = ComponentRenderer.Render(parsed, sample, isFileStem);
                if (rendered is not null && FilenameSanitizer.Validate(rendered, isFileStem) is string problem)
                {
                    errors.Add($"The template can produce an invalid name: {problem}.");
                    break;
                }
            }
        }

        template = errors.Count == 0 ? parsed : null;
        return errors;
    }

    private static TemplateValues Sample(string title, string seriesTitle, string episodeTitle) => new()
    {
        Title = title,
        OriginalTitle = title,
        Year = 1999,
        SeriesTitle = seriesTitle,
        SeasonNumber = 1,
        EpisodeNumber = 2,
        EpisodeNumberEnd = 3,
        AbsoluteNumber = 153,
        EpisodeTitle = episodeTitle,
        Edition = "Director's Cut",
        Resolution = "2160p",
        Source = "WEB-DL",
        Codec = "x265",
        AudioCodec = "EAC3",
        Part = 1,
        TmdbId = "603",
    };
}
