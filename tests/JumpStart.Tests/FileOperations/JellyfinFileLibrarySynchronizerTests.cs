using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JumpStart.Tests.FileOperations;

public sealed class JellyfinFileLibrarySynchronizerTests
{
    [Fact]
    public async Task Synchronizer_ReportsFilePathsRefreshesDestinationAndReattachesUserData()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source", "Arrival.mkv");
        var destination = temp.Combine("destination", "Arrival.mkv");
        var item = new Movie { Path = destination };
        var beginning = new List<string>();
        var complete = new List<string>();
        BaseItem? reattached = null;

        var monitor = DispatchProxy.Create<ILibraryMonitor, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)monitor).Handler = (method, args) =>
        {
            if (method.Name == nameof(ILibraryMonitor.ReportFileSystemChangeBeginning))
            {
                beginning.Add((string)args[0]!);
            }
            else if (method.Name == nameof(ILibraryMonitor.ReportFileSystemChangeComplete))
            {
                Assert.Equal(true, args[1]);
                complete.Add((string)args[0]!);
            }

            return null;
        };

        var library = DispatchProxy.Create<ILibraryManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)library).Handler = (method, args) => method.Name switch
        {
            nameof(ILibraryManager.FindByPath) => item,
            nameof(ILibraryManager.ReattachUserDataAsync) => CaptureReattach(args, value => reattached = value),
            _ => DefaultValue(method.ReturnType),
        };

        var synchronizer = new JellyfinFileLibrarySynchronizer(monitor, library, NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, source, destination) };

        Assert.True(synchronizer.ReportChangeBeginning(steps));
        var result = await synchronizer.ReportChangeCompleteAsync(steps, destination, TestContext.Current.CancellationToken);

        Assert.True(result);
        Assert.Equal(new[] { source, destination }, beginning);
        Assert.Equal(beginning, complete);
        Assert.Same(item, reattached);
    }

    [Fact]
    public async Task Synchronizer_WhenUserDataReattachmentFails_LeavesSyncPendingWithoutRetryingTheWrite()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source", "Arrival.mkv");
        var destination = temp.Combine("destination", "Arrival.mkv");
        var item = new Movie { Path = destination };
        var monitor = DispatchProxy.Create<ILibraryMonitor, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)monitor).Handler = (_, _) => null;
        var library = DispatchProxy.Create<ILibraryManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)library).Handler = (method, _) => method.Name switch
        {
            nameof(ILibraryManager.FindByPath) => item,
            nameof(ILibraryManager.ReattachUserDataAsync) => Task.FromException(new InvalidOperationException("Injected reattachment error.")),
            _ => DefaultValue(method.ReturnType),
        };
        var synchronizer = new JellyfinFileLibrarySynchronizer(monitor, library, NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, source, destination) };

        var result = await synchronizer.ReportChangeCompleteAsync(steps, destination, TestContext.Current.CancellationToken);

        Assert.False(result);
    }

    private static Task CaptureReattach(object?[] args, Action<BaseItem?> capture)
    {
        capture(args[0] as BaseItem);
        return Task.CompletedTask;
    }

    private static object? DefaultValue(Type type)
        => type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);

    public class JellyfinServiceProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object?>? Handler { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => Handler?.Invoke(targetMethod ?? throw new ArgumentNullException(nameof(targetMethod)), args ?? [])
                ?? DefaultValue(targetMethod?.ReturnType ?? typeof(void));
    }
}
