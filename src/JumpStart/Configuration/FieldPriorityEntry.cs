using JumpStart.Core.Enums;

namespace JumpStart.Configuration;

/// <summary>
/// A user override of the provider order for one field.
/// </summary>
public class FieldPriorityEntry
{
    /// <summary>Gets or sets the field.</summary>
    public MetadataFieldKey Field { get; set; } = MetadataFieldKey.Title;

    /// <summary>Gets or sets comma-separated provider names, most preferred first, such as <c>Tmdb, Omdb</c>.</summary>
    public string Sources { get; set; } = string.Empty;
}
