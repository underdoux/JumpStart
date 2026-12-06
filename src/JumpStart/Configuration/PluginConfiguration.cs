using System;
using System.Collections.Generic;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using MediaBrowser.Model.Plugins;

namespace JumpStart.Configuration;

/// <summary>
/// Jump Start settings, stored by Jellyfin as XML and returned to the dashboard as JSON.
/// Never add credentials here: Jellyfin sends this whole object to the browser.
/// Credentials belong in <see cref="Core.Interfaces.ISecretStore"/>.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Lowest value accepted for <see cref="MinimumConfidence"/> (the bottom of the Medium band).</summary>
    public const int MinimumConfidenceFloor = ConfidenceScore.MediumThreshold;

    /// <summary>Gets or sets a value indicating whether organization can be run from the dashboard.</summary>
    public bool EnableManualOrganization { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new media is detected and planned automatically.</summary>
    public bool EnableAutomaticOrganization { get; set; }

    /// <summary>Gets or sets a value indicating whether approved automatic plans may rename and move files without a person.</summary>
    public bool EnableAutomaticRenameMove { get; set; }

    /// <summary>Gets or sets a value indicating whether operations are only planned, never executed.</summary>
    public bool DryRun { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether every plan item needs explicit approval.</summary>
    public bool RequireApproval { get; set; } = true;

    /// <summary>Gets or sets the minimum identification confidence (60–100) for automatic execution.</summary>
    public int MinimumConfidence { get; set; } = ConfidenceScore.ExactThreshold;

    /// <summary>Gets or sets a value indicating whether existing non-empty metadata is kept unless the user approves a change.</summary>
    public bool PreserveExistingMetadata { get; set; } = true;

    /// <summary>Gets or sets what happens to the source after a verified cross-volume copy.</summary>
    public CrossVolumeSourcePolicy CrossVolumeSourcePolicy { get; set; } = CrossVolumeSourcePolicy.KeepSource;

    /// <summary>Gets or sets how many consecutive unchanged checks a new file needs before it counts as complete (1–20).</summary>
    public int FileStabilityChecks { get; set; } = 3;

    /// <summary>Gets or sets the seconds between stability checks (5–600).</summary>
    public int FileStabilityIntervalSeconds { get; set; } = 20;

    /// <summary>Gets or sets the seconds a file must be unchanged before processing (0–3600).</summary>
    public int FileSettleDelaySeconds { get; set; } = 60;

    /// <summary>Gets or sets the minimum video size in megabytes for automatic processing (0–102400).</summary>
    public int MinimumVideoSizeMegabytes { get; set; } = 50;

    /// <summary>Gets or sets the maximum concurrent file operations (1–8).</summary>
    public int MaxConcurrentFileOperations { get; set; } = 2;

    /// <summary>Gets or sets the maximum concurrent provider requests (1–16).</summary>
    public int MaxConcurrentProviderRequests { get; set; } = 4;

    /// <summary>
    /// Clamps every numeric setting into its allowed range and resets unknown enum values.
    /// </summary>
    /// <returns>A description of each value that was changed; empty if all values were valid.</returns>
    public IReadOnlyList<string> Normalize()
    {
        var changes = new List<string>();

        MinimumConfidence = Clamp(nameof(MinimumConfidence), MinimumConfidence, MinimumConfidenceFloor, 100, changes);
        FileStabilityChecks = Clamp(nameof(FileStabilityChecks), FileStabilityChecks, 1, 20, changes);
        FileStabilityIntervalSeconds = Clamp(nameof(FileStabilityIntervalSeconds), FileStabilityIntervalSeconds, 5, 600, changes);
        FileSettleDelaySeconds = Clamp(nameof(FileSettleDelaySeconds), FileSettleDelaySeconds, 0, 3600, changes);
        MinimumVideoSizeMegabytes = Clamp(nameof(MinimumVideoSizeMegabytes), MinimumVideoSizeMegabytes, 0, 102_400, changes);
        MaxConcurrentFileOperations = Clamp(nameof(MaxConcurrentFileOperations), MaxConcurrentFileOperations, 1, 8, changes);
        MaxConcurrentProviderRequests = Clamp(nameof(MaxConcurrentProviderRequests), MaxConcurrentProviderRequests, 1, 16, changes);

        if (!Enum.IsDefined(CrossVolumeSourcePolicy))
        {
            changes.Add($"{nameof(CrossVolumeSourcePolicy)}: unknown value reset to {CrossVolumeSourcePolicy.KeepSource}");
            CrossVolumeSourcePolicy = CrossVolumeSourcePolicy.KeepSource;
        }

        return changes;
    }

    private static int Clamp(string name, int value, int min, int max, List<string> changes)
    {
        var clamped = Math.Clamp(value, min, max);
        if (clamped != value)
        {
            changes.Add($"{name}: {value} is outside {min}–{max}; set to {clamped}");
        }

        return clamped;
    }
}
