using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.Storage;

namespace JumpStart.FileOperations;

/// <summary>Executes an explicitly approved plan with write-ahead journaling, collision checks and rollback.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.OrderingRules", "SA1204:Static elements should appear before instance elements", Justification = "Execution paths are grouped before the private validation helpers.")]
public sealed class SafeFileOperationService : IDisposable
{
    private const int BufferSize = 1024 * 1024;
    private readonly IOperationJournal _journal;
    private readonly IPluginConfigurationAccessor _configuration;
    private readonly IFileOperationGateway _fileOperations;
    private readonly SemaphoreSlim _singleWriter = new(1, 1);

    /// <summary>Initializes a new instance of the <see cref="SafeFileOperationService"/> class.</summary>
    /// <param name="journal">The durable operation journal.</param>
    /// <param name="configuration">The current plugin settings.</param>
    public SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration)
        : this(journal, configuration, new PhysicalFileOperationGateway())
    {
    }

    internal SafeFileOperationService(IOperationJournal journal, IPluginConfigurationAccessor configuration, IFileOperationGateway fileOperations)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _fileOperations = fileOperations ?? throw new ArgumentNullException(nameof(fileOperations));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _singleWriter.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Executes a plan item after checking the saved root, dry-run setting, and explicit approval.</summary>
    /// <param name="plan">The read-only plan shown to the user.</param>
    /// <param name="item">The plan item selected for execution.</param>
    /// <param name="approved">Whether a user explicitly approved this item.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The durable final state of the operation.</returns>
    public async Task<OperationExecutionResult> ExecuteAsync(OrganizationPlan plan, PlanItem item, bool approved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(item);
        if (!plan.Items.Contains(item))
        {
            throw new InvalidOperationException("The selected item is not part of the approved plan.");
        }

        if (!approved)
        {
            throw new InvalidOperationException("The file operation has not been explicitly approved.");
        }

        var settings = _configuration.Current;
        if (!settings.EnableManualOrganization)
        {
            throw new InvalidOperationException("Manual organization is disabled.");
        }

        if (settings.DryRun)
        {
            throw new InvalidOperationException("Dry run is enabled; no filesystem changes are allowed.");
        }

        if (item.Status is not (PlanItemStatus.Ready or PlanItemStatus.RequiresReview) || item.Steps.Count == 0)
        {
            throw new InvalidOperationException("Only an actionable plan item can be executed.");
        }

        await _singleWriter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExecuteCoreAsync(plan, item, settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _singleWriter.Release();
        }
    }

    private async Task<OperationExecutionResult> ExecuteCoreAsync(OrganizationPlan plan, PlanItem item, PluginConfiguration settings, CancellationToken cancellationToken)
    {
        var root = ConfiguredRoot(settings, plan.RootKind);
        var canonicalRoot = PathValidator.Canonicalize(root);
        var planRoot = PathValidator.Canonicalize(plan.RootPath);
        if (canonicalRoot is null || planRoot is null || !string.Equals(canonicalRoot, planRoot, PathValidator.Comparison))
        {
            throw new InvalidOperationException("The plan does not belong to the currently configured root.");
        }

        var videoStep = item.Steps.FirstOrDefault(step => step.Kind == PlanStepKind.MoveFile);
        if (videoStep is null
            || item.DestinationPath is null
            || !string.Equals(videoStep.SourcePath, item.SourcePath, PathValidator.Comparison)
            || !string.Equals(videoStep.DestinationPath, item.DestinationPath, PathValidator.Comparison))
        {
            throw new InvalidOperationException("The approved item does not match its first planned file move.");
        }

        ValidateSteps(canonicalRoot, item.Steps);
        var operationId = Guid.NewGuid();
        await _journal.BeginAsync(operationId, canonicalRoot, item.Steps, cancellationToken).ConfigureAwait(false);

        var applied = new List<AppliedStep>();
        var activeSequence = -1;
        try
        {
            for (var sequence = 0; sequence < item.Steps.Count; sequence++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                activeSequence = sequence;
                var step = item.Steps[sequence];
                ValidateStep(canonicalRoot, step);
                if (step.Kind == PlanStepKind.CreateDirectory)
                {
                    var missingDirectories = GetMissingDirectories(canonicalRoot, step.DestinationPath);
                    var created = missingDirectories.Count > 0;
                    await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Started, null, null, null, false, false, cancellationToken).ConfigureAwait(false);
                    if (created)
                    {
                        Directory.CreateDirectory(step.DestinationPath);
                        applied.Add(new AppliedStep(sequence, step, false, missingDirectories));
                    }

                    if (!Directory.Exists(step.DestinationPath))
                    {
                        throw new IOException("The requested destination folder was not created.");
                    }

                    await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Done, null, null, null, false, created, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var sourceInfo = new FileInfo(step.SourcePath!);
                if (!sourceInfo.Exists || sourceInfo.LinkTarget is not null)
                {
                    throw new IOException("The source file is missing or is a symbolic link.");
                }

                ValidateSourceSnapshot(step, sourceInfo);

                if (File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath))
                {
                    throw new IOException("The destination became occupied after the preview; nothing was overwritten.");
                }

                var sourceSize = sourceInfo.Length;
                var lastWriteTicks = sourceInfo.LastWriteTimeUtc.Ticks;
                var sourceHash = await HashFileAsync(step.SourcePath!, cancellationToken).ConfigureAwait(false);
                await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Started, sourceSize, lastWriteTicks, sourceHash, false, false, cancellationToken).ConfigureAwait(false);

                var sourceRetained = false;
                try
                {
                    _fileOperations.MoveFile(step.SourcePath!, step.DestinationPath);
                    applied.Add(new AppliedStep(sequence, step, false, []));
                }
                catch (CrossDeviceFileMoveException)
                {
                    if (settings.CrossVolumeSourcePolicy == CrossVolumeSourcePolicy.RemoveSourceAfterVerification)
                    {
                        throw new IOException("Cross-volume source removal is not enabled in this execution build. Choose KeepSource.");
                    }

                    await CopyAcrossVolumeAsync(
                        step.SourcePath!,
                        step.DestinationPath,
                        operationId,
                        sequence,
                        sourceSize,
                        sourceHash,
                        sourceInfo.LastWriteTimeUtc,
                        () => applied.Add(new AppliedStep(sequence, step, true, [])),
                        cancellationToken).ConfigureAwait(false);
                    sourceRetained = true;
                }

                await VerifyFileAsync(step.DestinationPath, sourceSize, sourceHash, cancellationToken).ConfigureAwait(false);
                if (sourceRetained)
                {
                    await VerifyFileAsync(step.SourcePath!, sourceSize, sourceHash, cancellationToken).ConfigureAwait(false);
                }
                else if (File.Exists(step.SourcePath))
                {
                    throw new IOException("The source still exists after a same-volume move.");
                }

                await _journal.UpdateStepAsync(operationId, sequence, OperationStepState.Done, sourceSize, lastWriteTicks, sourceHash, sourceRetained, false, cancellationToken).ConfigureAwait(false);
            }

            await _journal.UpdateOperationAsync(operationId, OperationState.Completed, null, cancellationToken).ConfigureAwait(false);
            return new OperationExecutionResult { OperationId = operationId, State = OperationState.Completed };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or CryptographicException or InvalidOperationException or ArgumentException or NotSupportedException or SecurityException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (activeSequence >= 0)
            {
                try
                {
                    var journaled = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
                    var active = journaled?.Steps[activeSequence];
                    await _journal.UpdateStepAsync(
                        operationId,
                        activeSequence,
                        OperationStepState.Failed,
                        active?.SourceSize,
                        active?.SourceLastWriteTicks,
                        active?.Sha256,
                        active?.SourceRetained ?? false,
                        active?.DirectoryCreated ?? false,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception journalException) when (journalException is IOException or InvalidOperationException)
                {
                    // The journal error is reflected as NeedsAttention below; do not obscure the original failure.
                }
            }

            var rolledBack = await RollBackAppliedAsync(operationId, canonicalRoot, applied).ConfigureAwait(false);
            var finalState = rolledBack ? OperationState.RolledBack : OperationState.NeedsAttention;
            const string safeMessage = "The operation failed. Completed steps were rolled back where the files still matched their journaled fingerprints.";
            await _journal.UpdateOperationAsync(operationId, finalState, safeMessage, CancellationToken.None).ConfigureAwait(false);
            return new OperationExecutionResult { OperationId = operationId, State = finalState, ErrorMessage = safeMessage };
        }
    }

    private async Task<bool> RollBackAppliedAsync(Guid operationId, string root, List<AppliedStep> applied)
    {
        var success = true;
        for (var index = applied.Count - 1; index >= 0; index--)
        {
            var appliedStep = applied[index];
            try
            {
                if (appliedStep.Step.Kind == PlanStepKind.CreateDirectory)
                {
                    foreach (var directory in appliedStep.CreatedDirectories)
                    {
                        if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                        {
                            Directory.Delete(directory);
                        }
                    }
                }
                else
                {
                    var entry = await _journal.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false);
                    var stepRecord = entry?.Steps[appliedStep.Sequence] ?? throw new IOException("The operation journal entry is missing.");
                    ValidateStep(root, appliedStep.Step);
                    if (stepRecord.SourceSize is not long expectedSize || stepRecord.Sha256 is null)
                    {
                        throw new IOException("The operation journal has no fingerprint for rollback.");
                    }

                    await VerifyFileAsync(appliedStep.Step.DestinationPath, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                    if (appliedStep.SourceRetained)
                    {
                        await VerifyFileAsync(appliedStep.Step.SourcePath!, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                        File.Delete(appliedStep.Step.DestinationPath);
                    }
                    else
                    {
                        if (File.Exists(appliedStep.Step.SourcePath) || Directory.Exists(appliedStep.Step.SourcePath))
                        {
                            throw new IOException("The original path is occupied; rollback will not overwrite it.");
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(appliedStep.Step.SourcePath!)!);
                        _fileOperations.MoveFile(appliedStep.Step.DestinationPath, appliedStep.Step.SourcePath!);
                        await VerifyFileAsync(appliedStep.Step.SourcePath!, expectedSize, stepRecord.Sha256, CancellationToken.None).ConfigureAwait(false);
                    }
                }

                await _journal.UpdateStepAsync(operationId, appliedStep.Sequence, OperationStepState.Reverted, null, null, null, appliedStep.SourceRetained, appliedStep.CreatedDirectories.Count > 0, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException)
            {
                success = false;
            }
        }

        return success;
    }

    private async Task CopyAcrossVolumeAsync(string source, string destination, Guid operationId, int sequence, long expectedSize, string expectedHash, DateTime sourceLastWriteUtc, Action destinationPublished, CancellationToken cancellationToken)
    {
        var temporaryPath = destination + ".jumpstart-tmp-" + operationId.ToString("N") + "-" + sequence.ToString(CultureInfo.InvariantCulture);
        if (File.Exists(temporaryPath) || Directory.Exists(temporaryPath))
        {
            throw new IOException("The operation's temporary destination already exists.");
        }

        try
        {
            var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.WriteThrough);
                await using (output.ConfigureAwait(false))
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[BufferSize];
                    while (true)
                    {
                        var count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (count == 0)
                        {
                            break;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                        hash.AppendData(buffer, 0, count);
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA1849 // Flush(true) is required to request an OS-level disk flush for cross-volume staging.
                    output.Flush(flushToDisk: true);
#pragma warning restore CA1849
                    var copiedHash = Convert.ToHexString(hash.GetHashAndReset());
                    if (input.Length != expectedSize || !string.Equals(copiedHash, expectedHash, StringComparison.Ordinal))
                    {
                        throw new CryptographicException("The source changed while it was copied.");
                    }
                }
            }

            await VerifyFileAsync(temporaryPath, expectedSize, expectedHash, cancellationToken).ConfigureAwait(false);
            File.SetLastWriteTimeUtc(temporaryPath, sourceLastWriteUtc);
            _fileOperations.MoveFile(temporaryPath, destination);
            destinationPublished();
            await VerifyFileAsync(destination, expectedSize, expectedHash, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    private static void ValidateSteps(string root, IReadOnlyList<PlanStep> steps)
    {
        if (steps.Count == 0)
        {
            throw new InvalidOperationException("The plan contains no filesystem steps.");
        }

        var destinations = new HashSet<string>(PathValidator.Comparer);
        var sources = new HashSet<string>(PathValidator.Comparer);
        var plannedDirectories = new HashSet<string>(PathValidator.Comparer);
        foreach (var step in steps)
        {
            ValidateStep(root, step);
            if (!destinations.Add(step.DestinationPath))
            {
                throw new IOException("Two approved steps target the same filesystem path.");
            }

            if (step.Kind == PlanStepKind.CreateDirectory)
            {
                if (File.Exists(step.DestinationPath))
                {
                    throw new IOException("A file already occupies a planned destination folder.");
                }

                plannedDirectories.Add(step.DestinationPath);
                continue;
            }

            var source = step.SourcePath!;
            var sourceInfo = new FileInfo(source);
            if (!sourceInfo.Exists || sourceInfo.LinkTarget is not null)
            {
                throw new IOException("A planned source is missing or is a symbolic link.");
            }

            ValidateSourceSnapshot(step, sourceInfo);

            if (!sources.Add(source))
            {
                throw new IOException("An approved operation cannot move the same source twice.");
            }

            if (string.Equals(source, step.DestinationPath, PathValidator.Comparison))
            {
                throw new IOException("The source is already at the planned destination.");
            }

            if (File.Exists(step.DestinationPath) || Directory.Exists(step.DestinationPath))
            {
                throw new IOException("A planned destination is already occupied.");
            }

            var parent = Path.GetDirectoryName(step.DestinationPath);
            if (parent is null || (!Directory.Exists(parent) && !plannedDirectories.Any(directory => PathValidator.IsBelow(directory, parent) || string.Equals(directory, parent, PathValidator.Comparison))))
            {
                throw new IOException("A destination folder has not been created or planned before its file.");
            }
        }
    }

    private static void ValidateStep(string root, PlanStep step)
    {
        if (PathValidator.CheckInside(root, step.DestinationPath) is string destinationProblem)
        {
            throw new UnauthorizedAccessException("The destination is outside the configured root: " + destinationProblem);
        }

        if (step.Kind is not (PlanStepKind.CreateDirectory or PlanStepKind.MoveFile))
        {
            throw new InvalidOperationException("The plan contains an unsupported filesystem step.");
        }

        if (!string.Equals(PathValidator.Canonicalize(step.DestinationPath), step.DestinationPath, PathValidator.Comparison))
        {
            throw new UnauthorizedAccessException("The destination path is not canonical.");
        }

        if (step.Kind == PlanStepKind.MoveFile)
        {
            if (step.SourcePath is null)
            {
                throw new UnauthorizedAccessException("The plan has no source path.");
            }

            var sourceProblem = PathValidator.CheckInside(root, step.SourcePath);
            if (sourceProblem is not null)
            {
                throw new UnauthorizedAccessException("The source is outside the configured root: " + sourceProblem);
            }

            if (!string.Equals(PathValidator.Canonicalize(step.SourcePath), step.SourcePath, PathValidator.Comparison))
            {
                throw new UnauthorizedAccessException("The source path is not canonical.");
            }
        }
    }

    private static List<string> GetMissingDirectories(string root, string destination)
    {
        var missing = new List<string>();
        var current = destination;
        while (!Directory.Exists(current))
        {
            if (string.Equals(current, root, PathValidator.Comparison) || PathValidator.CheckInside(root, current) is not null)
            {
                throw new UnauthorizedAccessException("The destination directory chain leaves the configured root.");
            }

            if (File.Exists(current))
            {
                throw new IOException("A file occupies a destination directory path.");
            }

            missing.Add(current);
            current = Path.GetDirectoryName(current) ?? throw new IOException("The destination has no parent directory.");
        }

        return missing;
    }

    private static void ValidateSourceSnapshot(PlanStep step, FileInfo sourceInfo)
    {
        if ((step.ExpectedSourceSize is long expectedSize && sourceInfo.Length != expectedSize)
            || (step.ExpectedSourceLastWriteTicks is long expectedTicks && sourceInfo.LastWriteTimeUtc.Ticks != expectedTicks))
        {
            throw new IOException("A source file changed after the organization preview was created.");
        }
    }

    private static async Task VerifyFileAsync(string path, long expectedSize, string expectedHash, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != expectedSize)
        {
            throw new IOException("The destination file failed size verification.");
        }

        var actual = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actual, expectedHash, StringComparison.Ordinal))
        {
            throw new CryptographicException("The destination file failed SHA-256 verification.");
        }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var streamDisposal = stream.ConfigureAwait(false);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static string ConfiguredRoot(PluginConfiguration settings, OrganizerRootKind kind)
        => kind switch
        {
            OrganizerRootKind.Movies => settings.MoviesRootPath,
            OrganizerRootKind.Tv => settings.TvRootPath,
            OrganizerRootKind.Anime => settings.AnimeRootPath,
            OrganizerRootKind.Inbox => settings.InboxRootPath,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private sealed record AppliedStep(int Sequence, PlanStep Step, bool SourceRetained, IReadOnlyList<string> CreatedDirectories);
}
