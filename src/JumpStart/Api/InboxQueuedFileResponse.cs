using System;

namespace JumpStart.Api;

/// <summary>One inbox file that automatic mode is still watching or has not yet planned. Nothing in it has moved.</summary>
public sealed record InboxQueuedFileResponse
{
    /// <summary>Gets the file's full path inside the inbox.</summary>
    public required string Path { get; init; }

    /// <summary>Gets when the file is checked again while it is still arriving, or null for a finished download.</summary>
    public DateTimeOffset? NextCheckAt { get; init; }
}
