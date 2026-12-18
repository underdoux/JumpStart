using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.MediaOrganizer.NamingTemplates;
using MediaBrowser.Model.Plugins;

namespace JumpStart.Configuration;

/// <summary>
/// Jump Start settings, stored by Jellyfin as XML and returned to the dashboard as JSON.
/// Never add credentials here: Jellyfin sends this whole object to the browser.
/// Credentials belong in <see cref="Core.Interfaces.ISecretStore"/>.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Lowest value accepted for <see cref="MinimumConfidence"/> (the bottom of the Medium band).</summary>
    public const int MinimumConfidenceFloor = ConfidenceScore.MediumThreshold;

    private static readonly RatingChoice[] _communityChoices = [RatingChoice.None, RatingChoice.Imdb, RatingChoice.Tmdb, RatingChoice.Trakt, RatingChoice.Unified];
    private static readonly RatingChoice[] _criticChoices = [RatingChoice.None, RatingChoice.RottenTomatoes, RatingChoice.Metacritic];

    /// <summary>Gets or sets a value indicating whether organization can be run from the dashboard.</summary>
    public bool EnableManualOrganization { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new media is detected and planned automatically.</summary>
    public bool EnableAutomaticOrganization { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether films and episodes that Jellyfin adds to the Movies, TV or Anime root are
    /// planned for approval. Off by default. Like the inbox, this only prepares a plan; nothing moves without approval.
    /// </summary>
    public bool EnableLibraryItemPlanning { get; set; }

    /// <summary>Gets or sets a value indicating whether approved automatic plans may rename and move files without a person.</summary>
    public bool EnableAutomaticRenameMove { get; set; }

    /// <summary>Gets or sets a value indicating whether operations are only planned, never executed.</summary>
    public bool DryRun { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether every plan item needs explicit approval.</summary>
    public bool RequireApproval { get; set; } = true;

    /// <summary>Gets or sets the minimum identification confidence (60–100) for automatic execution.</summary>
    public int MinimumConfidence { get; set; } = ConfidenceScore.ExactThreshold;

    /// <summary>Gets or sets the maximum number of files inspected in one planning scan (1–100,000).</summary>
    public int MaxScanFiles { get; set; } = 10_000;

    /// <summary>Gets or sets the optional absolute movie library root. Empty means not configured.</summary>
    public string MoviesRootPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional absolute TV library root. Empty means not configured.</summary>
    public string TvRootPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional absolute anime library root. Empty means not configured.</summary>
    public string AnimeRootPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional absolute inbox root. Empty means not configured.</summary>
    public string InboxRootPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the movie folder naming template.</summary>
    public string MovieFolderTemplate { get; set; } = NamingTemplateDefaults.MovieFolder;

    /// <summary>Gets or sets the movie filename template.</summary>
    public string MovieFileTemplate { get; set; } = NamingTemplateDefaults.MovieFile;

    /// <summary>Gets or sets the series folder naming template.</summary>
    public string SeriesFolderTemplate { get; set; } = NamingTemplateDefaults.SeriesFolder;

    /// <summary>Gets or sets the season folder naming template.</summary>
    public string SeasonFolderTemplate { get; set; } = NamingTemplateDefaults.SeasonFolder;

    /// <summary>Gets or sets the episode filename template.</summary>
    public string EpisodeFileTemplate { get; set; } = NamingTemplateDefaults.EpisodeFile;

    /// <summary>Gets or sets the anime absolute-number filename template.</summary>
    public string AnimeAbsoluteEpisodeFileTemplate { get; set; } = NamingTemplateDefaults.AnimeAbsoluteEpisodeFile;

    /// <summary>Gets or sets a value indicating whether existing non-empty metadata is kept unless the user approves a change.</summary>
    public bool PreserveExistingMetadata { get; set; } = true;

    /// <summary>Gets or sets what happens to the source after a verified cross-volume copy.</summary>
    public CrossVolumeSourcePolicy CrossVolumeSourcePolicy { get; set; } = CrossVolumeSourcePolicy.KeepSource;

    /// <summary>Gets or sets how many consecutive unchanged checks a new file needs before it counts as complete (1–20).</summary>
    public int FileStabilityChecks { get; set; } = 3;

    /// <summary>Gets or sets the seconds between stability checks (5–600).</summary>
    public int FileStabilityIntervalSeconds { get; set; } = 20;

    /// <summary>Gets or sets the seconds a file must be unchanged before processing (0–3600).</summary>
    public int FileSettleDelaySeconds { get; set; } = 60;

    /// <summary>Gets or sets the minimum video size in megabytes for automatic processing (0–102400).</summary>
    public int MinimumVideoSizeMegabytes { get; set; } = 50;

    /// <summary>Gets or sets the maximum concurrent provider requests (1–16).</summary>
    public int MaxConcurrentProviderRequests { get; set; } = 4;

    /// <summary>Gets or sets a value indicating whether TMDB is used (it also needs a key).</summary>
    public bool EnableTmdb { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether OMDb is used (it also needs a key).</summary>
    public bool EnableOmdb { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Trakt ratings are used (they also need a Trakt client ID).</summary>
    public bool EnableTrakt { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether TheTVDB is used for series and episodes (it also needs the user's
    /// TheTVDB API key, and for most keys a subscriber PIN).
    /// </summary>
    public bool EnableTvdb { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Fanart.tv images are offered (they also need a Fanart.tv API key).</summary>
    public bool EnableFanartTv { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether AniList scores are looked up for anime movies and series. Off by default:
    /// AniList needs no key, so turning it on is the only consent to sending anime titles to AniList.
    /// </summary>
    public bool EnableAniList { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether IMDb's official ratings file is downloaded once a day and used for
    /// IMDb ratings. Off by default: the file is about 8 MB, and IMDb allows it for personal, non-commercial use only.
    /// </summary>
    public bool EnableImdbDataset { get; set; }

    /// <summary>Gets or sets the minimum confidence (60–100) for a title search to count as identified; lower results are recorded for review.</summary>
    public int MetadataMinimumConfidence { get; set; } = ConfidenceScore.HighThreshold;

    /// <summary>Gets or sets the preferred source of Jellyfin's community rating.</summary>
    public RatingChoice CommunityRatingSource { get; set; } = RatingChoice.Imdb;

    /// <summary>Gets or sets the community rating source used when the preferred one has no rating.</summary>
    public RatingChoice CommunityRatingFallback { get; set; } = RatingChoice.Tmdb;

    /// <summary>Gets or sets the preferred source of Jellyfin's critic rating.</summary>
    public RatingChoice CriticRatingSource { get; set; } = RatingChoice.RottenTomatoes;

    /// <summary>Gets or sets the critic rating source used when the preferred one has no rating.</summary>
    public RatingChoice CriticRatingFallback { get; set; } = RatingChoice.Metacritic;

    /// <summary>Gets or sets the IMDb weight in the Unified Score (0–1).</summary>
    public double UnifiedScoreImdbWeight { get; set; } = 0.40;

    /// <summary>Gets or sets the TMDB weight in the Unified Score (0–1).</summary>
    public double UnifiedScoreTmdbWeight { get; set; } = 0.35;

    /// <summary>Gets or sets the Trakt weight in the Unified Score (0–1).</summary>
    public double UnifiedScoreTraktWeight { get; set; } = 0.25;

    /// <summary>Gets or sets the IMDb vote count at which its score and the prior weigh equally (0–1,000,000).</summary>
    public int UnifiedScoreImdbMinimumVotes { get; set; } = 1000;

    /// <summary>Gets or sets the TMDB vote count at which its score and the prior weigh equally (0–1,000,000).</summary>
    public int UnifiedScoreTmdbMinimumVotes { get; set; } = 100;

    /// <summary>Gets or sets the Trakt vote count at which its score and the prior weigh equally (0–1,000,000).</summary>
    public int UnifiedScoreTraktMinimumVotes { get; set; } = 100;

    /// <summary>Gets or sets the prior mean (0–10) that low-vote ratings are pulled toward.</summary>
    public double UnifiedScorePriorMean { get; set; } = 6.5;

    /// <summary>Gets or sets the maximum number of actors per title (0–200).</summary>
    public int MaxCastMembers { get; set; } = 25;

    /// <summary>Gets or sets the provider cache size cap in megabytes (10–5000).</summary>
    public int CacheSizeLimitMegabytes { get; set; } = 200;

    /// <summary>Gets or sets per-field provider order overrides; fields not listed use the built-in order.</summary>
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Jellyfin serializes plugin configuration with XmlSerializer, which needs a settable array.")]
    public FieldPriorityEntry[] FieldPriorities { get; set; } = [];

    /// <summary>
    /// Clamps every numeric setting into its allowed range and resets unknown enum values.
    /// </summary>
    /// <returns>A description of each value that was changed; empty if all values were valid.</returns>
    public IReadOnlyList<string> Normalize()
    {
        var changes = new List<string>();

        MinimumConfidence = Clamp(nameof(MinimumConfidence), MinimumConfidence, MinimumConfidenceFloor, 100, changes);
        MaxScanFiles = Clamp(nameof(MaxScanFiles), MaxScanFiles, 1, 100_000, changes);
        MoviesRootPath = NormalizeRoot(nameof(MoviesRootPath), MoviesRootPath, changes);
        TvRootPath = NormalizeRoot(nameof(TvRootPath), TvRootPath, changes);
        AnimeRootPath = NormalizeRoot(nameof(AnimeRootPath), AnimeRootPath, changes);
        InboxRootPath = NormalizeRoot(nameof(InboxRootPath), InboxRootPath, changes);
        MovieFolderTemplate = NormalizeTemplate(nameof(MovieFolderTemplate), MovieFolderTemplate, TemplateKind.MovieFolder, changes);
        MovieFileTemplate = NormalizeTemplate(nameof(MovieFileTemplate), MovieFileTemplate, TemplateKind.MovieFile, changes);
        SeriesFolderTemplate = NormalizeTemplate(nameof(SeriesFolderTemplate), SeriesFolderTemplate, TemplateKind.SeriesFolder, changes);
        SeasonFolderTemplate = NormalizeTemplate(nameof(SeasonFolderTemplate), SeasonFolderTemplate, TemplateKind.SeasonFolder, changes);
        EpisodeFileTemplate = NormalizeTemplate(nameof(EpisodeFileTemplate), EpisodeFileTemplate, TemplateKind.EpisodeFile, changes);
        AnimeAbsoluteEpisodeFileTemplate = NormalizeTemplate(nameof(AnimeAbsoluteEpisodeFileTemplate), AnimeAbsoluteEpisodeFileTemplate, TemplateKind.AnimeAbsoluteEpisodeFile, changes);
        FileStabilityChecks = Clamp(nameof(FileStabilityChecks), FileStabilityChecks, 1, 20, changes);
        FileStabilityIntervalSeconds = Clamp(nameof(FileStabilityIntervalSeconds), FileStabilityIntervalSeconds, 5, 600, changes);
        FileSettleDelaySeconds = Clamp(nameof(FileSettleDelaySeconds), FileSettleDelaySeconds, 0, 3600, changes);
        MinimumVideoSizeMegabytes = Clamp(nameof(MinimumVideoSizeMegabytes), MinimumVideoSizeMegabytes, 0, 102_400, changes);
        MaxConcurrentProviderRequests = Clamp(nameof(MaxConcurrentProviderRequests), MaxConcurrentProviderRequests, 1, 16, changes);
        MetadataMinimumConfidence = Clamp(nameof(MetadataMinimumConfidence), MetadataMinimumConfidence, MinimumConfidenceFloor, 100, changes);
        UnifiedScoreImdbWeight = Clamp(nameof(UnifiedScoreImdbWeight), UnifiedScoreImdbWeight, 0, 1, changes);
        UnifiedScoreTmdbWeight = Clamp(nameof(UnifiedScoreTmdbWeight), UnifiedScoreTmdbWeight, 0, 1, changes);
        UnifiedScoreTraktWeight = Clamp(nameof(UnifiedScoreTraktWeight), UnifiedScoreTraktWeight, 0, 1, changes);
        UnifiedScoreImdbMinimumVotes = Clamp(nameof(UnifiedScoreImdbMinimumVotes), UnifiedScoreImdbMinimumVotes, 0, 1_000_000, changes);
        UnifiedScoreTmdbMinimumVotes = Clamp(nameof(UnifiedScoreTmdbMinimumVotes), UnifiedScoreTmdbMinimumVotes, 0, 1_000_000, changes);
        UnifiedScoreTraktMinimumVotes = Clamp(nameof(UnifiedScoreTraktMinimumVotes), UnifiedScoreTraktMinimumVotes, 0, 1_000_000, changes);
        UnifiedScorePriorMean = Clamp(nameof(UnifiedScorePriorMean), UnifiedScorePriorMean, 0, 10, changes);
        MaxCastMembers = Clamp(nameof(MaxCastMembers), MaxCastMembers, 0, 200, changes);
        CacheSizeLimitMegabytes = Clamp(nameof(CacheSizeLimitMegabytes), CacheSizeLimitMegabytes, 10, 5000, changes);

        CommunityRatingSource = CheckChoice(nameof(CommunityRatingSource), CommunityRatingSource, RatingChoice.Imdb, _communityChoices, changes);
        CommunityRatingFallback = CheckChoice(nameof(CommunityRatingFallback), CommunityRatingFallback, RatingChoice.Tmdb, _communityChoices, changes);
        CriticRatingSource = CheckChoice(nameof(CriticRatingSource), CriticRatingSource, RatingChoice.RottenTomatoes, _criticChoices, changes);
        CriticRatingFallback = CheckChoice(nameof(CriticRatingFallback), CriticRatingFallback, RatingChoice.Metacritic, _criticChoices, changes);

        var priorities = (FieldPriorities ?? []).Where(e => e is not null && Enum.IsDefined(e.Field) && !string.IsNullOrWhiteSpace(e.Sources)).ToArray();
        if (priorities.Length != (FieldPriorities?.Length ?? 0))
        {
            changes.Add($"{nameof(FieldPriorities)}: removed entries with an unknown field or no providers");
        }

        FieldPriorities = priorities;

        if (!Enum.IsDefined(CrossVolumeSourcePolicy))
        {
            changes.Add($"{nameof(CrossVolumeSourcePolicy)}: unknown value reset to {CrossVolumeSourcePolicy.KeepSource}");
            CrossVolumeSourcePolicy = CrossVolumeSourcePolicy.KeepSource;
        }

        return changes;
    }

    internal NamingTemplateSet GetNamingTemplateSet()
        => NamingTemplateSet.Create(new Dictionary<TemplateKind, string?>
        {
            [TemplateKind.MovieFolder] = MovieFolderTemplate,
            [TemplateKind.MovieFile] = MovieFileTemplate,
            [TemplateKind.SeriesFolder] = SeriesFolderTemplate,
            [TemplateKind.SeasonFolder] = SeasonFolderTemplate,
            [TemplateKind.EpisodeFile] = EpisodeFileTemplate,
            [TemplateKind.AnimeAbsoluteEpisodeFile] = AnimeAbsoluteEpisodeFileTemplate,
        });

    private static string NormalizeRoot(string name, string? value, List<string> changes)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        if (!string.Equals(trimmed, value, StringComparison.Ordinal))
        {
            changes.Add($"{name}: trimmed surrounding whitespace");
        }

        var hasParentSegment = trimmed.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part == "..");
        if (!Path.IsPathFullyQualified(trimmed) || hasParentSegment)
        {
            changes.Add($"{name}: path must be absolute and cannot contain '..'; cleared");
            return string.Empty;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            changes.Add($"{name}: invalid path; cleared");
            return string.Empty;
        }
    }

    private static string NormalizeTemplate(string name, string? value, TemplateKind kind, List<string> changes)
    {
        if (TemplateValidator.Validate(kind, value, out _) is { Count: 0 })
        {
            return value!;
        }

        changes.Add($"{name}: invalid template; reset to the safe default");
        return NamingTemplateSet.DefaultText(kind);
    }

    private static RatingChoice CheckChoice(string name, RatingChoice value, RatingChoice fallback, RatingChoice[] allowed, List<string> changes)
    {
        if (allowed.Contains(value))
        {
            return value;
        }

        changes.Add($"{name}: {value} is not allowed here; set to {fallback}");
        return fallback;
    }

    private static double Clamp(string name, double value, double min, double max, List<string> changes)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
        if (!clamped.Equals(value))
        {
            changes.Add(FormattableString.Invariant($"{name}: {value} is outside {min}–{max}; set to {clamped}"));
        }

        return clamped;
    }

    private static int Clamp(string name, int value, int min, int max, List<string> changes)
    {
        var clamped = Math.Clamp(value, min, max);
        if (clamped != value)
        {
            changes.Add($"{name}: {value} is outside {min}–{max}; set to {clamped}");
        }

        return clamped;
    }
}
