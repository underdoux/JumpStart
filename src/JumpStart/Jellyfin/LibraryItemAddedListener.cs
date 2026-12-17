using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.MediaOrganizer.Automation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JumpStart.Jellyfin;

/// <summary>
/// Passes every film or episode Jellyfin adds to <see cref="LibraryReviewService"/>, which plans it for approval
/// when the setting is on. The handler never throws, so a failure here cannot disturb a Jellyfin library scan.
/// </summary>
public sealed partial class LibraryItemAddedListener : IHostedService, IDisposable
{
    private readonly ILibraryManager _libraryManager;
    private readonly LibraryReviewService _review;
    private readonly ILogger<LibraryItemAddedListener> _logger;
    private bool _subscribed;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryItemAddedListener"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    /// <param name="review">The service that plans added items.</param>
    /// <param name="logger">Logger.</param>
    public LibraryItemAddedListener(ILibraryManager libraryManager, LibraryReviewService review, ILogger<LibraryItemAddedListener> logger)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _review = review ?? throw new ArgumentNullException(nameof(review));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Gets the path of a file-backed film or episode, or null for anything else.</summary>
    /// <param name="item">The item Jellyfin added.</param>
    /// <returns>The video's path, or null.</returns>
    public static string? VideoPathOf(BaseItem? item)
    {
        if (item is not Video video || video.IsVirtualItem || video.IsFolder || string.IsNullOrWhiteSpace(video.Path))
        {
            return null;
        }

        return video.Path;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_subscribed)
        {
            _libraryManager.ItemAdded += OnItemAdded;
            _subscribed = true;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Unsubscribe();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => Unsubscribe();

    /// <summary>Handles one added item. Public so tests can call it without raising Jellyfin's event.</summary>
    /// <param name="sender">The event source.</param>
    /// <param name="e">The added item.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception here would surface inside Jellyfin's library scan.")]
    public void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        try
        {
            var path = VideoPathOf(e?.Item);
            if (path is not null)
            {
                _review.Add(path);
            }
        }
        catch (Exception ex)
        {
            LogFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not note an item Jellyfin added to the library")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    private void Unsubscribe()
    {
        if (_subscribed)
        {
            _libraryManager.ItemAdded -= OnItemAdded;
            _subscribed = false;
        }
    }
}
