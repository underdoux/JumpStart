using System;
using System.Collections.Generic;
using System.Linq;

namespace JumpStart.Matching;

/// <summary>
/// Title similarity on a 0–1 scale.
/// </summary>
internal static class TitleSimilarity
{
    /// <summary>
    /// Compares two titles. Equal normalized titles score 1. Otherwise the higher of word-set overlap
    /// (robust to word order and extra words) and character-bigram overlap (robust to typos), each a Dice coefficient.
    /// </summary>
    /// <param name="a">First title.</param>
    /// <param name="b">Second title.</param>
    /// <returns>Similarity from 0 (nothing shared) to 1 (equal).</returns>
    public static double Compare(string? a, string? b)
    {
        var left = TitleNormalizer.Normalize(a);
        var right = TitleNormalizer.Normalize(b);
        if (left.Length == 0 || right.Length == 0)
        {
            return 0;
        }

        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 1;
        }

        var words = Dice(TitleNormalizer.Tokens(left), TitleNormalizer.Tokens(right));
        var bigrams = Dice(Bigrams(left), Bigrams(right));

        // Never let a near-miss reach 1: only equal titles are a perfect match.
        return Math.Min(0.99, Math.Max(words, bigrams));
    }

    private static double Dice(HashSet<string> left, HashSet<string> right)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return 0;
        }

        var shared = left.Count(right.Contains);
        return 2.0 * shared / (left.Count + right.Count);
    }

    private static HashSet<string> Bigrams(string normalized)
    {
        var compact = normalized.Replace(" ", string.Empty, StringComparison.Ordinal);
        var result = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < compact.Length - 1; i++)
        {
            result.Add(compact.Substring(i, 2));
        }

        return result;
    }
}
