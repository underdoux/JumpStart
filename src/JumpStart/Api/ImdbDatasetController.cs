using System;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Health;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JumpStart.Api;

/// <summary>
/// Administrator-only API for IMDb's official ratings file.
/// </summary>
[ApiController]
[Route("JumpStart")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class ImdbDatasetController : ControllerBase
{
    private readonly IImdbDatasetImporter _importer;
    private readonly IImdbRatingStore _store;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImdbDatasetController"/> class.
    /// </summary>
    /// <param name="importer">The importer.</param>
    /// <param name="store">The stored ratings.</param>
    /// <param name="configuration">Plugin configuration.</param>
    /// <param name="health">Provider health.</param>
    public ImdbDatasetController(IImdbDatasetImporter importer, IImdbRatingStore store, IPluginConfigurationAccessor configuration, ProviderHealthMonitor health)
    {
        _importer = importer ?? throw new ArgumentNullException(nameof(importer));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _health = health ?? throw new ArgumentNullException(nameof(health));
    }

    /// <summary>
    /// Gets the state of the IMDb ratings file.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The state.</returns>
    [HttpGet("ImdbDataset")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ImdbDatasetResponse>> GetState(CancellationToken cancellationToken)
    {
        var state = await _store.GetStateAsync(cancellationToken).ConfigureAwait(false);
        return new ImdbDatasetResponse
        {
            Enabled = _configuration.Current.EnableImdbDataset,
            Running = _importer.IsRunning,
            ImportedAt = state?.ImportedAt,
            TitleCount = state?.TitleCount ?? 0,
            LastError = LastError(),
        };
    }

    /// <summary>
    /// Downloads and imports the IMDb ratings file now, even if the stored one is less than a day old.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The outcome; 409 when the setting is off or an import is already running.</returns>
    [HttpPost("ImdbDataset/Import")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ImdbDatasetResponse>> Import(CancellationToken cancellationToken)
    {
        var result = await _importer.ImportAsync(force: true, cancellationToken).ConfigureAwait(false);
        if (result.Status is ImdbImportStatus.Disabled or ImdbImportStatus.AlreadyRunning)
        {
            return Conflict(new ProblemDetails { Title = "The IMDb ratings file cannot be downloaded now.", Detail = result.Message });
        }

        return new ImdbDatasetResponse
        {
            Enabled = _configuration.Current.EnableImdbDataset,
            Running = _importer.IsRunning,
            ImportedAt = result.State?.ImportedAt,
            TitleCount = result.State?.TitleCount ?? 0,
            Status = result.Status,
            Message = result.Message,
            LastError = LastError(),
        };
    }

    private string? LastError()
    {
        var health = _health.Snapshot().FirstOrDefault(h => h.Source == MetadataSource.ImdbDataset);
        return health?.LastFailure is not null && (health.LastSuccess is null || health.LastFailure > health.LastSuccess) ? health.LastError : null;
    }
}
