using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.BackgroundJobs;

/// <summary>
/// Deletes the cached responses of a provider that is turned off: when the server starts and
/// each time the settings are saved.
/// </summary>
public sealed partial class ProviderCachePurgeService : IHostedService
{
    private readonly IProviderCache _cache;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ILogger<ProviderCachePurgeService> _logger;
    private Plugin? _plugin;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProviderCachePurgeService"/> class.
    /// </summary>
    /// <param name="cache">The provider cache.</param>
    /// <param name="configuration">Configuration (which providers are turned on).</param>
    /// <param name="logger">Logger.</param>
    public ProviderCachePurgeService(IProviderCache cache, IPluginConfigurationAccessor configuration, ILogger<ProviderCachePurgeService> logger)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _plugin = Plugin.Instance;
        if (_plugin is not null)
        {
            _plugin.ConfigurationChanged += OnConfigurationChanged;
        }

        await PurgeSafelyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_plugin is not null)
        {
            _plugin.ConfigurationChanged -= OnConfigurationChanged;
            _plugin = null;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Deletes the cached responses of every provider that is turned off.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    internal async Task PurgeDisabledProvidersAsync(CancellationToken cancellationToken)
    {
        foreach (var source in DisabledCachedProviders(_configuration.Current))
        {
            await _cache.RemoveProviderAsync(source, cancellationToken).ConfigureAwait(false);
        }
    }

    private static IEnumerable<MetadataSource> DisabledCachedProviders(PluginConfiguration configuration)
    {
        // Only the online providers store responses in the cache.
        if (!configuration.EnableTmdb)
        {
            yield return MetadataSource.Tmdb;
        }

        if (!configuration.EnableOmdb)
        {
            yield return MetadataSource.Omdb;
        }

        if (!configuration.EnableTrakt)
        {
            yield return MetadataSource.Trakt;
        }

        if (!configuration.EnableTvdb)
        {
            yield return MetadataSource.Tvdb;
        }

        if (!configuration.EnableFanartTv)
        {
            yield return MetadataSource.FanartTv;
        }

        if (!configuration.EnableAniList)
        {
            yield return MetadataSource.AniList;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jump Start could not delete the cached responses of a turned-off provider")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);

    private void OnConfigurationChanged(object? sender, BasePluginConfiguration configuration)
        => _ = PurgeSafelyAsync(CancellationToken.None);

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The cache is disposable; a failed purge must never stop the server or a settings save.")]
    private async Task PurgeSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await PurgeDisabledProvidersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogPurgeFailed(_logger, ex);
        }
    }
}
