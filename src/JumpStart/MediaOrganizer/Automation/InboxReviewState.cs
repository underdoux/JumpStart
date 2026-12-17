using System;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// The newest plan that automatic mode prepared for the inbox. It waits for a person to approve its items.
/// </summary>
/// <param name="PlanId">The plan's identifier in the plan registry.</param>
/// <param name="PreparedAt">When the plan was made.</param>
/// <param name="NewFiles">How many finished downloads led to this plan.</param>
/// <param name="ReadyCount">Items that can be moved once a person approves them.</param>
/// <param name="ReviewCount">Items that need a closer look before approval.</param>
/// <param name="BlockedCount">Items that cannot be moved as planned.</param>
public sealed record InboxReviewState(Guid PlanId, DateTimeOffset PreparedAt, int NewFiles, int ReadyCount, int ReviewCount, int BlockedCount);
