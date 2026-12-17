using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using MediaBrowser.Model.Tasks;

namespace JumpStart.BackgroundJobs;

/// <summary>
/// Jellyfin scheduled task that downloads IMDb's ratings file once a day. It does nothing while the setting is off,
/// and nothing when the stored file is less than a day old.
/// </summary>
public sealed class ImdbDatasetTask : IScheduledTask
{
    private readonly IImdbDatasetImporter _importer;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImdbDatasetTask"/> class.
    /// </summary>
    /// <param name="importer">The importer.</param>
    public ImdbDatasetTask(IImdbDatasetImporter importer)
    {
        _importer = importer ?? throw new ArgumentNullException(nameof(importer));
    }

    /// <inheritdoc />
    public string Name => "Update IMDb ratings";

    /// <inheritdoc />
    public string Key => "JumpStartImdbDataset";

    /// <inheritdoc />
    public string Description => "Downloads IMDb's official ratings file when Jump Start's \"Use the IMDb ratings file\" setting is on.";

    /// <inheritdoc />
    public string Category => "Jump Start";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var result = await _importer.ImportAsync(force: false, cancellationToken).ConfigureAwait(false);
        progress.Report(100);

        // A thrown exception is how Jellyfin shows a failed run on its Scheduled Tasks page.
        if (result.Status == ImdbImportStatus.Failed)
        {
            throw new InvalidOperationException(result.Message);
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(4).Ticks,
        },
    ];
}
