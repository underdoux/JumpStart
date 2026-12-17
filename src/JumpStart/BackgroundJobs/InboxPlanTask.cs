using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.MediaOrganizer.Automation;
using MediaBrowser.Model.Tasks;

namespace JumpStart.BackgroundJobs;

/// <summary>
/// Jellyfin scheduled task that prepares a plan for the inbox and leaves it on the Organize tab. It never moves a file:
/// every move waits for a person's approval there. It has no schedule until an administrator adds one.
/// </summary>
public sealed class InboxPlanTask : IScheduledTask
{
    private readonly InboxReviewService _review;

    /// <summary>
    /// Initializes a new instance of the <see cref="InboxPlanTask"/> class.
    /// </summary>
    /// <param name="review">The service that prepares inbox plans for approval.</param>
    public InboxPlanTask(InboxReviewService review)
    {
        _review = review ?? throw new ArgumentNullException(nameof(review));
    }

    /// <inheritdoc />
    public string Name => "Plan the inbox";

    /// <inheritdoc />
    public string Key => "JumpStartInboxPlan";

    /// <inheritdoc />
    public string Description => "Prepares a plan for the files in Jump Start's inbox and shows it on the Organize tab. Nothing is moved until you approve it there.";

    /// <inheritdoc />
    public string Category => "Jump Start";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);

        // A failure throws, which is how Jellyfin shows a failed run on its Scheduled Tasks page.
        await _review.PrepareNowAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}
