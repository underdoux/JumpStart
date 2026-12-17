using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Health;
using JumpStart.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JumpStart.Api;

/// <summary>
/// Administrator-only Jump Start API.
/// </summary>
[ApiController]
[Route("JumpStart")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class JumpStartController : ControllerBase
{
    private readonly PluginHealth _health;
    private readonly IJumpStartDatabase _database;
    private readonly ISecretStore _secrets;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly IOperationJournal _operations;
    private readonly SafeFileOperationService _fileOperations;

    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartController"/> class.
    /// </summary>
    /// <param name="health">Health tracker.</param>
    /// <param name="database">Database.</param>
    /// <param name="secrets">Credential store.</param>
    /// <param name="configuration">Configuration accessor.</param>
    /// <param name="operations">Operation journal.</param>
    /// <param name="fileOperations">The safe file operation service.</param>
    public JumpStartController(
        PluginHealth health,
        IJumpStartDatabase database,
        ISecretStore secrets,
        IPluginConfigurationAccessor configuration,
        IOperationJournal operations,
        SafeFileOperationService fileOperations)
    {
        _health = health;
        _database = database;
        _secrets = secrets;
        _configuration = configuration;
        _operations = operations;
        _fileOperations = fileOperations;
    }

    /// <summary>
    /// Gets plugin status.
    /// </summary>
    /// <returns>The plugin status.</returns>
    [HttpGet("Health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<HealthResponse> GetHealth()
    {
        var configuration = _configuration.Current;
        return new HealthResponse
        {
            Version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "unknown",
            DatabaseState = _health.DatabaseState,
            DatabaseError = _health.DatabaseError,
            SchemaVersion = _database.SchemaVersion,
            DryRun = configuration.DryRun,
            AutomaticOrganization = configuration.EnableAutomaticOrganization,
        };
    }

    /// <summary>
    /// Gets which credentials are configured. Values are never returned.
    /// </summary>
    /// <returns>Configured state per credential.</returns>
    [HttpGet("Secrets")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyDictionary<string, bool>> GetSecretStatus()
        => _secrets.GetStatus().ToDictionary(p => p.Key.ToString(), p => p.Value);

    /// <summary>
    /// Stores a credential.
    /// </summary>
    /// <param name="kind">The credential kind, for example <c>TmdbApiKey</c>.</param>
    /// <param name="request">The credential value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpPut("Secrets/{kind}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetSecret([FromRoute] string kind, [FromBody] SecretUpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryParseKind(kind, out var secretKind))
        {
            return NotFound();
        }

        // The reason describes the problem without echoing the value.
        var problem = FileSecretStore.Problem(request.Value);
        if (problem is not null)
        {
            return BadRequest(problem);
        }

        try
        {
            await _secrets.SetSecretAsync(secretKind, request.Value ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return BadRequest("The value cannot be stored.");
        }

        return NoContent();
    }

    /// <summary>
    /// Removes a credential.
    /// </summary>
    /// <param name="kind">The credential kind.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content if removed; not found if unknown or not set.</returns>
    [HttpDelete("Secrets/{kind}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveSecret([FromRoute] string kind, CancellationToken cancellationToken)
    {
        if (!TryParseKind(kind, out var secretKind))
        {
            return NotFound();
        }

        return await _secrets.RemoveSecretAsync(secretKind, cancellationToken).ConfigureAwait(false)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// Gets the recent operation history, newest first.
    /// </summary>
    /// <param name="limit">Maximum entries to return (1-200).</param>
    /// <param name="offset">Entries to skip for paging by recency.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The operation history.</returns>
    [HttpGet("Operations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OperationHistoryResponse>>> GetOperationHistory(
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var entries = await _operations.GetHistoryAsync(new OperationHistoryQuery { Limit = limit, Offset = offset }, cancellationToken).ConfigureAwait(false);
        return entries
            .Select(entry => new OperationHistoryResponse
            {
                Id = entry.Id,
                State = entry.State,
                CreatedAt = entry.CreatedAt,
                UpdatedAt = entry.UpdatedAt,
                ErrorMessage = entry.ErrorMessage,
                StepCount = entry.StepCount,
                FinishedStepCount = entry.FinishedStepCount,
                PrimaryDestinationPath = entry.PrimaryDestinationPath,
            })
            .ToList();
    }

    /// <summary>
    /// Gets one journaled operation with its ordered steps.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The operation detail, or not found.</returns>
    [HttpGet("Operations/{operationId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OperationDetailResponse>> GetOperation([FromRoute] Guid operationId, CancellationToken cancellationToken)
    {
        var operation = await _operations.GetAsync(operationId, cancellationToken).ConfigureAwait(false);
        if (operation is null)
        {
            return NotFound();
        }

        return new OperationDetailResponse
        {
            Id = operation.Id,
            RootPath = operation.RootPath,
            DestinationRootPath = operation.DestinationRootPath,
            State = operation.State,
            CreatedAt = operation.CreatedAt,
            UpdatedAt = operation.UpdatedAt,
            ErrorMessage = operation.ErrorMessage,
            Steps = operation.Steps
                .Select(step => new OperationStepResponse
                {
                    Sequence = step.Sequence,
                    Kind = step.Kind,
                    State = step.State,
                    SourcePath = step.SourcePath,
                    DestinationPath = step.DestinationPath,
                    SourceRetained = step.SourceRetained,
                    DirectoryCreated = step.DirectoryCreated,
                })
                .ToList(),
        };
    }

    /// <summary>
    /// Requests a rollback of a finished filesystem operation whose files still match their journaled fingerprints.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="approved">Must be true; a rollback never runs implicitly.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resulting operation state, or a refusal reason.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The operation identifier selects an internal journal row; every path used comes from that journal and is re-validated inside SafeFileOperationService.")]
    [HttpPost("Operations/{operationId:guid}/Rollback")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OperationExecutionResult>> RollbackOperation(
        [FromRoute] Guid operationId,
        [FromQuery] bool approved,
        CancellationToken cancellationToken)
    {
        if (!approved)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Rollback requires explicit approval.",
                Detail = "Pass approved=true to confirm that the files should be moved back.",
            });
        }

        try
        {
            return await _fileOperations.RollbackCompletedOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new Microsoft.AspNetCore.Mvc.ProblemDetails { Title = "The operation cannot be rolled back.", Detail = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    private static bool TryParseKind(string value, out SecretKind kind)
    {
        // Match names only: Enum.TryParse alone would also accept numbers such as "99".
        kind = default;
        return Enum.GetNames<SecretKind>().Contains(value, StringComparer.OrdinalIgnoreCase)
            && Enum.TryParse(value, ignoreCase: true, out kind);
    }
}
