using System;
using System.Linq;
using System.Text;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// Renders a template into one safe path component, shortening free-text values first so that structural parts
/// such as <c>S01E02</c> and the year survive the length limit.
/// </summary>
internal static class ComponentRenderer
{
    /// <summary>
    /// Bytes kept free in a file name for the extension and sidecar suffixes such as ".en.forced.srt".
    /// </summary>
    public const int FileSuffixReserve = 40;

    private const int MaxShortenRounds = 8;

    /// <summary>
    /// Renders a folder name or file stem.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The values.</param>
    /// <param name="isFileStem">True for a file name without extension.</param>
    /// <returns>The component, or null if the template renders to nothing valid.</returns>
    public static string? Render(NamingTemplate template, TemplateValues values, bool isFileStem)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);

        var limit = isFileStem ? FilenameSanitizer.MaxComponentBytes - FileSuffixReserve : FilenameSanitizer.MaxComponentBytes;
        var current = values;
        for (var round = 0; round < MaxShortenRounds; round++)
        {
            var rendered = FilenameSanitizer.SanitizeComponent(template.Render(current), int.MaxValue, isFileStem);
            if (rendered is null)
            {
                return null;
            }

            var excess = Encoding.UTF8.GetByteCount(rendered) - limit;
            if (excess <= 0)
            {
                return rendered;
            }

            var shortened = ShortenLongestValue(template, current, excess);
            if (shortened is null)
            {
                break;
            }

            current = shortened;
        }

        return FilenameSanitizer.SanitizeComponent(template.Render(current), limit, isFileStem);
    }

    private static TemplateValues? ShortenLongestValue(NamingTemplate template, TemplateValues values, int excess)
    {
        var longest = TemplateTokens.Shortenable
            .Where(template.Tokens.Contains)
            .Select(token => (Token: token, Value: FilenameSanitizer.SanitizeValue(values.Get(token, null))))
            .Where(t => t.Value.Length > 0)
            .MaxBy(t => Encoding.UTF8.GetByteCount(t.Value));
        if (longest.Token is null)
        {
            return null;
        }

        var bytes = Encoding.UTF8.GetByteCount(longest.Value);
        var keep = Math.Max(1, bytes - excess - 1);
        var cut = FilenameSanitizer.TruncateToBytes(longest.Value, keep).TrimEnd() + "…";
        if (cut.Length >= longest.Value.Length)
        {
            return null;
        }

        return longest.Token switch
        {
            TemplateTokens.Title => values with { Title = cut },
            TemplateTokens.OriginalTitle => values with { OriginalTitle = cut },
            TemplateTokens.SeriesTitle => values with { SeriesTitle = cut },
            TemplateTokens.EpisodeTitle => values with { EpisodeTitle = cut },
            _ => values with { Edition = cut },
        };
    }
}
