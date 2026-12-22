using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Planning;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JumpStart.Api;

/// <summary>
/// Administrator-only API for planning and executing media organization.
/// </summary>
[ApiController]
[Route("JumpStart")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class OrganizationController : ControllerBase
{
    private const int MaxMatchCandidates = 10;

    private readonly OrganizationPlanner _planner;
    private readonly SafeFileOperationService _operations;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly PlanRegistry _plans;
    private readonly InboxReviewService? _review;
    private readonly LibraryReviewService? _libraryReview;
    private readonly InboxPipeline? _pipeline;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrganizationController"/> class.
    /// </summary>
    /// <param name="planner">The read-only planner.</param>
    /// <param name="operations">The safe file operation service.</param>
    /// <param name="configuration">Configuration accessor.</param>
    /// <param name="plans">The registry that keeps each generated plan until a person approves its items.</param>
    /// <param name="review">The automatic-mode service that prepares inbox plans for approval.</param>
    /// <param name="libraryReview">The service that prepares plans for items Jellyfin added to a library root.</param>
    /// <param name="pipeline">The automatic-mode queue of inbox files that are still arriving.</param>
    public OrganizationController(OrganizationPlanner planner, SafeFileOperationService operations, IPluginConfigurationAccessor configuration, PlanRegistry plans, InboxReviewService? review = null, LibraryReviewService? libraryReview = null, InboxPipeline? pipeline = null)
    {
        _pipeline = pipeline;
        _review = review;
        _libraryReview = libraryReview;
        _planner = planner;
        _operations = operations;
        _configuration = configuration;
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
    }

    /// <summary>
    /// Generates a read-only organization plan for a configured root. Never touches files.
    /// </summary>
    /// <param name="rootKind">The configured root to scan: Movies, Tv, Anime, or Inbox.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The plan, or a refusal reason.</returns>
    [HttpPost("Organization/{rootKind}/Plan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OrganizationPlanResponse>> PlanRoot([FromRoute] string rootKind, CancellationToken cancellationToken)
    {
        if (!Enum.GetNames<OrganizerRootKind>().Contains(rootKind, StringComparer.OrdinalIgnoreCase)
            || !Enum.TryParse(rootKind, ignoreCase: true, out OrganizerRootKind kind))
        {
            return BadRequest(new ProblemDetails { Title = "Unknown organizer root.", Detail = "Use Movies, Tv, Anime, or Inbox." });
        }

        try
        {
            var plan = await _planner.PlanConfiguredRootAsync(kind, cancellationToken).ConfigureAwait(false);

            // Keep the plan so that Execute can find the items a person approves from it.
            await _plans.StoreAsync(plan, cancellationToken).ConfigureAwait(false);
            return ToResponse(plan);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails { Title = "The plan cannot be generated.", Detail = ex.Message });
        }
        catch (DirectoryNotFoundException ex)
        {
            return BadRequest(new ProblemDetails { Title = "The configured root is not accessible.", Detail = ex.Message });
        }
    }

    /// <summary>
    /// Returns a plan made earlier, such as the one automatic mode prepared for the inbox. Never touches files.
    /// </summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The plan, or 404 when it is unknown or newer plans replaced it.</returns>
    [HttpGet("Organization/Plans/{planId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrganizationPlanResponse>> GetPlan([FromRoute] Guid planId, CancellationToken cancellationToken)
        => await _plans.GetAsync(planId, cancellationToken).ConfigureAwait(false) is { } plan ? ToResponse(plan) : NotFound();

    /// <summary>
    /// Returns what automatic mode has prepared for the inbox. Automatic mode only plans; every move waits for a
    /// person's approval.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The inbox review state.</returns>
    [HttpGet("Organization/Inbox/Review")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<InboxReviewResponse>> GetInboxReview(CancellationToken cancellationToken)
    {
        var arriving = _pipeline?.GetPending() ?? [];
        var arrivingFiles = arriving
            .Take(InboxReviewResponse.MaxListedFiles)
            .Select(pending => new InboxQueuedFileResponse { Path = pending.Key, NextCheckAt = pending.Value })
            .ToArray();
        if (_review is null)
        {
            return new InboxReviewResponse { ArrivingFiles = arriving.Count, Arriving = arrivingFiles };
        }

        await _review.RestoreAsync(cancellationToken).ConfigureAwait(false);
        var latest = _review.Latest;
        var planAvailable = latest is not null && await _plans.GetAsync(latest.PlanId, cancellationToken).ConfigureAwait(false) is not null;
        return new InboxReviewResponse
        {
            ArrivingFiles = arriving.Count,
            Arriving = arrivingFiles,
            Waiting = _review.GetWaitingPaths()
                .Take(InboxReviewResponse.MaxListedFiles)
                .Select(path => new InboxQueuedFileResponse { Path = path })
                .ToArray(),
            WaitingFiles = _review.WaitingCount,
            PlanId = latest?.PlanId,
            PlanAvailable = planAvailable,
            PreparedAt = latest?.PreparedAt,
            NewFiles = latest?.NewFiles ?? 0,
            ReadyCount = latest?.ReadyCount ?? 0,
            ReviewCount = latest?.ReviewCount ?? 0,
            BlockedCount = latest?.BlockedCount ?? 0,
            LastError = _review.LastError,
        };
    }

    /// <summary>
    /// Returns the plans prepared for films and episodes Jellyfin added to the Movies, TV or Anime root. Nothing in
    /// them moves until a person approves it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The library review state.</returns>
    [HttpGet("Organization/Library/Review")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<LibraryReviewResponse>> GetLibraryReview(CancellationToken cancellationToken)
    {
        var enabled = _configuration.Current.EnableLibraryItemPlanning;
        if (_libraryReview is null)
        {
            return new LibraryReviewResponse { Enabled = enabled };
        }

        await _libraryReview.RestoreAsync(cancellationToken).ConfigureAwait(false);
        var plans = new List<LibraryReviewPlan>();
        foreach (var state in _libraryReview.GetLatest())
        {
            plans.Add(new LibraryReviewPlan
            {
                RootKind = state.RootKind,
                PlanId = state.PlanId,
                PlanAvailable = await _plans.GetAsync(state.PlanId, cancellationToken).ConfigureAwait(false) is not null,
                PreparedAt = state.PreparedAt,
                NewItems = state.NewItems,
                ReadyCount = state.ReadyCount,
                ReviewCount = state.ReviewCount,
                BlockedCount = state.BlockedCount,
            });
        }

        return new LibraryReviewResponse
        {
            Enabled = enabled,
            WaitingItems = _libraryReview.WaitingCount,
            LastError = _libraryReview.LastError,
            Plans = plans,
        };
    }

    /// <summary>
    /// Lists TMDB matches a person can choose for one item of a plan: movies for a movie, series for an episode.
    /// Never touches files.
    /// </summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="sourcePath">The item's source path inside that plan.</param>
    /// <param name="query">The title to search for; empty uses the title read from the file name.</param>
    /// <param name="year">The year to search for, if any.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The candidates, best first, or a refusal reason.</returns>
    [HttpGet("Organization/Plans/{planId}/Candidates")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IReadOnlyList<MatchCandidateResponse>>> GetMatchCandidates(
        [FromRoute] Guid planId,
        [FromQuery] string sourcePath,
        [FromQuery] string? query,
        [FromQuery] int? year,
        CancellationToken cancellationToken)
    {
        if (await _plans.GetAsync(planId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return NotFound();
        }

        if (query is { Length: > 200 } || year is < 1870 or > 2200)
        {
            return BadRequest(new ProblemDetails { Title = "The search is not valid.", Detail = "Use a title of up to 200 characters and a four-digit year." });
        }

        try
        {
            var candidates = await _planner.SearchMatchesAsync(plan, sourcePath, query, year, cancellationToken).ConfigureAwait(false);
            var episode = plan.Items.Any(i => string.Equals(i.SourcePath, sourcePath, StringComparison.Ordinal) && i.Class is MediaClass.Episode or MediaClass.Special);
            return candidates.Take(MaxMatchCandidates).Select(c => new MatchCandidateResponse
            {
                TmdbId = c.Candidate.ProviderItemId,
                Title = c.Candidate.Title,
                OriginalTitle = string.Equals(c.Candidate.OriginalTitle, c.Candidate.Title, StringComparison.Ordinal) ? null : c.Candidate.OriginalTitle,
                Year = c.Candidate.Year,
                Overview = c.Candidate.Overview,
                Confidence = c.Confidence.Value,
                TmdbUrl = TmdbPage(episode, c.Candidate.ProviderItemId),
            }).ToList();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "This item cannot be matched by hand.", Detail = ex.Message });
        }
        catch (ProviderUnavailableException ex)
        {
            return Conflict(new ProblemDetails { Title = "TMDB could not be reached.", Detail = ex.Message });
        }
    }

    /// <summary>
    /// Plans one item again with the TMDB match a person chose and keeps the updated plan. Never touches files; the
    /// item still waits for approval like any other.
    /// </summary>
    /// <param name="planId">The plan identifier.</param>
    /// <param name="sourcePath">The item's source path inside that plan.</param>
    /// <param name="tmdbId">The chosen TMDB ID: the movie's, or the series' for an episode.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated plan, or a refusal reason.</returns>
    [HttpPost("Organization/Plans/{planId}/Match")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrganizationPlanResponse>> ChooseMatch(
        [FromRoute] Guid planId,
        [FromQuery] string sourcePath,
        [FromQuery] string tmdbId,
        CancellationToken cancellationToken)
    {
        if (await _plans.GetAsync(planId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return NotFound();
        }

        try
        {
            var updated = await _planner.PlanWithChosenMatchAsync(plan, sourcePath, tmdbId, cancellationToken).ConfigureAwait(false);
            if (await _plans.GetAsync(planId, cancellationToken).ConfigureAwait(false) is null)
            {
                // The plan expired while TMDB answered; storing it again would bring back a plan nobody can see.
                return NotFound();
            }

            await _plans.StoreAsync(updated, cancellationToken).ConfigureAwait(false);
            return ToResponse(updated);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException)
        {
            return BadRequest(new ProblemDetails { Title = "The TMDB ID is not valid.", Detail = "A TMDB ID is a positive number, such as 603." });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "The match cannot be used.", Detail = ex.Message });
        }
        catch (ProviderUnavailableException ex)
        {
            return Conflict(new ProblemDetails { Title = "TMDB could not be reached.", Detail = ex.Message });
        }
        catch (DirectoryNotFoundException ex)
        {
            return Conflict(new ProblemDetails { Title = "The configured root is not accessible.", Detail = ex.Message });
        }
    }

    /// <summary>
    /// Executes one approved plan item: creates folders, moves and renames the video and its sidecars,
    /// journals every step, and synchronizes Jellyfin. Refuses when approval, manual organization,
    /// dry run, or safety conditions are not satisfied.
    /// </summary>
    /// <param name="planId">The plan identifier the item belongs to.</param>
    /// <param name="sourcePath">The item's source path inside that plan.</param>
    /// <param name="approved">Must be true; execution never runs implicitly.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The operation result, or a refusal reason.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The plan identifier selects an in-memory read-only plan; every path is re-validated against the configured root inside SafeFileOperationService.")]
    [HttpPost("Organization/Execute")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OperationExecutionResult>> ExecuteItem(
        [FromQuery] Guid planId,
        [FromQuery] string sourcePath,
        [FromQuery] bool approved,
        CancellationToken cancellationToken)
    {
        if (!approved)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Execution requires explicit approval.",
                Detail = "Pass approved=true to confirm the move after reviewing the plan.",
            });
        }

        try
        {
            var result = await _operations.ExecutePlannedItemAsync(planId, sourcePath, cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "The item cannot be executed.", Detail = ex.Message });
        }
        catch (IOException ex)
        {
            return Conflict(new ProblemDetails { Title = "The filesystem changed after the plan was generated.", Detail = ex.Message });
        }
    }

    private static Uri TmdbPage(bool series, string tmdbId)
        => new(string.Create(CultureInfo.InvariantCulture, $"https://www.themoviedb.org/{(series ? "tv" : "movie")}/{Uri.EscapeDataString(tmdbId)}"));

    private static OrganizationPlanResponse ToResponse(OrganizationPlan plan)
        => new()
        {
            Id = plan.Id,
            RootKind = plan.RootKind,
            RootPath = plan.RootPath,
            CreatedAt = plan.CreatedAt,
            Items = plan.Items.Select(item => new PlanItemResponse
            {
                SourcePath = item.SourcePath,
                DestinationPath = item.DestinationPath,
                DestinationRootKind = item.DestinationRootKind,
                Class = item.Class,
                IsAnime = item.IsAnime,
                Confidence = item.Confidence,
                Match = item.Match,
                Status = item.Status,
                Reasons = item.Reasons,
                Steps = item.Steps.Select(step => new PlanStepResponse
                {
                    Kind = step.Kind,
                    SourcePath = step.SourcePath,
                    DestinationPath = step.DestinationPath,
                }).ToList(),
                Collisions = item.Collisions.Select(collision => new PlanCollisionResponse
                {
                    Kind = collision.Kind,
                    Path = collision.Path,
                    Message = collision.Message,
                    SuggestedPath = collision.SuggestedPath,
                }).ToList(),
                DuplicateCandidates = item.DuplicateCandidates,
            }).ToList(),
            OrphanSidecars = plan.OrphanSidecars,
            Skipped = plan.Skipped.Select(skip => new ScanSkipResponse
            {
                Path = skip.Path,
                Reason = skip.Reason,
            }).ToList(),
            Truncated = plan.Truncated,
        };
}
