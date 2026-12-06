using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace JumpStart.Matching;

/// <summary>
/// Folds titles for comparison: case, diacritics, punctuation and "&amp;"/"and" differences are ignored.
/// </summary>
internal static class TitleNormalizer
{
    /// <summary>
    /// Returns the comparison form of a title, for example "Amélie: Le Fabuleux Destin!" → "AMELIE LE FABULEUX DESTIN".
    /// </summary>
    /// <param name="title">The title.</param>
    /// <returns>Upper-case words separated by single spaces.</returns>
    public static string Normalize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var decomposed = title.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToUpperInvariant(c));
            }
            else if (c == '&')
            {
                builder.Append(" AND ");
            }
            else if (c is '\'' or '’')
            {
                // "Don't" and "Dont" compare equal.
                continue;
            }
            else
            {
                builder.Append(' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Splits a normalized title into words.
    /// </summary>
    /// <param name="normalized">A value returned by <see cref="Normalize"/>.</param>
    /// <returns>The distinct words.</returns>
    public static HashSet<string> Tokens(string normalized)
        => normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
}
