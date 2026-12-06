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

    /// <summary>
    /// Initializes a new instance of the <see cref="JumpStartController"/> class.
    /// </summary>
    /// <param name="health">Health tracker.</param>
    /// <param name="database">Database.</param>
    /// <param name="secrets">Credential store.</param>
    /// <param name="configuration">Configuration accessor.</param>
    public JumpStartController(
        PluginHealth health,
        IJumpStartDatabase database,
        ISecretStore secrets,
        IPluginConfigurationAccessor configuration)
    {
        _health = health;
        _database = database;
        _secrets = secrets;
        _configuration = configuration;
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

        try
        {
            await _secrets.SetSecretAsync(secretKind, request.Value ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            // The message describes the problem without echoing the value.
            return BadRequest(ex.Message);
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

    private static bool TryParseKind(string value, out SecretKind kind)
    {
        // Match names only: Enum.TryParse alone would also accept numbers such as "99".
        kind = default;
        return Enum.GetNames<SecretKind>().Contains(value, StringComparer.OrdinalIgnoreCase)
            && Enum.TryParse(value, ignoreCase: true, out kind);
    }
}
