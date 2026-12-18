using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;

namespace JumpStart.Aggregation;

/// <summary>
/// Merges provider records field by field (docs/ARCHITECTURE.md §4, conflict resolution rules 2–5).
/// Rule 1 (locked fields win) is enforced by Jellyfin, which never overwrites a locked field with provider data.
/// </summary>
internal static class FieldMerger
{
    /// <summary>
    /// Merges records.
    /// </summary>
    /// <param name="identity">The identity provider's record; the reference for date validation.</param>
    /// <param name="records">All records, the identity record included.</param>
    /// <param name="policy">Field priorities.</param>
    /// <param name="language">Preferred language; text in it is preferred over higher-priority text in another language.</param>
    /// <returns>The merged metadata.</returns>
    public static MergedMetadata Merge(ProviderRecord identity, IReadOnlyList<ProviderRecord> records, FieldPriorityPolicy policy, string language)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(policy);

        var bySource = records.GroupBy(r => r.Source).ToDictionary(g => g.Key, g => g.First());
        var provenance = new List<FieldProvenance>();
        var kind = identity.Kind;
        var identityYear = identity.Year;

        T? Pick<T>(MetadataFieldKey field, Func<ProviderRecord, T?> select, Func<T, bool> isValid, Func<T, string> describe, bool languageSensitive = false)
            where T : class
        {
            var ordered = policy.For(field, kind).Where(bySource.ContainsKey).Select(s => bySource[s]).ToList();
            var passes = languageSensitive
                ? new[] { ordered.Where(r => LanguageMatches(r, language)), ordered }
                : new[] { ordered.AsEnumerable() };
            foreach (var pass in passes)
            {
                foreach (var record in pass)
                {
                    var value = select(record);
                    if (value is not null && isValid(value))
                    {
                        provenance.Add(new FieldProvenance(field, record.Source, Hash(describe(value))));
                        return value;
                    }
                }
            }

            return null;
        }

        TValue? PickValue<TValue>(MetadataFieldKey field, Func<ProviderRecord, TValue?> select, Func<TValue, bool> isValid)
            where TValue : struct
        {
            foreach (var record in policy.For(field, kind).Where(bySource.ContainsKey).Select(s => bySource[s]))
            {
                var value = select(record);
                if (value is TValue v && isValid(v))
                {
                    provenance.Add(new FieldProvenance(field, record.Source, Hash(Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty)));
                    return v;
                }
            }

            return null;
        }

        static bool HasText(string s) => !string.IsNullOrWhiteSpace(s);
        static string Text(string s) => s;
        static bool HasItems(IReadOnlyList<string> list) => list.Count > 0;
        static string Join(IReadOnlyList<string> list) => string.Join('\n', list);

        var merged = new ProviderRecord
        {
            Source = identity.Source,
            Kind = kind,
            Ids = records.Aggregate(identity.Ids, (ids, r) => ids.Merge(r.Ids)),
            Language = identity.Language,
            OriginalLanguage = identity.OriginalLanguage,
            IsAnimation = identity.IsAnimation,
            Title = Pick(MetadataFieldKey.Title, r => r.Title, HasText, Text, languageSensitive: true),
            OriginalTitle = Pick(MetadataFieldKey.OriginalTitle, r => r.OriginalTitle, HasText, Text),
            Overview = Pick(MetadataFieldKey.Overview, r => r.Overview, HasText, Text, languageSensitive: true),
            Tagline = Pick(MetadataFieldKey.Tagline, r => r.Tagline, HasText, Text, languageSensitive: true),
            PremiereDate = PickValue(MetadataFieldKey.PremiereDate, r => r.PremiereDate, d => identityYear is null || Math.Abs(d.Year - identityYear.Value) <= 1),
            EndDate = PickValue(MetadataFieldKey.EndDate, r => r.EndDate, _ => true),
            RuntimeMinutes = PickValue(MetadataFieldKey.Runtime, r => r.RuntimeMinutes, m => m > 0),
            Genres = Distinct(Pick(MetadataFieldKey.Genres, r => r.Genres, HasItems, Join)),
            Studios = Distinct(Pick(MetadataFieldKey.Studios, r => r.Studios, HasItems, Join)),
            ProductionLocations = Distinct(Pick(MetadataFieldKey.ProductionLocations, r => r.ProductionLocations, HasItems, Join)),
            Tags = Distinct(Pick(MetadataFieldKey.Tags, r => r.Tags, HasItems, Join)),
            OfficialRating = Pick(MetadataFieldKey.OfficialRating, r => r.OfficialRating, HasText, Text),
            HomePage = Pick(MetadataFieldKey.HomePage, r => r.HomePage, u => u.IsAbsoluteUri && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp), u => u.AbsoluteUri),
            SeriesStatus = PickValue<SeriesState>(MetadataFieldKey.SeriesStatus, r => r.SeriesStatus == SeriesState.Unknown ? null : r.SeriesStatus, _ => true) ?? SeriesState.Unknown,
            CollectionName = Pick(MetadataFieldKey.CollectionName, r => r.CollectionName, HasText, Text),
            CollectionId = identity.CollectionId,
            People = Pick(
                MetadataFieldKey.People,
                r => r.People,
                p => p.Count > 0,
                p => string.Join('\n', p.Select(x => x.Role + ":" + x.Name))) ?? [],
            Artwork = records.SelectMany(r => r.Artwork).ToList(),
            Ratings = records.SelectMany(r => r.Ratings).ToList(),
        };

        return new MergedMetadata(merged, provenance);
    }

    private static bool LanguageMatches(ProviderRecord record, string language)
        => record.Language is null || record.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase);

    private static List<string> Distinct(IReadOnlyList<string>? values)
        => values is null ? [] : values.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
