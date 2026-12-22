using System;
using System.Net.Http.Headers;
using JumpStart.Aggregation;
using JumpStart.Api;
using JumpStart.BackgroundJobs;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.FileOperations;
using JumpStart.Health;
using JumpStart.Jellyfin;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.MediaOrganizer.Planning;
using JumpStart.Providers.AniList;
using JumpStart.Providers.FanartTv;
using JumpStart.Providers.Http;
using JumpStart.Providers.ImdbDataset;
using JumpStart.Providers.Omdb;
using JumpStart.Providers.Tmdb;
using JumpStart.Providers.Trakt;
using JumpStart.Providers.Tvdb;
using JumpStart.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JumpStart;

/// <summary>
/// Registers Jump Start services with Jellyfin's dependency injection container.
/// Jellyfin discovers and creates the metadata and image providers itself.
/// </summary>
public class ServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        ArgumentNullException.ThrowIfNull(serviceCollection);

        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton(sp => JumpStartPaths.FromApplicationPaths(sp.GetRequiredService<IApplicationPaths>()));
        serviceCollection.AddSingleton<IPluginConfigurationAccessor, PluginConfigurationAccessor>();
        serviceCollection.AddSingleton<PluginHealth>();
        serviceCollection.AddSingleton<ProviderHealthMonitor>();
        serviceCollection.AddSingleton<IJumpStartDatabase, JumpStartDatabase>();
        serviceCollection.AddSingleton<OperationRecoveryService>();
        serviceCollection.AddSingleton<ISecretStore, FileSecretStore>();
        serviceCollection.AddSingleton<SqliteProviderCache>();
        serviceCollection.AddSingleton<IProviderCache>(services => services.GetRequiredService<SqliteProviderCache>());
        serviceCollection.AddSingleton<IEnrichmentStore, SqliteEnrichmentStore>();
        serviceCollection.AddHostedService<StartupService>();
        serviceCollection.AddHostedService<LibrarySynchronizationRecoveryService>();
        serviceCollection.AddHostedService<ProviderCachePurgeService>();

        AddHttpClients(serviceCollection);
        serviceCollection.AddSingleton<ProviderHttpClient>();
        serviceCollection.AddSingleton<ArtworkDownloader>();
        serviceCollection.AddSingleton<IMissingArtworkRefresher, JellyfinMissingArtworkRefresher>();

        serviceCollection.AddSingleton<TmdbAdapter>();
        serviceCollection.AddSingleton<OmdbAdapter>();
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<TmdbAdapter>());
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<OmdbAdapter>());
        serviceCollection.AddSingleton<IRatingSourceAdapter>(sp => sp.GetRequiredService<OmdbAdapter>());
        serviceCollection.AddSingleton<TraktAdapter>();
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<TraktAdapter>());
        serviceCollection.AddSingleton<IRatingSourceAdapter>(sp => sp.GetRequiredService<TraktAdapter>());
        serviceCollection.AddSingleton<TvdbAdapter>();
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<TvdbAdapter>());
        serviceCollection.AddSingleton<FanartTvAdapter>();
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<FanartTvAdapter>());
        serviceCollection.AddSingleton<AniListAdapter>();
        serviceCollection.AddSingleton<IMetadataSourceAdapter>(sp => sp.GetRequiredService<AniListAdapter>());
        serviceCollection.AddSingleton<IRatingSourceAdapter>(sp => sp.GetRequiredService<AniListAdapter>());
        serviceCollection.AddSingleton<IImdbRatingStore, SqliteImdbRatingStore>();
        serviceCollection.AddSingleton<IImdbDatasetImporter, ImdbDatasetImporter>();
        serviceCollection.AddSingleton<IRatingSourceAdapter, ImdbDatasetRatingAdapter>();

        serviceCollection.AddSingleton<IEnrichmentSettingsSource, EnrichmentSettingsSource>();
        serviceCollection.AddSingleton<IMediaLengthReader, JellyfinMediaLengthReader>();
        serviceCollection.AddSingleton<IMetadataEnricher, MetadataAggregationEngine>();
        serviceCollection.AddSingleton<OrganizationPlanner>();
        serviceCollection.AddSingleton<IFileProbe, FileSystemFileProbe>();
        serviceCollection.AddSingleton<FileStabilityMonitor>();
        serviceCollection.AddSingleton<InboxWorkChannel>();
        serviceCollection.AddSingleton<InboxReviewService>();
        serviceCollection.AddSingleton<IStableFileHandler>(services => services.GetRequiredService<InboxReviewService>());
        serviceCollection.AddHostedService(services => services.GetRequiredService<InboxReviewService>());
        serviceCollection.AddSingleton<InboxPipeline>();
        serviceCollection.AddHostedService<InboxWatcherService>();
        serviceCollection.AddSingleton<IPlanStore, SqlitePlanStore>();
        serviceCollection.AddSingleton(services => new PlanRegistry(services.GetRequiredService<IPlanStore>()));
        serviceCollection.AddSingleton<LibraryReviewService>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<LibraryReviewService>());
        serviceCollection.AddHostedService<LibraryItemAddedListener>();
        serviceCollection.AddSingleton<IOperationJournal, SqliteOperationJournal>();
        serviceCollection.AddSingleton<IFileOperationGateway, PhysicalFileOperationGateway>();
        serviceCollection.AddSingleton<IFileLibrarySynchronizer, JellyfinFileLibrarySynchronizer>();
        serviceCollection.AddSingleton<SafeFileOperationService>();
        serviceCollection.AddSingleton<OrganizationController>();
    }

    private static void AddHttpClients(IServiceCollection services)
    {
        var version = typeof(ServiceRegistrator).Assembly.GetName().Version?.ToString(3) ?? "0";
        var userAgent = new ProductInfoHeaderValue("JumpStart", version);
        var comment = new ProductInfoHeaderValue("(+https://github.com/underdoux/JumpStart)");

        void Configure(string name, Uri? baseAddress)
        {
            var builder = services.AddHttpClient(name, client =>
            {
                client.BaseAddress = baseAddress;
                client.Timeout = TimeSpan.FromSeconds(60);
                client.DefaultRequestHeaders.UserAgent.Add(userAgent);
                client.DefaultRequestHeaders.UserAgent.Add(comment);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });

            // Default HttpClient logging writes request URLs; OMDb and TMDB v3 keys travel in the query string.
            builder.RemoveAllLoggers();
        }

        Configure(ProviderHttpClient.ClientName(MetadataSource.Tmdb), TmdbAdapter.BaseAddress);
        Configure(ProviderHttpClient.ClientName(MetadataSource.Omdb), OmdbAdapter.BaseAddress);
        Configure(ProviderHttpClient.ClientName(MetadataSource.Trakt), TraktAdapter.BaseAddress);
        Configure(ProviderHttpClient.ClientName(MetadataSource.AniList), AniListAdapter.BaseAddress);
        Configure(ProviderHttpClient.ClientName(MetadataSource.FanartTv), FanartTvAdapter.BaseAddress);
        Configure(ProviderHttpClient.ClientName(MetadataSource.Tvdb), TvdbAdapter.BaseAddress);
        Configure(ArtworkDownloader.ClientName, null);

        services.AddHttpClient(ImdbDatasetImporter.ClientName, client =>
        {
            client.BaseAddress = ImdbDatasetImporter.BaseAddress;
            client.Timeout = TimeSpan.FromMinutes(5);
            client.DefaultRequestHeaders.UserAgent.Add(userAgent);
            client.DefaultRequestHeaders.UserAgent.Add(comment);
        }).RemoveAllLoggers();
    }
}
