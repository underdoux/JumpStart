using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Health;
using JumpStart.Providers.AniList;
using JumpStart.Providers.FanartTv;
using JumpStart.Providers.Http;
using JumpStart.Providers.Omdb;
using JumpStart.Providers.Tmdb;
using JumpStart.Providers.Trakt;
using JumpStart.Providers.Tvdb;
using JumpStart.Tests.TestSupport;

namespace JumpStart.Tests.Providers;

/// <summary>Real adapters and HTTP client over a fake network.</summary>
internal sealed class ProviderTestHost : IDisposable
{
    public const string TmdbKey = "0123456789abcdef0123456789abcdef";
    public const string OmdbKey = "omdbSECRET42";
    public const string TraktKey = "traktCLIENTsecret0123456789";
    public const string FanartKey = "fanartPROJECTkey0123456789";
    public const string TvdbKey = "tvdbPROJECTkey-0123456789";
    public const string TvdbPin = "PIN98765";

    public ProviderTestHost(params (SecretKind Kind, string Value)[] secrets)
    {
        Secrets = new FakeSecretStore(secrets.Length > 0 ? secrets : [(SecretKind.TmdbApiKey, TmdbKey), (SecretKind.OmdbApiKey, OmdbKey), (SecretKind.TraktClientId, TraktKey), (SecretKind.FanartTvApiKey, FanartKey), (SecretKind.TvdbApiKey, TvdbKey), (SecretKind.TvdbSubscriberPin, TvdbPin)]);
        Health = new ProviderHealthMonitor(TimeProvider.System);
        var factory = new FakeHttpClientFactory(Handler, new Dictionary<string, Uri>
        {
            [ProviderHttpClient.ClientName(MetadataSource.Tmdb)] = TmdbAdapter.BaseAddress,
            [ProviderHttpClient.ClientName(MetadataSource.Omdb)] = OmdbAdapter.BaseAddress,
            [ProviderHttpClient.ClientName(MetadataSource.Trakt)] = TraktAdapter.BaseAddress,
            [ProviderHttpClient.ClientName(MetadataSource.AniList)] = AniListAdapter.BaseAddress,
            [ProviderHttpClient.ClientName(MetadataSource.FanartTv)] = FanartTvAdapter.BaseAddress,
            [ProviderHttpClient.ClientName(MetadataSource.Tvdb)] = TvdbAdapter.BaseAddress,
        });
        Http = new ProviderHttpClient(factory, Cache, Health, Configuration, TimeProvider.System, Logger) { RetryBaseDelay = TimeSpan.Zero };
        Tmdb = new TmdbAdapter(Http, Secrets, Configuration);
        Omdb = new OmdbAdapter(Http, Secrets, Configuration, Health, TimeProvider.System);
        Trakt = new TraktAdapter(Http, Secrets, Configuration, Health);
        AniList = new AniListAdapter(Http, Configuration);
        FanartTv = new FanartTvAdapter(Http, Secrets, Configuration, Health);
        Tvdb = new TvdbAdapter(Http, Secrets, Configuration, Health, Time);
    }

    public FakeHttpHandler Handler { get; } = new();

    public InMemoryProviderCache Cache { get; } = new();

    public FakeConfigurationAccessor Configuration { get; } = new();

    public CapturingLogger<ProviderHttpClient> Logger { get; } = new();

    public FakeSecretStore Secrets { get; }

    public ProviderHealthMonitor Health { get; }

    public ProviderHttpClient Http { get; }

    public TmdbAdapter Tmdb { get; }

    public OmdbAdapter Omdb { get; }

    public TraktAdapter Trakt { get; }

    public AniListAdapter AniList { get; }

    public FanartTvAdapter FanartTv { get; }

    public TvdbAdapter Tvdb { get; }

    public FakeTime Time { get; } = new();

    public void Dispose()
    {
        Http.Dispose();
        Handler.Dispose();
    }
}
