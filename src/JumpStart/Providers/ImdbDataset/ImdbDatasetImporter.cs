using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using JumpStart.Core.Models;
using JumpStart.Health;
using Microsoft.Extensions.Logging;

namespace JumpStart.Providers.ImdbDataset;

/// <summary>
/// Downloads IMDb's official non-commercial ratings file at most once a day, when the administrator turned it on,
/// and hands it to <see cref="IImdbRatingStore"/>. A failed download or a damaged file leaves the stored ratings as
/// they are.
/// </summary>
internal sealed partial class ImdbDatasetImporter : IImdbDatasetImporter, IDisposable
{
    /// <summary>The ratings file.</summary>
    public const string FileName = "title.ratings.tsv.gz";

    /// <summary>The name of the HTTP client.</summary>
    public const string ClientName = "JumpStart.ImdbDataset";

    /// <summary>Upper limit on the download (the real file is about 8 MB).</summary>
    public const long MaxDownloadBytes = 64L * 1024 * 1024;

    /// <summary>The address of IMDb's dataset files.</summary>
    public static readonly Uri BaseAddress = new("https://datasets.imdbws.com/");

    /// <summary>How old the stored file must be before a scheduled run downloads a new one.</summary>
    public static readonly TimeSpan RefreshAge = TimeSpan.FromHours(20);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IImdbRatingStore _store;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly ProviderHealthMonitor _health;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ImdbDatasetImporter> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);

    public ImdbDatasetImporter(
        IHttpClientFactory httpClientFactory,
        IImdbRatingStore store,
        IPluginConfigurationAccessor configuration,
        ProviderHealthMonitor health,
        TimeProvider timeProvider,
        ILogger<ImdbDatasetImporter> logger)
    {
        _httpClientFactory = httpClientFactory;
        _store = store;
        _configuration = configuration;
        _health = health;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public bool IsRunning => _running.CurrentCount == 0;

    /// <summary>Gets or sets the fewest titles a complete file can hold; lowered by tests.</summary>
    internal long MinimumTitles { get; set; } = 100_000;

    public async Task<ImdbImportResult> ImportAsync(bool force, CancellationToken cancellationToken)
    {
        if (!_configuration.Current.EnableImdbDataset)
        {
            return new ImdbImportResult(ImdbImportStatus.Disabled, "The IMDb ratings file is turned off. Turn it on in the settings first.", null);
        }

        if (!await _running.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new ImdbImportResult(ImdbImportStatus.AlreadyRunning, "The IMDb ratings file is already being downloaded.", null);
        }

        try
        {
            var state = await _store.GetStateAsync(cancellationToken).ConfigureAwait(false);
            var now = _timeProvider.GetUtcNow();
            if (!force && state is not null && now - state.ImportedAt < RefreshAge)
            {
                return new ImdbImportResult(ImdbImportStatus.UpToDate, "The IMDb ratings are less than a day old.", state);
            }

            LogImportStarted(_logger);
            try
            {
                using var buffer = await DownloadAsync(cancellationToken).ConfigureAwait(false);
                var reader = new ImdbRatingsReader(MinimumTitles);
                var imported = await _store.ReplaceAllAsync(reader.Read(buffer), now, cancellationToken).ConfigureAwait(false);

                _health.ReportSuccess(MetadataSource.ImdbDataset);
                LogImported(_logger, imported.TitleCount, reader.SkippedRows);
                return new ImdbImportResult(ImdbImportStatus.Imported, "The IMDb ratings file was imported.", imported);
            }
            catch (ProviderUnavailableException ex)
            {
                return Failed(ex.Message, state);
            }
            catch (InvalidDataException ex)
            {
                return Failed(ex.Message, state);
            }
            catch (InvalidOperationException ex)
            {
                return Failed(ex.Message, state);
            }
        }
        finally
        {
            _running.Release();
        }
    }

    public void Dispose() => _running.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloading the IMDb ratings file")]
    private static partial void LogImportStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported the IMDb ratings file: {Titles} titles, {Skipped} lines skipped")]
    private static partial void LogImported(ILogger logger, long titles, long skipped);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The IMDb ratings file was not imported: {Reason}")]
    private static partial void LogImportFailed(ILogger logger, string reason);

    private ImdbImportResult Failed(string message, ImdbDatasetState? state)
    {
        var full = message + (state is null ? string.Empty : " The ratings imported earlier are still used.");
        _health.ReportFailure(MetadataSource.ImdbDataset, message);
        LogImportFailed(_logger, message);
        return new ImdbImportResult(ImdbImportStatus.Failed, full, state);
    }

    private async Task<MemoryStream> DownloadAsync(CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(ClientName);
        client.BaseAddress ??= BaseAddress;
        try
        {
            using var response = await client.GetAsync(new Uri(FileName, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ProviderUnavailableException("IMDb answered with HTTP " + (int)response.StatusCode + ", so the ratings file was not downloaded.");
            }

            if (response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                throw new InvalidDataException("The IMDb ratings file is much larger than expected, so it was not downloaded.");
            }

            var buffer = new MemoryStream();
            try
            {
                var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (source.ConfigureAwait(false))
                {
                    var chunk = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        if (buffer.Length + read > MaxDownloadBytes)
                        {
                            throw new InvalidDataException("The IMDb ratings file is much larger than expected, so it was not downloaded.");
                        }

                        await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }

                buffer.Position = 0;
                return buffer;
            }
            catch
            {
                await buffer.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderUnavailableException("IMDb could not be reached (" + ex.HttpRequestError + "), so the ratings file was not downloaded.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderUnavailableException("The download from IMDb took too long, so the ratings file was not downloaded.", ex);
        }
    }
}
