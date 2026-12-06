using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// Which provider supplied a merged field.
/// </summary>
/// <param name="Field">The field.</param>
/// <param name="Source">The provider.</param>
/// <param name="ValueHash">SHA-256 of the value, to detect later changes without storing the text.</param>
public sealed record FieldProvenance(MetadataFieldKey Field, MetadataSource Source, string ValueHash);
