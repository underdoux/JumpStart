using System;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Health;
using JumpStart.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JumpStart.Api;

/// <summary>
/// Administrator-only maintenance of Jump Start's own data. Nothing here reads, moves or deletes media files.
/// </summary>
[ApiController]
[Route("JumpStart/Maintenance")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class MaintenanceController : ControllerBase
{
    private readonly PluginHealth _health;
    private readonly IJumpStartDatabase _database;
    private readonly JumpStartPaths _paths;
    private readonly SqliteProviderCache _cache;
    private readonly IPluginConfigurationAccessor _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="MaintenanceController"/> class.
    /// </summary>
    /// <param name="health">Health tracker.</param>
    /// <param name="database">The Jump Start database.</param>
    /// <param name="paths">Where Jump Start keeps its data.</param>
    /// <param name="cache">The provider response cache.</param>
    /// <param name="configuration">Plugin configuration accessor.</param>
    public MaintenanceController(PluginHealth health, IJumpStartDatabase database, JumpStartPaths paths, SqliteProviderCache cache, IPluginConfigurationAccessor configuration)
    {
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    /// <summary>
    /// Returns the size of the database and the use of the provider cache.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The maintenance facts.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<MaintenanceResponse>> GetMaintenance(CancellationToken cancellationToken)
    {
        var providers = await _cache.GetUsageAsync(cancellationToken).ConfigureAwait(false);
        return new MaintenanceResponse
        {
            DatabaseState = _health.DatabaseState,
            SchemaVersion = _database.SchemaVersion,
            DatabaseBytes = _paths.MeasureDatabaseBytes(),
            CacheLimitMegabytes = _configuration.Current.CacheSizeLimitMegabytes,
            CacheEntries = providers.Sum(provider => provider.Entries),
            CacheBytes = providers.Sum(provider => provider.Bytes),
            Providers = providers,
        };
    }

    /// <summary>
    /// Removes every cached provider response, so the next refresh asks the providers again.
    /// Identifications, ratings, the operation history and media files are not touched.
    /// </summary>
    /// <param name="approved">Must be true; the dashboard sends it only after the administrator confirmed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of removed responses, 409 without approval, or 503 when the database is unavailable.</returns>
    [HttpPost("ProviderCache/Clear")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CacheClearResponse>> ClearProviderCache([FromQuery] bool approved, CancellationToken cancellationToken)
    {
        if (!approved)
        {
            return Conflict(new ProblemDetails { Title = "The provider cache was not cleared.", Detail = "Confirm before clearing the provider cache." });
        }

        var removed = await _cache.ClearAsync(cancellationToken).ConfigureAwait(false);
        if (removed is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails { Title = "The provider cache was not cleared.", Detail = "The Jump Start database is not available, so nothing was cleared." });
        }

        return new CacheClearResponse { RemovedEntries = removed.Value };
    }
}
