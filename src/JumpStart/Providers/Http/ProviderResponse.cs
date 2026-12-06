namespace JumpStart.Providers.Http;

/// <summary>
/// A provider response that was not a transient failure.
/// </summary>
/// <param name="StatusCode">HTTP status code.</param>
/// <param name="Body">Response body.</param>
/// <param name="FromCache">Whether it was served from the cache.</param>
internal sealed record ProviderResponse(int StatusCode, string Body, bool FromCache)
{
    /// <summary>Gets a value indicating whether the status is 200 OK.</summary>
    public bool IsSuccess => StatusCode == 200;
}
