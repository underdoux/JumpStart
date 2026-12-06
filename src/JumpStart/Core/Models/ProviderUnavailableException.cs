using System;

namespace JumpStart.Core.Models;

/// <summary>
/// A provider refused or could not serve a request. The message never contains credentials or request URLs.
/// </summary>
public sealed class ProviderUnavailableException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ProviderUnavailableException"/> class.</summary>
    public ProviderUnavailableException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ProviderUnavailableException"/> class.</summary>
    /// <param name="message">A message safe to show to administrators.</param>
    public ProviderUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ProviderUnavailableException"/> class.</summary>
    /// <param name="message">A message safe to show to administrators.</param>
    /// <param name="innerException">The cause.</param>
    public ProviderUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Gets a value indicating whether retrying soon is pointless (bad credentials, quota exhausted).</summary>
    public bool IsPermanent { get; init; }
}
