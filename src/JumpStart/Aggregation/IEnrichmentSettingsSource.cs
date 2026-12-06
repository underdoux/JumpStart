namespace JumpStart.Aggregation;

/// <summary>
/// Supplies the current <see cref="EnrichmentSettings"/>.
/// </summary>
public interface IEnrichmentSettingsSource
{
    /// <summary>Gets the current settings.</summary>
    EnrichmentSettings Current { get; }
}
