using System.Diagnostics.CodeAnalysis;

namespace JumpStart.Core.Enums;

/// <summary>
/// A metadata field merged across providers. Values are persisted by name; never renumber.
/// </summary>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Every merged value belongs to a field; zero is deliberately invalid.")]
public enum MetadataFieldKey
{
    /// <summary>Title.</summary>
    Title = 1,

    /// <summary>Original-language title.</summary>
    OriginalTitle = 2,

    /// <summary>Plot summary.</summary>
    Overview = 3,

    /// <summary>Tagline.</summary>
    Tagline = 4,

    /// <summary>Release or first-air date.</summary>
    PremiereDate = 5,

    /// <summary>Last-air date (series).</summary>
    EndDate = 6,

    /// <summary>Runtime.</summary>
    Runtime = 7,

    /// <summary>Genres.</summary>
    Genres = 8,

    /// <summary>Studios and networks.</summary>
    Studios = 9,

    /// <summary>Production countries.</summary>
    ProductionLocations = 10,

    /// <summary>Certification such as PG-13.</summary>
    OfficialRating = 11,

    /// <summary>Cast and crew.</summary>
    People = 12,

    /// <summary>Keywords.</summary>
    Tags = 13,

    /// <summary>Official website.</summary>
    HomePage = 14,

    /// <summary>Series status (continuing, ended).</summary>
    SeriesStatus = 15,

    /// <summary>Movie collection name.</summary>
    CollectionName = 16,
}
