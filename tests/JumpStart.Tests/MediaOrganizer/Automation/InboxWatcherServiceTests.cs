using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Configuration;
using JumpStart.MediaOrganizer.Automation;
using JumpStart.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.MediaOrganizer.Automation;

public sealed class InboxWatcherServiceTests
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task FinishedDownloadIsHandedOnOnlyAfterItsMarkerGoes()
    {
        using var temp = new TempDirectory();
        var configuration = Fast(temp.Path);
        var (service, handler) = Create(configuration);
        var ct = TestContext.Current.CancellationToken;
        await service.StartAsync(ct);
        try
        {
            await WaitUntil(() => service.ActiveRoot is not null, ct);
            var movie = temp.Combine("Movie.2020.mkv");
            var marker = movie + ".part";
            await File.WriteAllBytesAsync(marker, [1], ct);
            await File.WriteAllBytesAsync(movie, new byte[64], ct);

            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            Assert.Empty(handler.Paths);

            File.Delete(marker);
            await WaitUntil(() => !handler.Paths.IsEmpty, ct);

            Assert.Equal(Path.GetFullPath(movie), Assert.Single(handler.Paths));
            Assert.True(File.Exists(movie));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            service.Dispose();
        }
    }

    [Fact]
    public async Task ExistingFileIsFoundByTheFirstScan()
    {
        using var temp = new TempDirectory();
        var movie = temp.Combine("Sub", "Heat.1995.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(movie)!);
        await File.WriteAllBytesAsync(movie, new byte[64], TestContext.Current.CancellationToken);
        var (service, handler) = Create(Fast(temp.Path));
        await service.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await WaitUntil(() => !handler.Paths.IsEmpty, TestContext.Current.CancellationToken);

            Assert.Equal(Path.GetFullPath(movie), handler.Paths.Single());
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            service.Dispose();
        }
    }

    [Fact]
    public async Task NothingIsWatchedWhileAutomaticOrganizationIsOff()
    {
        using var temp = new TempDirectory();
        await File.WriteAllBytesAsync(temp.Combine("Heat.1995.mkv"), new byte[64], TestContext.Current.CancellationToken);
        var configuration = Fast(temp.Path);
        configuration.EnableAutomaticOrganization = false;
        var (service, handler) = Create(configuration);
        await service.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Null(service.ActiveRoot);
            Assert.Empty(handler.Paths);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            service.Dispose();
        }
    }

    private static PluginConfiguration Fast(string inbox) => new()
    {
        EnableAutomaticOrganization = true,
        InboxRootPath = inbox,
        FileStabilityChecks = 1,
        FileStabilityIntervalSeconds = 0,
        FileSettleDelaySeconds = 0,
        MinimumVideoSizeMegabytes = 0,
    };

    private static (InboxWatcherService Service, InboxPipelineTests.RecordingHandler Handler) Create(PluginConfiguration configuration)
    {
        var accessor = new FakeConfigurationAccessor(configuration);
        var handler = new InboxPipelineTests.RecordingHandler();
        var monitor = new FileStabilityMonitor(accessor, new FileSystemFileProbe(), TimeProvider.System);
        var pipeline = new InboxPipeline(monitor, handler, TimeProvider.System);
        var service = new InboxWatcherService(accessor, new InboxWorkChannel(), pipeline, TimeProvider.System, NullLogger<InboxWatcherService>.Instance);
        return (service, handler);
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + _wait;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the inbox watcher.");
            await Task.Delay(100, cancellationToken);
        }
    }
}
