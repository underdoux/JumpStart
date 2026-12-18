using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.Naming.Common;
using JumpStart.Aggregation;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Classification;
using JumpStart.MediaOrganizer.NamingTemplates;
using JumpStart.MediaOrganizer.Parsing;
using JumpStart.MediaOrganizer.Scanner;

namespace JumpStart.MediaOrganizer.Planning;

/// <summary>Builds a read-only organization plan from scanned files and verified metadata.</summary>
public class OrganizationPlanner
{
    private readonly IMetadataEnricher _enricher;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly MediaScanner _scanner;
    private readonly MediaNameParser _parser = new();
    private readonly HashSet<string> _videoExtensions;

    /// <summary>Initializes a new instance of the <see cref="OrganizationPlanner"/> class.</summary>
    /// <param name="enricher">The metadata enrichment engine.</param>
    /// <param name="configuration">The current plugin settings.</param>
    public OrganizationPlanner(IMetadataEnricher enricher, IPluginConfigurationAccessor configuration)
    {
        _enricher = enricher ?? throw new ArgumentNullException(nameof(enricher));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _scanner = new MediaScanner(_parser.Options);
        _videoExtensions = _parser.Options.VideoFileExtensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Plans a configured root using the saved naming templates and confidence threshold. Never touches files.</summary>
    /// <param name="rootKind">The configured root to scan.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The read-only plan.</returns>
    public virtual Task<OrganizationPlan> PlanConfiguredRootAsync(OrganizerRootKind rootKind, CancellationToken cancellationToken)
        => PlanConfiguredAsync(rootKind, null, cancellationToken);

    /// <summary>
    /// Plans only the given videos of a configured root, for example items Jellyfin has just added. The root is
    /// scanned as usual so sidecars and collisions are found, but other videos are left out and not identified.
    /// Never touches files.
    /// </summary>
    /// <param name="rootKind">The configured root to scan.</param>
    /// <param name="videoPaths">The videos to plan; paths outside the root are ignored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The read-only plan.</returns>
    public virtual Task<OrganizationPlan> PlanConfiguredRootItemsAsync(OrganizerRootKind rootKind, IReadOnlyCollection<string> videoPaths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(videoPaths);
        var only = new HashSet<string>(videoPaths.Select(PathValidator.Canonicalize).OfType<string>(), PathValidator.Comparer);
        return PlanConfiguredAsync(rootKind, only, cancellationToken);
    }

    /// <summary>
    /// Lists TMDB matches a person can choose for one item of a plan: movies for a movie, series for an episode.
    /// Reads only; never touches files.
    /// </summary>
    /// <param name="plan">The plan the item belongs to.</param>
    /// <param name="sourcePath">The item's source path, exactly as in the plan.</param>
    /// <param name="title">The title to search for; empty uses the title read from the file name.</param>
    /// <param name="year">The year to search for; empty uses the year from the file name when no title is given.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Scored candidates, best first.</returns>
    /// <exception cref="KeyNotFoundException">The plan has no item with that path.</exception>
    /// <exception cref="InvalidOperationException">The item is not a movie or an episode.</exception>
    public virtual async Task<IReadOnlyList<ScoredCandidate>> SearchMatchesAsync(OrganizationPlan plan, string sourcePath, string? title, int? year, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var item = FindItem(plan, sourcePath);
        var kind = MatchKind(item);
        var typed = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        var parsed = typed is null ? _parser.Parse(item.SourcePath, plan.RootPath, plan.RootKind) : null;
        var query = new MediaQuery
        {
            Kind = kind,
            Title = typed ?? parsed?.Title,
            Year = year ?? parsed?.Year,
            Language = "en",
        };
        if (string.IsNullOrWhiteSpace(query.Title))
        {
            return [];
        }

        return await _enricher.SearchAsync(query, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Plans one item again with the TMDB match a person chose, and returns the plan with that item replaced. The plan
    /// keeps its ID, so the item can then be approved as usual. Never touches files.
    /// </summary>
    /// <param name="plan">The plan the item belongs to.</param>
    /// <param name="sourcePath">The item's source path, exactly as in the plan.</param>
    /// <param name="tmdbId">The chosen TMDB ID: the movie's, or the series' for an episode.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated plan.</returns>
    /// <exception cref="KeyNotFoundException">The plan has no item with that path.</exception>
    /// <exception cref="ArgumentException">The TMDB ID is not a positive number.</exception>
    /// <exception cref="InvalidOperationException">The item cannot be matched, TMDB does not know the ID, or the settings changed.</exception>
    public virtual async Task<OrganizationPlan> PlanWithChosenMatchAsync(OrganizationPlan plan, string sourcePath, string tmdbId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var item = FindItem(plan, sourcePath);
        var kind = MatchKind(item);
        var id = new ExternalIds { Tmdb = tmdbId }.Tmdb ?? throw new ArgumentException("A TMDB ID is a positive number.", nameof(tmdbId));
        var what = kind == MediaKind.Movie ? "movie" : "series";

        // TMDB must know the ID; otherwise the planner would quietly fall back to a title search.
        var found = await _enricher.SearchAsync(new MediaQuery { Kind = kind, Ids = new ExternalIds { Tmdb = id }, Language = "en" }, cancellationToken).ConfigureAwait(false);
        if (!found.Any(c => string.Equals(c.Candidate.ProviderItemId, id, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"TMDB has no {what} with ID {id}.");
        }

        var reserved = new Dictionary<string, string>(PathValidator.Comparer);
        foreach (var other in plan.Items)
        {
            if (other.DestinationPath is not null && !string.Equals(other.SourcePath, item.SourcePath, StringComparison.Ordinal))
            {
                reserved.TryAdd(other.DestinationPath, other.SourcePath);
            }
        }

        var only = new HashSet<string>(PathValidator.Comparer) { item.SourcePath };
        var chosen = new Dictionary<string, string>(PathValidator.Comparer) { [item.SourcePath] = id };
        var replanned = await PlanConfiguredAsync(plan.RootKind, only, cancellationToken, plan.RootPath, chosen, reserved).ConfigureAwait(false);
        var replacement = replanned.Items.FirstOrDefault(i => string.Equals(i.SourcePath, item.SourcePath, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The file is no longer where this preview found it. Make a new preview.");
        replacement = replacement with
        {
            Reasons = replacement.Reasons.Prepend($"You chose this match: TMDB {what} {id}.").ToList(),
        };
        return plan with { Items = ReplaceItem(plan.Items, replacement) };
    }

    /// <summary>Scans and plans a root. This method never creates, renames, moves, or deletes files.</summary>
    /// <param name="root">The root to scan.</param>
    /// <param name="rootKind">The root's configured kind.</param>
    /// <param name="maxFiles">The scan limit.</param>
    /// <param name="minimumConfidence">The identification threshold.</param>
    /// <param name="templates">The naming templates.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="libraryRoots">Movies, TV and anime roots; inbox items are planned into them.</param>
    /// <param name="onlyPaths">When set, only these videos are planned; the rest of the scan is left out.</param>
    /// <param name="chosenTmdbIds">TMDB IDs a person chose by video path: the movie's, or the series' for an episode.</param>
    /// <param name="reservedDestinations">Destinations other items of the same plan already take, by destination path.</param>
    /// <returns>The read-only plan.</returns>
    internal async Task<OrganizationPlan> PlanAsync(
        string root,
        OrganizerRootKind rootKind,
        int maxFiles,
        int minimumConfidence,
        NamingTemplateSet templates,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<OrganizerRootKind, string>? libraryRoots = null,
        IReadOnlySet<string>? onlyPaths = null,
        IReadOnlyDictionary<string, string>? chosenTmdbIds = null,
        IReadOnlyDictionary<string, string>? reservedDestinations = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(templates);
        if (maxFiles is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFiles));
        }

        if (minimumConfidence is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumConfidence));
        }

        if (!Enum.IsDefined(rootKind))
        {
            throw new ArgumentOutOfRangeException(nameof(rootKind));
        }

        var canonicalRoot = PathValidator.Canonicalize(root);
        if (canonicalRoot is null || !Directory.Exists(canonicalRoot))
        {
            throw new DirectoryNotFoundException("The configured media root is not an accessible absolute directory.");
        }

        var scan = _scanner.Scan(canonicalRoot, maxFiles, cancellationToken);
        var planned = new List<PlanItem>(scan.Videos.Count);
        var destinations = reservedDestinations is null
            ? new Dictionary<string, string>(PathValidator.Comparer)
            : new Dictionary<string, string>(reservedDestinations, PathValidator.Comparer);
        var outage = new ProviderOutage();
        foreach (var video in scan.Videos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (onlyPaths is not null && !onlyPaths.Contains(video.File.Path))
            {
                continue;
            }

            var chosenTmdbId = chosenTmdbIds is not null && chosenTmdbIds.TryGetValue(video.File.Path, out var chosen) ? chosen : null;
            planned.Add(await PlanVideoAsync(video, canonicalRoot, rootKind, minimumConfidence, templates, destinations, libraryRoots, outage, chosenTmdbId, cancellationToken).ConfigureAwait(false));
        }

        return new OrganizationPlan
        {
            Id = Guid.NewGuid(),
            RootKind = rootKind,
            RootPath = canonicalRoot,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = MarkDuplicates(planned),
            OrphanSidecars = scan.OrphanSidecars.Select(f => f.Path).ToList(),
            Skipped = scan.Skipped,
            Truncated = scan.Truncated,
        };
    }

    /// <summary>Stem-prefixed sidecars keep their suffix; folder-level artwork keeps its own name.</summary>
    private static string SidecarDestination(ScannedFile sidecar, string videoStem, string plannedStem, string directory)
    {
        var newName = sidecar.Name.StartsWith(videoStem, StringComparison.OrdinalIgnoreCase)
            ? plannedStem + sidecar.Name[videoStem.Length..]
            : sidecar.Name;
        return Path.Combine(directory, newName);
    }

    /// <summary>Lists the folders between the root and <paramref name="directory"/> that do not exist yet, outermost first.</summary>
    private static List<string> MissingDirectoryLevels(string root, string directory)
    {
        var missing = new List<string>();
        var current = directory;
        while (!Directory.Exists(current)
            && !string.Equals(current, root, PathValidator.Comparison)
            && PathValidator.IsBelow(root, current))
        {
            missing.Add(current);
            var parent = Path.GetDirectoryName(current);
            if (parent is null)
            {
                break;
            }

            current = parent;
        }

        missing.Reverse();
        return missing;
    }

    /// <summary>
    /// Items stay inside their own root; inbox items go to the Movies or TV root. An inbox may not overlap the root it
    /// feeds, or organized files would be scanned again as new arrivals.
    /// </summary>
    private static (OrganizerRootKind Kind, string? Root, string? Problem) ResolveDestinationRoot(
        string sourceRoot,
        OrganizerRootKind sourceKind,
        MediaKind kind,
        IReadOnlyDictionary<OrganizerRootKind, string>? libraryRoots)
    {
        if (sourceKind != OrganizerRootKind.Inbox)
        {
            return (sourceKind, sourceRoot, null);
        }

        return CheckLibraryRoot(sourceRoot, kind == MediaKind.Episode ? OrganizerRootKind.Tv : OrganizerRootKind.Movies, libraryRoots);
    }

    /// <summary>
    /// Checks that a library root an inbox item would move into exists and does not overlap the inbox.
    /// </summary>
    private static (OrganizerRootKind Kind, string? Root, string? Problem) CheckLibraryRoot(
        string sourceRoot,
        OrganizerRootKind target,
        IReadOnlyDictionary<OrganizerRootKind, string>? libraryRoots)
    {
        var configured = libraryRoots is not null && libraryRoots.TryGetValue(target, out var path) ? PathValidator.Canonicalize(path) : null;
        if (configured is null || !Directory.Exists(configured))
        {
            return (target, null, $"The {target} root is not configured or not accessible, so this inbox item cannot be placed.");
        }

        if (string.Equals(configured, sourceRoot, PathValidator.Comparison)
            || PathValidator.IsBelow(sourceRoot, configured)
            || PathValidator.IsBelow(configured, sourceRoot))
        {
            return (target, null, $"The inbox and the {target} root overlap; configure separate folders.");
        }

        return (target, configured, null);
    }

    private static bool TryAddSidecarStep(List<PlanStep> steps, ScannedFile sidecar, string sidecarDestination, string root)
    {
        if (PathValidator.CheckInside(root, sidecarDestination) is not null)
        {
            return false;
        }

        if (File.Exists(sidecarDestination) || Directory.Exists(sidecarDestination))
        {
            return false;
        }

        steps.Add(new PlanStep(PlanStepKind.MoveFile, sidecar.Path, sidecarDestination)
        {
            ExpectedSourceSize = sidecar.Size,
            ExpectedSourceLastWriteTicks = sidecar.LastWriteTimeUtc.Ticks,
        });
        return true;
    }

    private static PlanItem Basic(ScannedVideo video, MediaClass mediaClass, bool anime, PlanItemStatus status, string reason, int? confidence = null)
        => new()
        {
            SourcePath = video.File.Path,
            Class = mediaClass,
            IsAnime = anime,
            Confidence = confidence,
            Status = status,
            Reasons = [reason],
        };

    /// <summary>
    /// Marks items of one plan that share a duplicate key: the same matched movie or episode in the same resolution, edition
    /// and part. Each one names the others and waits for review, so automatic mode moves neither; nothing is merged or deleted.
    /// </summary>
    private static List<PlanItem> MarkDuplicates(List<PlanItem> items)
    {
        var groups = items
            .Where(i => i.DuplicateKey is not null)
            .GroupBy(i => i.DuplicateKey!, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.Select(i => i.SourcePath).ToList(), StringComparer.Ordinal);
        if (groups.Count == 0)
        {
            return items;
        }

        return items
            .Select(item => item.DuplicateKey is not null && groups.TryGetValue(item.DuplicateKey, out var paths) ? MarkDuplicate(item, paths) : item)
            .ToList();
    }

    private static PlanItem MarkDuplicate(PlanItem item, IReadOnlyList<string> paths)
    {
        var what = item.Class is MediaClass.Episode or MediaClass.Special ? "episode" : "movie";
        var reasons = item.Reasons
            .Append("Another file in this plan looks like the same " + what + " in the same version. Both files are kept; choose which one to move.")
            .ToList();
        return item with
        {
            DuplicateCandidates = item.DuplicateCandidates
                .Concat(paths.Where(p => !string.Equals(p, item.SourcePath, PathValidator.Comparison)))
                .Distinct(PathValidator.Comparer)
                .ToList(),
            Reasons = reasons,
            Status = item.Status == PlanItemStatus.Ready ? PlanItemStatus.RequiresReview : item.Status,
        };
    }

    private static PlanItem FindItem(OrganizationPlan plan, string sourcePath)
        => plan.Items.FirstOrDefault(i => string.Equals(i.SourcePath, sourcePath, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException("The plan has no item for that file.");

    private static MediaKind MatchKind(PlanItem item) => item.Class switch
    {
        MediaClass.Movie or MediaClass.MultiPartMovie => MediaKind.Movie,
        MediaClass.Episode or MediaClass.Special => MediaKind.Series,
        _ => throw new InvalidOperationException("Only a movie or an episode can be matched by hand. Jump Start could not tell what this file is, so give it a clearer name first."),
    };

    /// <summary>
    /// Puts a re-planned item in place of the old one. Other items are only marked when the new item duplicates them;
    /// a warning that the old item caused stays, which can only ask for more review.
    /// </summary>
    private static List<PlanItem> ReplaceItem(IReadOnlyList<PlanItem> items, PlanItem replacement)
    {
        var list = items.Select(i => string.Equals(i.SourcePath, replacement.SourcePath, StringComparison.Ordinal) ? replacement : i).ToList();
        if (replacement.DuplicateKey is null)
        {
            return list;
        }

        var same = list.Where(i => string.Equals(i.DuplicateKey, replacement.DuplicateKey, StringComparison.Ordinal)).Select(i => i.SourcePath).ToList();
        if (same.Count < 2)
        {
            return list;
        }

        return list
            .Select(item =>
            {
                if (!same.Contains(item.SourcePath, StringComparer.Ordinal))
                {
                    return item;
                }

                var isReplacement = string.Equals(item.SourcePath, replacement.SourcePath, StringComparison.Ordinal);
                return isReplacement || !item.DuplicateCandidates.Contains(replacement.SourcePath, PathValidator.Comparer)
                    ? MarkDuplicate(item, isReplacement ? same : [replacement.SourcePath])
                    : item;
            })
            .ToList();
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private static string? Render(NamingTemplate template, TemplateValues values, bool fileStem)
        => FilenameSanitizer.SanitizeComponent(ComponentRenderer.Render(template, values, fileStem), isFileStem: fileStem);

    private Task<OrganizationPlan> PlanConfiguredAsync(
        OrganizerRootKind rootKind,
        IReadOnlySet<string>? onlyPaths,
        CancellationToken cancellationToken,
        string? expectedRoot = null,
        IReadOnlyDictionary<string, string>? chosenTmdbIds = null,
        IReadOnlyDictionary<string, string>? reservedDestinations = null)
    {
        var configuration = _configuration.Current;
        if (!configuration.EnableManualOrganization)
        {
            throw new InvalidOperationException("Manual organization is disabled in the plugin configuration.");
        }

        var root = rootKind switch
        {
            OrganizerRootKind.Movies => configuration.MoviesRootPath,
            OrganizerRootKind.Tv => configuration.TvRootPath,
            OrganizerRootKind.Anime => configuration.AnimeRootPath,
            OrganizerRootKind.Inbox => configuration.InboxRootPath,
            _ => throw new ArgumentOutOfRangeException(nameof(rootKind)),
        };
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException("The selected organizer root has not been configured.");
        }

        if (expectedRoot is not null && !string.Equals(PathValidator.Canonicalize(root), expectedRoot, PathValidator.Comparison))
        {
            throw new InvalidOperationException("The organizer folders changed after this preview was made. Make a new preview.");
        }

        var libraryRoots = new Dictionary<OrganizerRootKind, string>
        {
            [OrganizerRootKind.Movies] = configuration.MoviesRootPath,
            [OrganizerRootKind.Tv] = configuration.TvRootPath,
            [OrganizerRootKind.Anime] = configuration.AnimeRootPath,
        };
        return PlanAsync(root, rootKind, configuration.MaxScanFiles, configuration.MinimumConfidence, configuration.GetNamingTemplateSet(), cancellationToken, libraryRoots, onlyPaths, chosenTmdbIds, reservedDestinations);
    }

    private async Task<PlanItem> PlanVideoAsync(
        ScannedVideo video,
        string root,
        OrganizerRootKind rootKind,
        int minimumConfidence,
        NamingTemplateSet templates,
        Dictionary<string, string> plannedDestinations,
        IReadOnlyDictionary<OrganizerRootKind, string>? libraryRoots,
        ProviderOutage outage,
        string? chosenTmdbId,
        CancellationToken cancellationToken)
    {
        var parsed = _parser.Parse(video.File.Path, root, rootKind, video.StackName, video.Part);
        var classification = MediaClassifier.Classify(parsed, rootKind);
        if (classification.Class is MediaClass.Unknown or MediaClass.Extra)
        {
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.RequiresReview, classification.Reason);
        }

        var kind = classification.Class is MediaClass.Episode or MediaClass.Special ? MediaKind.Episode : MediaKind.Movie;
        var (destinationRootKind, destinationRoot, rootProblem) = ResolveDestinationRoot(root, rootKind, kind, libraryRoots);
        if (destinationRoot is null)
        {
            // Checked before identification, so no provider request is spent on an item that cannot be placed.
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, rootProblem!);
        }

        var query = new MediaQuery
        {
            Kind = kind,
            Title = parsed.Title,
            Year = parsed.Year,
            Path = video.File.Path,
            Ids = parsed.Ids,
            SeriesIds = kind == MediaKind.Episode ? parsed.Ids : ExternalIds.Empty,
            SeasonNumber = parsed.SeasonNumber ?? (classification.Class == MediaClass.Special ? 0 : null),
            EpisodeNumber = parsed.EpisodeNumber ?? parsed.AbsoluteNumber,
            AirDate = kind == MediaKind.Episode ? parsed.AirDate : null,
            Language = "en",

            // One part of a split movie plays shorter than the movie, so its length says nothing.
            CompareRuntime = kind == MediaKind.Movie && parsed.Part is null,
        };
        if (chosenTmdbId is not null)
        {
            // A person chose the match, so it replaces any ID in the file name, as an ID tag would.
            var chosen = new ExternalIds { Tmdb = chosenTmdbId };
            query = kind == MediaKind.Episode ? query with { Ids = chosen, SeriesIds = chosen } : query with { Ids = chosen };
        }

        if (outage.Reason is not null)
        {
            // An earlier item found the identity provider unreachable: do not spend more requests on this plan.
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, outage.Reason);
        }

        // Only an inbox item can change roots, and only when the user has an Anime root.
        var animeRootConfigured = rootKind == OrganizerRootKind.Inbox
            && libraryRoots is not null
            && libraryRoots.TryGetValue(OrganizerRootKind.Anime, out var animePath)
            && !string.IsNullOrWhiteSpace(animePath);
        EnrichmentResult? seriesEnrichment = null;
        EnrichmentResult? enriched;
        try
        {
            if (kind == MediaKind.Episode && query.SeriesIds.IsEmpty)
            {
                // The season and episode stay on the series query, so candidates without this episode lose points.
                var seriesQuery = query with { Kind = MediaKind.Series, SeriesIds = ExternalIds.Empty };
                seriesEnrichment = await _enricher.EnrichAsync(seriesQuery, cancellationToken).ConfigureAwait(false);
                if (seriesEnrichment is null)
                {
                    return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.RequiresReview, "The series could not be identified from its title and year.");
                }

                query = query with { SeriesIds = seriesEnrichment.Metadata.Values.Ids.Merge(parsed.Ids) };
            }
            else if (kind == MediaKind.Episode && animeRootConfigured)
            {
                // The series is known by ID; its language and genres decide whether the episode is anime.
                seriesEnrichment = await _enricher.EnrichAsync(query with { Kind = MediaKind.Series, Ids = query.SeriesIds }, cancellationToken).ConfigureAwait(false);
            }

            enriched = await _enricher.EnrichAsync(query, cancellationToken).ConfigureAwait(false);
        }
        catch (ProviderUnavailableException ex)
        {
            // Nothing is moved without an identification; the item waits until the provider answers again.
            outage.Reason = "The metadata provider could not be reached, so this item was not identified. " + ex.Message + " Plan again later.";
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, outage.Reason);
        }

        if (enriched is null)
        {
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.RequiresReview, "No metadata match met the configured confidence threshold.");
        }

        if (enriched.EpisodeFoundByDate is EpisodeAddress byDate)
        {
            // An episode named by date gets its season and episode number from the provider's episode list.
            query = query with { SeasonNumber = byDate.SeasonNumber, EpisodeNumber = byDate.EpisodeNumber };
        }

        var record = enriched.Metadata.Values;
        var confidence = seriesEnrichment is null
            ? enriched.Confidence.Value
            : Math.Min(seriesEnrichment.Confidence.Value, enriched.Confidence.Value);
        var title = record.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, "The matched metadata has no usable title.", confidence);
        }

        var isAnime = classification.IsAnime;
        if (animeRootConfigured)
        {
            // The movie, or the series of an episode, decides; an episode's own record has no language or genres.
            var subject = (kind == MediaKind.Episode ? seriesEnrichment : enriched)?.Metadata.Values;
            if (subject is not null && AnimeRule.IsAnime(subject))
            {
                (destinationRootKind, destinationRoot, rootProblem) = CheckLibraryRoot(root, OrganizerRootKind.Anime, libraryRoots);
                if (destinationRoot is null)
                {
                    return Basic(video, classification.Class, true, PlanItemStatus.Blocked, "This is anime, and " + char.ToLowerInvariant(rootProblem![0]) + rootProblem[1..], confidence);
                }

                isAnime = true;
            }
        }

        var isEpisode = kind == MediaKind.Episode;
        var seriesTitle = isEpisode ? parsed.Title : title;
        var values = new TemplateValues
        {
            Title = isEpisode ? seriesTitle : title,
            OriginalTitle = record.OriginalTitle,
            Year = isEpisode ? parsed.Year : record.Year ?? parsed.Year,
            SeriesTitle = seriesTitle,
            SeasonNumber = query.SeasonNumber,
            EpisodeNumber = parsed.EpisodeNumber ?? parsed.AbsoluteNumber ?? enriched.EpisodeFoundByDate?.EpisodeNumber,
            EpisodeNumberEnd = parsed.EpisodeNumberEnd,
            AbsoluteNumber = parsed.AbsoluteNumber,
            EpisodeTitle = isEpisode ? title : null,
            Edition = parsed.Properties.Edition,
            Resolution = parsed.Properties.Resolution,
            Source = parsed.Properties.Source,
            Codec = parsed.Properties.Codec,
            AudioCodec = parsed.Properties.AudioCodec,
            Part = parsed.Part,
            TmdbId = record.Ids.Tmdb,
        };

        string directory;
        string stem;
        if (kind == MediaKind.Movie)
        {
            var folder = Render(templates[TemplateKind.MovieFolder], values, false);
            var filename = Render(templates[TemplateKind.MovieFile], values, true);
            if (folder is null || filename is null)
            {
                return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, "The movie naming template produced an empty or invalid component.", confidence);
            }

            directory = Path.Combine(destinationRoot, folder);
            stem = filename;
        }
        else
        {
            var seriesFolder = Render(templates[TemplateKind.SeriesFolder], values, false);
            var seasonNumber = query.SeasonNumber;
            var seasonFolder = seasonNumber is null ? null : seasonNumber == 0 ? "Specials" : Render(templates[TemplateKind.SeasonFolder], values, false);
            var episodeTemplate = isAnime && parsed.AbsoluteNumber is not null
                ? templates[TemplateKind.AnimeAbsoluteEpisodeFile]
                : templates[TemplateKind.EpisodeFile];
            var filename = Render(episodeTemplate, values, true);
            if (seriesFolder is null || seasonFolder is null || filename is null)
            {
                return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, "Episode metadata or a naming template is incomplete; no destination was planned.", confidence);
            }

            directory = Path.Combine(destinationRoot, seriesFolder, seasonFolder);
            stem = filename;
        }

        var destination = Path.Combine(directory, stem + video.File.Extension);
        var pathProblem = PathValidator.CheckInside(destinationRoot, destination);
        if (pathProblem is not null)
        {
            return Basic(video, classification.Class, classification.IsAnime, PlanItemStatus.Blocked, "The destination failed root confinement: " + pathProblem, enriched.Confidence.Value);
        }

        var collisions = new List<PlanCollision>();
        if (plannedDestinations.TryGetValue(destination, out var priorSource) && !string.Equals(priorSource, video.File.Path, PathValidator.Comparison))
        {
            collisions.Add(new PlanCollision(CollisionKind.PlanConflict, destination, "Another file in this plan targets the same destination."));
        }
        else
        {
            plannedDestinations[destination] = video.File.Path;
        }

        var collision = await CollisionDetector.CheckAsync(video.File.Path, destination, false, null, cancellationToken).ConfigureAwait(false);
        if (collision is not null)
        {
            collisions.Add(collision);
        }

        var sameName = FindSameNameVideos(directory, stem, destination, video.File.Path);
        var subjectId = isEpisode ? query.SeriesIds.Tmdb : record.Ids.Tmdb;
        var duplicateKey = confidence >= ConfidenceScore.HighThreshold && subjectId is not null
            ? string.Join(
                '|',
                query.SubjectKey(subjectId),
                values.EpisodeNumberEnd?.ToString(CultureInfo.InvariantCulture),
                Normalize(values.Resolution),
                Normalize(values.Edition),
                values.Part?.ToString(CultureInfo.InvariantCulture))
            : null;

        var reasons = new List<string>();
        if (sameName.Count > 0)
        {
            reasons.Add("The destination folder already has a video with the same name and another file type. It may be the same " + (isEpisode ? "episode" : "movie") + "; both files are kept, so check which one you want.");
        }

        if (confidence < minimumConfidence)
        {
            reasons.Add($"Match confidence {confidence} is below the required {minimumConfidence}.");
        }

        if (video.AmbiguousSidecars.Count > 0)
        {
            reasons.Add("One or more sidecars could belong to multiple video versions.");
        }

        if (collisions.Count > 0)
        {
            reasons.Add("The destination conflicts with an existing file or another planned item.");
        }

        var status = string.Equals(video.File.Path, destination, PathValidator.Comparison)
            ? PlanItemStatus.AlreadyOrganized
            : collisions.Count > 0 ? PlanItemStatus.RequiresReview
            : reasons.Count > 0 ? PlanItemStatus.RequiresReview
            : PlanItemStatus.Ready;
        if (status == PlanItemStatus.AlreadyOrganized)
        {
            reasons.Add("The file already has the path produced by the templates.");
        }

        var steps = new List<PlanStep>();
        if (status is (PlanItemStatus.Ready or PlanItemStatus.RequiresReview) && confidence >= minimumConfidence && collisions.Count == 0)
        {
            // One step per missing folder level (outermost first), so the journal records every folder this
            // operation creates and a later rollback can remove each of them, not only the innermost one.
            foreach (var missingDirectory in MissingDirectoryLevels(destinationRoot, directory))
            {
                steps.Add(new PlanStep(PlanStepKind.CreateDirectory, null, missingDirectory));
            }

            steps.Add(new PlanStep(PlanStepKind.MoveFile, video.File.Path, destination)
            {
                ExpectedSourceSize = video.File.Size,
                ExpectedSourceLastWriteTicks = video.File.LastWriteTimeUtc.Ticks,
            });
            foreach (var sidecar in video.Sidecars)
            {
                var sidecarDestination = SidecarDestination(sidecar, video.File.Stem, stem, directory);
                if (!TryAddSidecarStep(steps, sidecar, sidecarDestination, destinationRoot))
                {
                    reasons.Add("A sidecar destination is unsafe or already occupied.");
                    status = PlanItemStatus.RequiresReview;
                    steps.Clear();
                    break;
                }
            }

            // Ambiguous sidecars (Subs/ folder, multi-version folders) move only after explicit approval,
            // which execution requires for a RequiresReview item; their destination keeps the original suffix.
            foreach (var sidecar in video.AmbiguousSidecars)
            {
                var sidecarDestination = SidecarDestination(sidecar, video.File.Stem, stem, directory);
                _ = TryAddSidecarStep(steps, sidecar, sidecarDestination, destinationRoot);
            }
        }

        var id = record.Ids.Tmdb is null ? "metadata ID unavailable" : "TMDB " + record.Ids.Tmdb;
        var yearText = record.Year?.ToString(CultureInfo.InvariantCulture) ?? "year unknown";
        var matchTitle = isEpisode ? seriesTitle + " · " + title : title;
        return new PlanItem
        {
            SourcePath = video.File.Path,
            DestinationPath = destination,
            DestinationRootKind = destinationRootKind,
            Class = classification.Class,
            IsAnime = isAnime,
            Confidence = confidence,
            Match = $"{classification.Class} · {id} · {matchTitle} ({yearText})",
            Status = status,
            Reasons = reasons,
            Steps = steps,
            Collisions = collisions,
            DuplicateCandidates = sameName,
            DuplicateKey = duplicateKey,
        };
    }

    /// <summary>
    /// Lists videos in the destination folder that have the planned name with another extension. Reads only; a folder that
    /// does not exist or cannot be read gives none.
    /// </summary>
    private List<string> FindSameNameVideos(string directory, string stem, string destination, string source)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            return Directory.EnumerateFiles(directory, "*", options)
                .Where(path => !string.Equals(path, destination, PathValidator.Comparison) && !string.Equals(path, source, PathValidator.Comparison))
                .Where(path => _videoExtensions.Contains(Path.GetExtension(path))
                    && string.Equals(Path.GetFileNameWithoutExtension(path), stem, PathValidator.Comparison))
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Remembers, for one plan, that the identity provider could not be reached.</summary>
    private sealed class ProviderOutage
    {
        public string? Reason { get; set; }
    }
}
