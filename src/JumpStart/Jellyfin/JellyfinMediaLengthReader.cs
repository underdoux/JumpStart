using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Interfaces;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Reads a video's playing time with Jellyfin's own media prober (ffprobe). The file is only read.
/// </summary>
public sealed partial class JellyfinMediaLengthReader : IMediaLengthReader
{
    private readonly IMediaEncoder _mediaEncoder;
    private readonly ILogger<JellyfinMediaLengthReader> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyfinMediaLengthReader"/> class.
    /// </summary>
    /// <param name="mediaEncoder">Jellyfin's media encoder.</param>
    /// <param name="logger">Logger.</param>
    public JellyfinMediaLengthReader(IMediaEncoder mediaEncoder, ILogger<JellyfinMediaLengthReader> logger)
    {
        _mediaEncoder = mediaEncoder ?? throw new ArgumentNullException(nameof(mediaEncoder));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The playing time only adds a matching signal; a file the prober cannot read must not stop identification.")]
    public async Task<TimeSpan?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = await _mediaEncoder.GetMediaInfo(
                new MediaInfoRequest
                {
                    MediaType = DlnaProfileType.Video,
                    MediaSource = new MediaSourceInfo { Path = path, Protocol = MediaProtocol.File },
                },
                cancellationToken).ConfigureAwait(false);
            return info?.RunTimeTicks is long ticks && ticks > 0 ? TimeSpan.FromTicks(ticks) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogReadFailed(_logger, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Jump Start could not read the playing time of a video; matching goes on without it")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
