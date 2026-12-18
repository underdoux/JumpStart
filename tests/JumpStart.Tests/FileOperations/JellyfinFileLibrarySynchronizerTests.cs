using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using JumpStart.Core.Enums;
using JumpStart.Core.Models;
using JumpStart.FileOperations;
using JumpStart.Tests.TestSupport;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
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

        var synchronizer = new JellyfinFileLibrarySynchronizer(monitor, library, Users(), UserData(), NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, source, destination) };

        Assert.True(synchronizer.ReportChangeBeginning(steps));
        var result = await synchronizer.ReportChangeCompleteAsync(steps, destination, [], TestContext.Current.CancellationToken);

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
        var synchronizer = new JellyfinFileLibrarySynchronizer(monitor, library, Users(), UserData(), NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, source, destination) };

        var result = await synchronizer.ReportChangeCompleteAsync(steps, destination, [], TestContext.Current.CancellationToken);

        Assert.False(result);
    }

    [Fact]
    public async Task Synchronizer_DoesNotWaitForAFileRestoredOutsideEveryLibrary()
    {
        using var temp = new TempDirectory();
        var inboxFile = temp.Combine("inbox", "Arrival.mkv");
        var libraryFile = temp.Combine("movies", "Arrival (2016)", "Arrival (2016).mkv");
        var lookups = 0;
        var synchronizer = WithLibraries([temp.Combine("movies")], () =>
        {
            lookups++;
            return null;
        });
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, libraryFile, inboxFile) };

        var result = await synchronizer.ReportChangeCompleteAsync(steps, inboxFile, [], TestContext.Current.CancellationToken);

        Assert.True(result);
        Assert.Equal(0, lookups);
    }

    [Fact]
    public async Task Synchronizer_StillLooksForAFileInsideALibrary()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("movies", "Arrival (2016)", "Arrival (2016).mkv");
        var lookups = 0;
        var synchronizer = WithLibraries([temp.Combine("tv"), temp.Combine("movies")], () =>
        {
            lookups++;
            return new Movie { Path = destination };
        });
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, temp.Combine("inbox", "Arrival.mkv"), destination) };

        var result = await synchronizer.ReportChangeCompleteAsync(steps, destination, [], TestContext.Current.CancellationToken);

        Assert.True(result);
        Assert.Equal(1, lookups);
    }

    [Fact]
    public async Task Synchronizer_StillLooksOutsideTheLibraries_WhenWatchDataMustBeCarried()
    {
        using var temp = new TempDirectory();
        var inboxFile = temp.Combine("inbox", "Arrival.mkv");
        var lookups = 0;
        var synchronizer = WithLibraries([temp.Combine("movies")], () =>
        {
            lookups++;
            return new Movie { Path = inboxFile };
        });
        var steps = new[] { new PlanStep(PlanStepKind.MoveFile, temp.Combine("movies", "Arrival.mkv"), inboxFile) };
        var watched = new UserDataSnapshot { UserId = Guid.NewGuid(), Played = true, PlayCount = 1 };

        _ = await synchronizer.ReportChangeCompleteAsync(steps, inboxFile, [watched], TestContext.Current.CancellationToken);

        Assert.Equal(1, lookups);
    }

    [Fact]
    public void CaptureUserData_KeepsOnlyUsersWithWatchHistory()
    {
        var item = new Movie { Path = "/media/Arrival.mkv" };
        var watcher = NewUser("watcher");
        var idle = NewUser("idle");
        var data = new Dictionary<Guid, UserItemData>
        {
            [watcher.Id] = new UserItemData { Key = "k", Played = true, PlayCount = 2, IsFavorite = true, LastPlayedDate = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc) },
            [idle.Id] = new UserItemData { Key = "k" },
        };
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(item),
            Users(watcher, idle),
            UserData((user, _) => data[user.Id]),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);

        var snapshot = Assert.Single(synchronizer.CaptureUserData(item.Path));

        Assert.Equal(watcher.Id, snapshot.UserId);
        Assert.True(snapshot.Played);
        Assert.Equal(2, snapshot.PlayCount);
        Assert.True(snapshot.IsFavorite);
        Assert.Equal(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc), snapshot.LastPlayedDate);
    }

    [Fact]
    public void CaptureUserData_ReturnsNothingWhenJellyfinHasNoItemForThePath()
    {
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(null),
            Users(NewUser("watcher")),
            UserData((_, _) => throw new InvalidOperationException("Must not be read.")),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);

        Assert.Empty(synchronizer.CaptureUserData("/media/new-download.mkv"));
    }

    [Fact]
    public void CaptureUserData_WhenTheReadFails_ThrowsASafeError()
    {
        var item = new Movie { Path = "/media/Arrival.mkv" };
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(item),
            Users(NewUser("watcher")),
            UserData((_, _) => throw new InvalidOperationException("Injected read failure.")),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);

        var error = Assert.Throws<UserDataSnapshotException>(() => synchronizer.CaptureUserData(item.Path));
        Assert.Contains("nothing was moved", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportChangeComplete_RestoresWatchHistoryWithoutRemovingNewData()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source", "Arrival.mkv");
        var destination = temp.Combine("destination", "Arrival.mkv");
        var item = new Movie { Path = destination };
        var watcher = NewUser("watcher");
        var current = new UserItemData { Key = "k", Rating = 9, PlaybackPositionTicks = 0 };
        var saved = new List<(Guid UserId, UserItemData Data, UserDataSaveReason Reason)>();
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(item),
            Users(watcher),
            UserData((_, _) => current, (user, data, reason) => saved.Add((user.Id, data, reason))),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
        var snapshot = new UserDataSnapshot { UserId = watcher.Id, Played = true, PlayCount = 1, Rating = 6, IsFavorite = true };

        var result = await synchronizer.ReportChangeCompleteAsync(
            [new PlanStep(PlanStepKind.MoveFile, source, destination)],
            destination,
            [snapshot, new UserDataSnapshot { UserId = Guid.NewGuid(), Played = true }],
            TestContext.Current.CancellationToken);

        Assert.True(result);
        var write = Assert.Single(saved);
        Assert.Equal(watcher.Id, write.UserId);
        Assert.Equal(UserDataSaveReason.Import, write.Reason);
        Assert.True(write.Data.Played);
        Assert.Equal(1, write.Data.PlayCount);
        Assert.True(write.Data.IsFavorite);
        Assert.Equal(9, write.Data.Rating);
    }

    [Fact]
    public async Task ReportChangeComplete_DoesNotWriteWhenTheItemAlreadyHasTheHistory()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("destination", "Arrival.mkv");
        var item = new Movie { Path = destination };
        var watcher = NewUser("watcher");
        var current = new UserItemData { Key = "k", Played = true, PlayCount = 3 };
        var saves = 0;
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(item),
            Users(watcher),
            UserData((_, _) => current, (_, _, _) => saves++),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);

        var result = await synchronizer.ReportChangeCompleteAsync(
            [new PlanStep(PlanStepKind.MoveFile, temp.Combine("source", "Arrival.mkv"), destination)],
            destination,
            [new UserDataSnapshot { UserId = watcher.Id, Played = true, PlayCount = 1 }],
            TestContext.Current.CancellationToken);

        Assert.True(result);
        Assert.Equal(0, saves);
        Assert.Equal(3, current.PlayCount);
    }

    [Fact]
    public async Task ReportChangeComplete_WhenTheRestoreFails_LeavesTheOperationPendingForRetry()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("destination", "Arrival.mkv");
        var item = new Movie { Path = destination };
        var watcher = NewUser("watcher");
        var synchronizer = new JellyfinFileLibrarySynchronizer(
            Monitor(),
            Library(item),
            Users(watcher),
            UserData((_, _) => new UserItemData { Key = "k" }, (_, _, _) => throw new InvalidOperationException("Injected write failure.")),
            NullLogger<JellyfinFileLibrarySynchronizer>.Instance);

        var result = await synchronizer.ReportChangeCompleteAsync(
            [new PlanStep(PlanStepKind.MoveFile, temp.Combine("source", "Arrival.mkv"), destination)],
            destination,
            [new UserDataSnapshot { UserId = watcher.Id, Played = true }],
            TestContext.Current.CancellationToken);

        Assert.False(result);
    }

    private static User NewUser(string name) => new(name, "Default", "Default");

    private static ILibraryMonitor Monitor()
    {
        var monitor = DispatchProxy.Create<ILibraryMonitor, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)monitor).Handler = (_, _) => null;
        return monitor;
    }

    private static ILibraryManager Library(BaseItem? item)
    {
        var library = DispatchProxy.Create<ILibraryManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)library).Handler = (method, _) => method.Name switch
        {
            nameof(ILibraryManager.FindByPath) => item,
            nameof(ILibraryManager.ReattachUserDataAsync) => Task.CompletedTask,
            _ => DefaultValue(method.ReturnType),
        };
        return library;
    }

    private static JellyfinFileLibrarySynchronizer WithLibraries(string[] locations, Func<BaseItem?> find)
    {
        var monitor = DispatchProxy.Create<ILibraryMonitor, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)monitor).Handler = (_, _) => null;
        var library = DispatchProxy.Create<ILibraryManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)library).Handler = (method, _) => method.Name switch
        {
            nameof(ILibraryManager.GetVirtualFolders) => new List<VirtualFolderInfo> { new() { Name = "Library", Locations = locations } },
            nameof(ILibraryManager.FindByPath) => find(),
            nameof(ILibraryManager.ReattachUserDataAsync) => Task.CompletedTask,
            _ => DefaultValue(method.ReturnType),
        };
        return new JellyfinFileLibrarySynchronizer(monitor, library, Users(), UserData(), NullLogger<JellyfinFileLibrarySynchronizer>.Instance);
    }

    private static IUserManager Users(params User[] users)
    {
        var manager = DispatchProxy.Create<IUserManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)manager).Handler = (method, args) => method.Name switch
        {
            nameof(IUserManager.GetUsers) => users,
            nameof(IUserManager.GetUserById) => Array.Find(users, user => user.Id == (Guid)args[0]!),
            _ => DefaultValue(method.ReturnType),
        };
        return manager;
    }

    private static IUserDataManager UserData(
        Func<User, BaseItem, UserItemData?>? get = null,
        Action<User, UserItemData, UserDataSaveReason>? save = null)
    {
        var manager = DispatchProxy.Create<IUserDataManager, JellyfinServiceProxy>();
        ((JellyfinServiceProxy)(object)manager).Handler = (method, args) =>
        {
            if (method.Name == nameof(IUserDataManager.GetUserData) && get is not null)
            {
                return get((User)args[0]!, (BaseItem)args[1]!);
            }

            if (method.Name == nameof(IUserDataManager.SaveUserData) && args.Length == 5)
            {
                save?.Invoke((User)args[0]!, (UserItemData)args[2]!, (UserDataSaveReason)args[3]!);
                return null;
            }

            return DefaultValue(method.ReturnType);
        };
        return manager;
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
