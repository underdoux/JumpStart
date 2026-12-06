using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Storage;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Storage;

public sealed class FileSecretStoreTests : IDisposable
{
    private const string SampleKey = "abc123SECRETvalue";

    private readonly TempDirectory _temp = new();
    private readonly CapturingLogger<FileSecretStore> _logger = new();

    private string SecretsPath => _temp.Combine("data", "secrets.json");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void GetStatus_EmptyStore_ReportsEveryKindAsNotConfigured()
    {
        using var store = Create();
        var status = store.GetStatus();

        Assert.Equal(Enum.GetValues<SecretKind>().Length, status.Count);
        Assert.All(status.Values, Assert.False);
    }

    [Fact]
    public async Task SetSecret_TrimsPersistsAndReloads()
    {
        using (var store = Create())
        {
            await store.SetSecretAsync(SecretKind.TmdbApiKey, "  " + SampleKey + "\n", TestContext.Current.CancellationToken);
            Assert.True(store.GetStatus()[SecretKind.TmdbApiKey]);
        }

        using var reloaded = Create();
        Assert.Equal(SampleKey, reloaded.GetSecret(SecretKind.TmdbApiKey));
        Assert.False(reloaded.GetStatus()[SecretKind.OmdbApiKey]);
    }

    [Fact]
    public async Task RemoveSecret_RemovesOnlyThatKind()
    {
        using var store = Create();
        await store.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey, TestContext.Current.CancellationToken);
        await store.SetSecretAsync(SecretKind.OmdbApiKey, "omdbkey", TestContext.Current.CancellationToken);

        Assert.True(await store.RemoveSecretAsync(SecretKind.TmdbApiKey, TestContext.Current.CancellationToken));
        Assert.False(await store.RemoveSecretAsync(SecretKind.TmdbApiKey, TestContext.Current.CancellationToken));
        Assert.Null(store.GetSecret(SecretKind.TmdbApiKey));
        Assert.Equal("omdbkey", store.GetSecret(SecretKind.OmdbApiKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("tab\there")]
    [InlineData("ctrl\u0001char")]
    public async Task SetSecret_InvalidValue_IsRejectedWithoutEchoingIt(string value)
    {
        using var store = Create();
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => store.SetSecretAsync(SecretKind.TmdbApiKey, value, TestContext.Current.CancellationToken));

        if (value.Trim().Length > 0)
        {
            Assert.DoesNotContain(value.Trim(), ex.Message, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(SecretsPath));
    }

    [Fact]
    public async Task SetSecret_TooLong_IsRejected()
    {
        using var store = Create();
        await Assert.ThrowsAsync<ArgumentException>(
            () => store.SetSecretAsync(SecretKind.TmdbApiKey, new string('k', FileSecretStore.MaxSecretLength + 1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SetSecret_UndefinedKind_IsRejected()
    {
        using var store = Create();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.SetSecretAsync((SecretKind)99, SampleKey, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Secrets_NeverAppearInLogs()
    {
        using var store = Create();
        await store.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey, TestContext.Current.CancellationToken);
        await store.RemoveSecretAsync(SecretKind.TmdbApiKey, TestContext.Current.CancellationToken);

        Assert.NotEmpty(_logger.Messages);
        Assert.DoesNotContain(_logger.Messages, m => m.Contains(SampleKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SecretsFile_IsOwnerReadWriteOnly_OnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes do not apply on Windows.");
        }

        using var store = Create();
        await store.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey, TestContext.Current.CancellationToken);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SecretsPath));
        }
    }

    [Fact]
    public async Task SetSecret_LeavesNoTemporaryFiles()
    {
        using var store = Create();
        await store.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey, TestContext.Current.CancellationToken);
        await store.SetSecretAsync(SecretKind.TmdbApiKey, SampleKey + "2", TestContext.Current.CancellationToken);

        Assert.Equal(["secrets.json"], Directory.GetFiles(Path.GetDirectoryName(SecretsPath)!).Select(Path.GetFileName));
    }

    [Fact]
    public async Task CorruptFile_IsMovedAsideAndTreatedAsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath)!);
        await File.WriteAllTextAsync(SecretsPath, "{ not json", TestContext.Current.CancellationToken);

        using var store = Create();

        Assert.All(store.GetStatus().Values, Assert.False);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(SecretsPath)!, "secrets.json.corrupt-*"));
    }

    [Fact]
    public async Task CorruptFile_Twice_KeepsBothQuarantinedCopies()
    {
        var folder = Path.GetDirectoryName(SecretsPath)!;
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 2; i++)
        {
            await File.WriteAllTextAsync(SecretsPath, "{ not json " + i, TestContext.Current.CancellationToken);
            using var store = Create();
            Assert.All(store.GetStatus().Values, Assert.False);
        }

        Assert.Equal(2, Directory.GetFiles(folder, "secrets.json.corrupt-*").Length);
    }

    private FileSecretStore Create() => new(SecretsPath, _logger, TimeProvider.System);
}
