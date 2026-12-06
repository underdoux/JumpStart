using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace JumpStart.Core.Models;

/// <summary>
/// Cross-provider identifiers of one title. Invalid values are dropped on construction, so a set value is always well-formed.
/// </summary>
public sealed partial record ExternalIds
{
    /// <summary>Gets an empty set.</summary>
    public static ExternalIds Empty { get; } = new();

    /// <summary>Gets the IMDb ID, such as <c>tt0133093</c>.</summary>
    public string? Imdb { get; init => field = NormalizeImdb(value); }

    /// <summary>Gets the TMDB ID.</summary>
    public string? Tmdb { get; init => field = NormalizeNumeric(value); }

    /// <summary>Gets the TheTVDB ID.</summary>
    public string? Tvdb { get; init => field = NormalizeNumeric(value); }

    /// <summary>Gets a value indicating whether no identifier is set.</summary>
    public bool IsEmpty => Imdb is null && Tmdb is null && Tvdb is null;

    /// <summary>
    /// Combines two sets; values already set in this instance win.
    /// </summary>
    /// <param name="other">Fallback identifiers.</param>
    /// <returns>The combined set.</returns>
    public ExternalIds Merge(ExternalIds? other)
        => other is null ? this : new ExternalIds { Imdb = Imdb ?? other.Imdb, Tmdb = Tmdb ?? other.Tmdb, Tvdb = Tvdb ?? other.Tvdb };

    /// <summary>Checks whether a value is a well-formed IMDb title ID.</summary>
    /// <param name="value">The value.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidImdb(string? value) => value is not null && ImdbPattern().IsMatch(value);

    private static string? NormalizeImdb(string? value)
    {
        var trimmed = value?.Trim();
        return IsValidImdb(trimmed) ? trimmed : null;
    }

    private static string? NormalizeNumeric(string? value)
    {
        var trimmed = value?.Trim();
        return long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    [GeneratedRegex(@"^tt[0-9]{7,10}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex ImdbPattern();
}
