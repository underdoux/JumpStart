using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JumpStart.MediaOrganizer.NamingTemplates;

/// <summary>
/// A parsed naming template for one path component.
/// Syntax: <c>{Token}</c>, <c>{Token:00}</c> (zero padding) and <c>[ - {Token}]</c> (rendered only when every token inside has a value).
/// <c>{{</c>, <c>}}</c>, <c>[[</c> and <c>]]</c> are literal brackets.
/// </summary>
internal sealed partial class NamingTemplate
{
    public const int MaxLength = 500;

    private readonly IReadOnlyList<Segment> _segments;

    private NamingTemplate(string text, IReadOnlyList<Segment> segments)
    {
        Text = text;
        _segments = segments;
        Tokens = segments.SelectMany(s => s.Children ?? [s]).Where(s => s.Token is not null).Select(s => s.Token!).ToHashSet(StringComparer.Ordinal);
        RequiredTokens = segments.Where(s => s.Token is not null).Select(s => s.Token!).ToHashSet(StringComparer.Ordinal);
    }

    public string Text { get; }

    /// <summary>Gets every token the template uses.</summary>
    public IReadOnlySet<string> Tokens { get; }

    /// <summary>Gets the tokens outside optional sections (always rendered).</summary>
    public IReadOnlySet<string> RequiredTokens { get; }

    /// <summary>
    /// Parses a template.
    /// </summary>
    /// <param name="text">The template text.</param>
    /// <param name="template">The parsed template, when valid.</param>
    /// <param name="error">The first problem found, when invalid.</param>
    /// <returns>True if the template is valid.</returns>
    public static bool TryParse(string? text, out NamingTemplate? template, out string? error)
    {
        template = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The template is empty.";
            return false;
        }

        if (text.Length > MaxLength)
        {
            error = $"The template is longer than {MaxLength} characters.";
            return false;
        }

        var segments = new List<Segment>();
        List<Segment>? section = null;
        var literal = new StringBuilder();

        void FlushLiteral()
        {
            if (literal.Length > 0)
            {
                (section ?? segments).Add(Segment.Literal(literal.ToString()));
                literal.Clear();
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c is '{' or '}' or '[' or ']' && next == c)
            {
                literal.Append(c);
                i++;
                continue;
            }

            switch (c)
            {
                case '{':
                    var close = text.IndexOf('}', i + 1);
                    if (close < 0)
                    {
                        error = "A '{' has no matching '}'.";
                        return false;
                    }

                    if (!TryParseToken(text[(i + 1)..close], out var token, out error))
                    {
                        return false;
                    }

                    FlushLiteral();
                    (section ?? segments).Add(token!);
                    i = close;
                    break;
                case '}':
                    error = "A '}' has no matching '{'. Write '}}' for a literal brace.";
                    return false;
                case '[':
                    if (section is not null)
                    {
                        error = "Optional sections '[ … ]' cannot be nested.";
                        return false;
                    }

                    FlushLiteral();
                    section = [];
                    break;
                case ']':
                    if (section is null)
                    {
                        error = "A ']' has no matching '['. Write ']]' for a literal bracket.";
                        return false;
                    }

                    FlushLiteral();
                    if (!section.Any(s => s.Token is not null))
                    {
                        error = "An optional section '[ … ]' must contain a token.";
                        return false;
                    }

                    segments.Add(Segment.Section(section));
                    section = null;
                    break;
                default:
                    if (c < ' ' || c is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*')
                    {
                        error = $"The character '{(c < ' ' ? "control" : c.ToString())}' is not allowed in a template; each template produces one folder or file name.";
                        return false;
                    }

                    literal.Append(c);
                    break;
            }
        }

        if (section is not null)
        {
            error = "A '[' has no matching ']'.";
            return false;
        }

        FlushLiteral();
        template = new NamingTemplate(text, segments);
        error = null;
        return true;
    }

    /// <summary>
    /// Renders the template. Values are cleaned with <see cref="FilenameSanitizer.SanitizeValue"/>; the caller
    /// finishes the result with <see cref="FilenameSanitizer.SanitizeComponent"/>.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <returns>The rendered text.</returns>
    public string Render(TemplateValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var builder = new StringBuilder();
        foreach (var segment in _segments)
        {
            if (segment.Children is { } children)
            {
                var parts = children.Select(c => c.Token is null ? c.Text : Value(c, values)).ToList();
                if (children.Where(c => c.Token is not null).All(c => !string.IsNullOrEmpty(Value(c, values))))
                {
                    parts.ForEach(p => builder.Append(p));
                }
            }
            else
            {
                builder.Append(segment.Token is null ? segment.Text : Value(segment, values));
            }
        }

        return builder.ToString();
    }

    private static bool TryParseToken(string body, out Segment? token, out string? error)
    {
        token = null;
        var colon = body.IndexOf(':', StringComparison.Ordinal);
        var name = (colon < 0 ? body : body[..colon]).Trim();
        var format = colon < 0 ? null : body[(colon + 1)..].Trim();

        var canonical = TemplateTokens.Canonical(name);
        if (canonical is null)
        {
            error = $"Unknown token '{{{name}}}'.";
            return false;
        }

        if (format is not null)
        {
            if (!TemplateTokens.IsNumeric(canonical))
            {
                error = $"'{{{canonical}}}' is text and cannot have a number format.";
                return false;
            }

            if (!NumberFormat().IsMatch(format))
            {
                error = $"'{format}' is not a supported number format; use zero padding such as 00 or 000.";
                return false;
            }
        }

        token = Segment.ForToken(canonical, format);
        error = null;
        return true;
    }

    [GeneratedRegex(@"^(?:0{1,4}|D[1-4])$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumberFormat();

    private string Value(Segment token, TemplateValues values)
    {
        var text = values.Get(token.Token!, token.Format);

        // "S01E01" becomes "S01E01-E03" for a multi-episode file unless the template places EpisodeNumberEnd itself.
        if (token.Token == TemplateTokens.EpisodeNumber
            && !Tokens.Contains(TemplateTokens.EpisodeNumberEnd)
            && values.EpisodeNumberEnd is int end
            && values.EpisodeNumber is int start
            && end > start)
        {
            text += "-E" + values.Get(TemplateTokens.EpisodeNumberEnd, token.Format);
        }

        return FilenameSanitizer.SanitizeValue(text);
    }

    private sealed record Segment(string Text, string? Token, string? Format, IReadOnlyList<Segment>? Children)
    {
        public static Segment Literal(string text) => new(text, null, null, null);

        public static Segment ForToken(string token, string? format) => new(string.Empty, token, format, null);

        public static Segment Section(IReadOnlyList<Segment> children) => new(string.Empty, null, null, children);
    }
}
