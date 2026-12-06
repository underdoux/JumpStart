namespace JumpStart.Core.Models;

/// <summary>
/// The outcome of a provider connection test. The message never contains credentials.
/// </summary>
/// <param name="Success">Whether the provider accepted the credentials.</param>
/// <param name="Message">A message safe to show to administrators.</param>
public sealed record ConnectionTestResult(bool Success, string Message);
