using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace JumpStart.Storage;

/// <summary>
/// Stores credentials in a JSON file next to the database, readable only by the Jellyfin user on Unix.
/// Values are plain text at rest: Jellyfin offers no secret store. This class keeps them out of the
/// plugin configuration (which Jellyfin sends to the browser), out of logs and out of API responses.
/// </summary>
public sealed partial class FileSecretStore : ISecretStore, IDisposable
{
    /// <summary>Maximum accepted secret length.</summary>
    public const int MaxSecretLength = 512;

    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Lock _loadLock = new();
    private Dictionary<string, string>? _secrets;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileSecretStore"/> class.
    /// </summary>
    /// <param name="paths">Jump Start data paths.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="timeProvider">Clock.</param>
    public FileSecretStore(JumpStartPaths paths, ILogger<FileSecretStore> logger, TimeProvider timeProvider)
        : this(paths?.SecretsPath ?? throw new ArgumentNullException(nameof(paths)), (ILogger)logger, timeProvider)
    {
    }

    internal FileSecretStore(string path, ILogger logger, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _path = Path.GetFullPath(path);
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<SecretKind, bool> GetStatus()
    {
        var secrets = Load();
        return Enum.GetValues<SecretKind>().ToDictionary(k => k, k => secrets.ContainsKey(k.ToString()));
    }

    /// <inheritdoc />
    public string? GetSecret(SecretKind kind)
        => Load().TryGetValue(kind.ToString(), out var value) ? value : null;

    /// <inheritdoc />
    public async Task SetSecretAsync(SecretKind kind, string value, CancellationToken cancellationToken)
    {
        EnsureDefined(kind);
        var normalized = Validate(value);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var updated = new Dictionary<string, string>(Load(), StringComparer.Ordinal) { [kind.ToString()] = normalized };
            await PersistAsync(updated, cancellationToken).ConfigureAwait(false);
            LogSecretChanged(_logger, kind, "stored");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> RemoveSecretAsync(SecretKind kind, CancellationToken cancellationToken)
    {
        EnsureDefined(kind);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var updated = new Dictionary<string, string>(Load(), StringComparer.Ordinal);
            if (!updated.Remove(kind.ToString()))
            {
                return false;
            }

            await PersistAsync(updated, cancellationToken).ConfigureAwait(false);
            LogSecretChanged(_logger, kind, "removed");
            return true;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _writeLock.Dispose();

    /// <summary>
    /// Describes what is wrong with a secret value, without repeating the value.
    /// </summary>
    /// <param name="value">The raw value.</param>
    /// <returns>A user-safe reason, or null when the value can be stored.</returns>
    internal static string? Problem(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return "The value is empty.";
        }

        if (trimmed.Length > MaxSecretLength)
        {
            return string.Create(CultureInfo.InvariantCulture, $"The value is longer than {MaxSecretLength} characters.");
        }

        return trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? "The value contains whitespace or control characters."
            : null;
    }

    /// <summary>
    /// Trims and validates a secret value. The value itself never appears in the exception message.
    /// </summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The trimmed value.</returns>
    internal static string Validate(string? value)
    {
        var problem = Problem(value);
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(value));
        }

        return value?.Trim() ?? string.Empty;
    }

    private static void EnsureDefined(SecretKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unknown secret kind.");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Jump Start credential {Kind} {Action}")]
    private static partial void LogSecretChanged(ILogger logger, SecretKind kind, string action);

    [LoggerMessage(Level = LogLevel.Error, Message = "Jump Start secrets file was unreadable and has been moved to {Path}; credentials must be entered again")]
    private static partial void LogCorrupt(ILogger logger, string path);

    private Dictionary<string, string> Load()
    {
        lock (_loadLock)
        {
            if (_secrets is not null)
            {
                return _secrets;
            }

            if (!File.Exists(_path))
            {
                _secrets = new Dictionary<string, string>(StringComparer.Ordinal);
                return _secrets;
            }

            try
            {
                var document = JsonSerializer.Deserialize<SecretsDocument>(File.ReadAllText(_path));
                _secrets = new Dictionary<string, string>(document?.Secrets ?? [], StringComparer.Ordinal);
            }
            catch (JsonException)
            {
                var quarantineBase = _path + ".corrupt-" + _timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                var quarantine = quarantineBase;
                for (var i = 1; File.Exists(quarantine); i++)
                {
                    quarantine = $"{quarantineBase}.{i}";
                }

                File.Move(_path, quarantine, overwrite: false);
                LogCorrupt(_logger, quarantine);
                _secrets = new Dictionary<string, string>(StringComparer.Ordinal);
            }

            return _secrets;
        }
    }

    private async Task PersistAsync(Dictionary<string, string> secrets, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tempPath = $"{_path}.tmp-{Guid.NewGuid():N}";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerReadWrite;
        }

        try
        {
            var stream = new FileStream(tempPath, options);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, new SecretsDocument { Version = 1, Secrets = secrets }, _jsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA1849 // No async API exists for flushing to the physical disk (fsync).
                stream.Flush(flushToDisk: true);
#pragma warning restore CA1849
            }

            // Jump Start's own file, replaced atomically. Not user media.
            File.Move(tempPath, _path, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_path, OwnerReadWrite);
            }
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }

        lock (_loadLock)
        {
            _secrets = secrets;
        }
    }

    private sealed class SecretsDocument
    {
        public int Version { get; set; }

        public Dictionary<string, string> Secrets { get; set; } = [];
    }
}
