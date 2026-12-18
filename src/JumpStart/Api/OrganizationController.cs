using System;
using System.Collections.Generic;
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
            _plans.Store(plan);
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
    /// <returns>The plan, or 404 when it is unknown or was lost in a restart.</returns>
    [HttpGet("Organization/Plans/{planId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<OrganizationPlanResponse> GetPlan([FromRoute] Guid planId)
        => _plans.Get(planId) is { } plan ? ToResponse(plan) : NotFound();

    /// <summary>
    /// Returns what automatic mode has prepared for the inbox. Automatic mode only plans; every move waits for a
    /// person's approval.
    /// </summary>
    /// <returns>The inbox review state.</returns>
    [HttpGet("Organization/Inbox/Review")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<InboxReviewResponse> GetInboxReview()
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

        var latest = _review.Latest;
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
            PlanAvailable = latest is not null && _plans.Get(latest.PlanId) is not null,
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
    /// <returns>The library review state.</returns>
    [HttpGet("Organization/Library/Review")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<LibraryReviewResponse> GetLibraryReview()
    {
        var enabled = _configuration.Current.EnableLibraryItemPlanning;
        if (_libraryReview is null)
        {
            return new LibraryReviewResponse { Enabled = enabled };
        }

        return new LibraryReviewResponse
        {
            Enabled = enabled,
            WaitingItems = _libraryReview.WaitingCount,
            LastError = _libraryReview.LastError,
            Plans = [.. _libraryReview.GetLatest().Select(state => new LibraryReviewPlan
            {
                RootKind = state.RootKind,
                PlanId = state.PlanId,
                PlanAvailable = _plans.Get(state.PlanId) is not null,
                PreparedAt = state.PreparedAt,
                NewItems = state.NewItems,
                ReadyCount = state.ReadyCount,
                ReviewCount = state.ReviewCount,
                BlockedCount = state.BlockedCount,
            })],
        };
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
