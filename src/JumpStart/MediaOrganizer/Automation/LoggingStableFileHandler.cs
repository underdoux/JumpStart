using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace JumpStart.MediaOrganizer.Automation;

/// <summary>
/// Records that a file is ready and does nothing else. Automatic planning and moving are not implemented yet, so a
/// stable file is never touched.
/// </summary>
public sealed partial class LoggingStableFileHandler : IStableFileHandler
{
    private readonly ILogger<LoggingStableFileHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoggingStableFileHandler"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public LoggingStableFileHandler(ILogger<LoggingStableFileHandler> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public Task HandleAsync(string path, CancellationToken cancellationToken)
    {
        LogStable(_logger, path);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Inbox file {Path} has finished arriving; automatic organization is not available yet, so it was left in place")]
    private static partial void LogStable(ILogger logger, string path);
}
