using System;
using JumpStart.Core.Enums;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Summary of the newest plan prepared for items Jellyfin added to one library root.
/// </summary>
/// <param name="RootKind">The library root the items are in.</param>
/// <param name="PlanId">The plan's id in the plan registry.</param>
/// <param name="PreparedAt">When the plan was prepared.</param>
/// <param name="NewItems">How many added items the plan covers.</param>
/// <param name="ReadyCount">Items ready to move once approved.</param>
/// <param name="ReviewCount">Items that need a closer look before approval.</param>
/// <param name="BlockedCount">Items that cannot move.</param>
public sealed record LibraryReviewState(
    OrganizerRootKind RootKind,
    Guid PlanId,
    DateTimeOffset PreparedAt,
    int NewItems,
    int ReadyCount,
    int ReviewCount,
    int BlockedCount);
