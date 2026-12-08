using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// Makes token values and rendered path components safe on Windows, Linux and macOS at the same time
/// (FILE_ORGANIZATION §3). The rules are the union of all platforms, so a library stays valid when it moves.
/// </summary>
internal static partial class FilenameSanitizer
{
    /// <summary>Largest path component, in UTF-8 bytes, accepted by common Linux and Windows filesystems.</summary>
    public const int MaxComponentBytes = 255;

    private static readonly string[] _reservedNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    ];

    /// <summary>
    /// Cleans a value before it is substituted into a template: path separators cannot create folders,
    /// characters invalid on any supported OS are removed, and invisible direction overrides cannot disguise a name.
    /// </summary>
    /// <param name="value">The raw value, for example a title from a provider.</param>
    /// <returns>The cleaned value; empty if nothing usable remains.</returns>
    public static string SanitizeValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var normalized = value.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            switch (c)
            {
                case '/' or '\\':
                    builder.Append(" - ");
                    break;
                case ':':
                    builder.Append(" -");
                    break;
                case '<' or '>' or '"' or '|' or '?' or '*':
                    break;
                case < ' ':
                    // Control characters (including NUL and line breaks) become spaces so words stay apart.
                    builder.Append(' ');
                    break;
                default:
                    if (!IsDirectionControl(c))
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return Whitespace().Replace(builder.ToString(), " ").Trim();
    }

    /// <summary>
    /// Finishes a rendered folder name or file stem: cleans it, collapses separators left by empty values,
    /// trims what Windows would strip, protects reserved device names and limits the length.
    /// </summary>
    /// <param name="component">The rendered text.</param>
    /// <param name="maxBytes">Maximum UTF-8 length.</param>
    /// <param name="isFileStem">True when an extension follows, so trailing dots are not at the end of the name.</param>
    /// <returns>The component, or null if nothing valid remains.</returns>
    public static string? SanitizeComponent(string? component, int maxBytes = MaxComponentBytes, bool isFileStem = false)
    {
        var text = SanitizeValue(component);
        text = EmptyBrackets().Replace(text, string.Empty);
        text = RepeatedDashes().Replace(text, " - ");
        text = Whitespace().Replace(text, " ");
        text = Trim(text, isFileStem);
        text = Trim(TruncateToBytes(text, maxBytes), isFileStem);

        if (text.Length == 0 || text is "." or "..")
        {
            return null;
        }

        text = ProtectReservedName(text);
        return Encoding.UTF8.GetByteCount(text) <= maxBytes ? text : Trim(TruncateToBytes(text, maxBytes), isFileStem);
    }

    /// <summary>
    /// Checks a finished path component against every rule, for template validation.
    /// </summary>
    /// <param name="component">The component.</param>
    /// <param name="isFileStem">True when an extension follows.</param>
    /// <returns>Null if valid; otherwise the broken rule.</returns>
    public static string? Validate(string? component, bool isFileStem = false)
    {
        if (string.IsNullOrEmpty(component) || component is "." or "..")
        {
            return "the name is empty";
        }

        if (Encoding.UTF8.GetByteCount(component) > MaxComponentBytes)
        {
            return "the name is longer than 255 bytes";
        }

        foreach (var c in component)
        {
            if (c < ' ' || c is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*' || IsDirectionControl(c))
            {
                return "the name contains a character that is not allowed";
            }
        }

        if (component != component.Trim() || (!isFileStem && component.EndsWith('.')))
        {
            return "the name starts or ends with a space or ends with a dot";
        }

        if (IsReserved(component))
        {
            return "the name is reserved on Windows";
        }

        return component.IsNormalized(NormalizationForm.FormC) ? null : "the name is not in Unicode NFC form";
    }

    /// <summary>
    /// Shortens text to at most <paramref name="maxBytes"/> UTF-8 bytes without splitting a character,
    /// a surrogate pair or a combining sequence.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="maxBytes">Maximum length in bytes.</param>
    /// <returns>The text, shortened if necessary.</returns>
    public static string TruncateToBytes(string text, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        var builder = new StringBuilder();
        var used = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            var size = Encoding.UTF8.GetByteCount(element);
            if (used + size > maxBytes)
            {
                break;
            }

            builder.Append(element);
            used += size;
        }

        return builder.ToString();
    }

    private static string Trim(string text, bool isFileStem)
    {
        // Separators left behind by an empty value ("Title -") and what Windows strips silently (trailing dots, spaces).
        var trimmed = text.Trim(' ', '-');
        return isFileStem ? trimmed : trimmed.TrimEnd('.', ' ');
    }

    private static string ProtectReservedName(string text)
    {
        if (!IsReserved(text))
        {
            return text;
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? text + "_" : string.Concat(text.AsSpan(0, dot), "_", text.AsSpan(dot));
    }

    private static bool IsReserved(string text)
    {
        // Windows reserves these names with any extension: "CON", "con.txt", "COM1.srt".
        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var baseName = (dot < 0 ? text : text[..dot]).TrimEnd(' ');
        return Array.Exists(_reservedNames, r => string.Equals(r, baseName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsDirectionControl(char c)
        => c is '؜' or '‎' or '‏' or (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩');

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\(\s*\)|\[\s*\]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EmptyBrackets();

    [GeneratedRegex(@"\s*-(?:\s*-)+\s*|\s+-\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RepeatedDashes();
}
