using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;

namespace JumpStart.Tests.TestSupport;

public sealed class FakeConfigurationAccessor : IPluginConfigurationAccessor
{
    public FakeConfigurationAccessor(PluginConfiguration? configuration = null)
    {
        Current = configuration ?? new PluginConfiguration();
    }

    public PluginConfiguration Current { get; }
}

public sealed class FakeSecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<SecretKind, string> _values = new();

    public FakeSecretStore(params (SecretKind Kind, string Value)[] values)
    {
        foreach (var (kind, value) in values)
        {
            _values[kind] = value;
        }
    }

    public IReadOnlyDictionary<SecretKind, bool> GetStatus() => Enum.GetValues<SecretKind>().ToDictionary(k => k, _values.ContainsKey);

    public string? GetSecret(SecretKind kind) => _values.TryGetValue(kind, out var v) ? v : null;

    public Task SetSecretAsync(SecretKind kind, string value, CancellationToken cancellationToken)
    {
        _values[kind] = value;
        return Task.CompletedTask;
    }

    public Task<bool> RemoveSecretAsync(SecretKind kind, CancellationToken cancellationToken) => Task.FromResult(_values.TryRemove(kind, out _));
}

public sealed class InMemoryProviderCache : IProviderCache
{
    public ConcurrentDictionary<string, string> Entries { get; } = new();

    public ConcurrentDictionary<string, TimeSpan> TimesToLive { get; } = new();

    public Task<string?> GetAsync(MetadataSource source, string key, CancellationToken cancellationToken)
        => Task.FromResult(Entries.TryGetValue(source + "|" + key, out var v) ? v : null);

    public Task SetAsync(MetadataSource source, string key, string value, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        Entries[source + "|" + key] = value;
        TimesToLive[source + "|" + key] = timeToLive;
        return Task.CompletedTask;
    }

    public Task RemoveProviderAsync(MetadataSource source, CancellationToken cancellationToken)
    {
        foreach (var key in Entries.Keys)
        {
            if (key.StartsWith(source + "|", StringComparison.Ordinal))
            {
                Entries.TryRemove(key, out _);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class InMemoryEnrichmentStore : IEnrichmentStore
{
    public ConcurrentDictionary<string, StoredEnrichment> Enrichments { get; } = new();

    public ConcurrentQueue<IdentificationOutcome> Identifications { get; } = new();

    public Task SaveEnrichmentAsync(string subjectKey, IReadOnlyList<ProviderRating> ratings, IReadOnlyList<FieldProvenance> provenance, CancellationToken cancellationToken)
    {
        Enrichments[subjectKey] = new StoredEnrichment(ratings, provenance, DateTimeOffset.UnixEpoch);
        return Task.CompletedTask;
    }

    public Task SaveIdentificationAsync(IdentificationOutcome outcome, CancellationToken cancellationToken)
    {
        Identifications.Enqueue(outcome);
        return Task.CompletedTask;
    }

    public Task<StoredEnrichment?> GetEnrichmentAsync(string subjectKey, CancellationToken cancellationToken)
        => Task.FromResult(Enrichments.TryGetValue(subjectKey, out var v) ? v : null);
}

/// <summary>Answers HTTP requests from a list of rules and records every request.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly List<(Func<HttpRequestMessage, bool> Match, Func<HttpRequestMessage, HttpResponseMessage> Respond)> _rules = [];

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public ConcurrentQueue<string> RequestUris { get; } = new();

    public FakeHttpHandler On(string pathContains, HttpStatusCode status, string body)
        => On(r => r.RequestUri!.PathAndQuery.Contains(pathContains, StringComparison.Ordinal), _ => Json(status, body));

    public FakeHttpHandler On(Func<HttpRequestMessage, bool> match, Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _rules.Add((match, respond));
        return this;
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        RequestUris.Enqueue(request.RequestUri!.AbsoluteUri);
        foreach (var (match, respond) in _rules)
        {
            if (match(request))
            {
                return Task.FromResult(respond(request));
            }
        }

        return Task.FromResult(Json(HttpStatusCode.NotFound, "{\"success\":false,\"status_code\":34}"));
    }
}

public sealed class FakeHttpClientFactory : IHttpClientFactory
{
    private readonly HttpMessageHandler _handler;
    private readonly Dictionary<string, Uri> _baseAddresses;

    public FakeHttpClientFactory(HttpMessageHandler handler, Dictionary<string, Uri> baseAddresses)
    {
        _handler = handler;
        _baseAddresses = baseAddresses;
    }

    public HttpClient CreateClient(string name)
        => new(_handler, disposeHandler: false) { BaseAddress = _baseAddresses.GetValueOrDefault(name) };
}

public static class Fixtures
{
    public static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryRoot.Path, "tests", "fixtures", .. parts]));
}
