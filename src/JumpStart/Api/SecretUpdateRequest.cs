namespace JumpStart.Api;

/// <summary>
/// Body of a request that stores a credential.
/// </summary>
public sealed class SecretUpdateRequest
{
    /// <summary>Gets or sets the credential value.</summary>
    public string? Value { get; set; }
}
