namespace JumpStart.Core.Enums;

/// <summary>
/// Confidence bands for a media identification result.
/// </summary>
public enum ConfidenceLevel
{
    /// <summary>Below 60: never acted on automatically; a person must review the match.</summary>
    ManualReviewRequired = 0,

    /// <summary>60–79.</summary>
    Medium = 1,

    /// <summary>80–94.</summary>
    High = 2,

    /// <summary>95–100.</summary>
    Exact = 3,
}
