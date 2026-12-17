using System;
using System.Threading;
using System.Threading.Tasks;
using JumpStart.Providers.Http;
using Xunit;

namespace JumpStart.Tests.Providers;

public sealed class ConcurrencyGateTests
{
    [Fact]
    public async Task ThirdCaller_WaitsUntilOneLeaves()
    {
        var gate = new ConcurrencyGate();
        var first = await gate.EnterAsync(() => 2, CancellationToken.None);
        using var second = await gate.EnterAsync(() => 2, CancellationToken.None);

        var third = gate.EnterAsync(() => 2, CancellationToken.None);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(third.IsCompleted);

        first.Dispose();
        first.Dispose();
        using var entered = await third.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, gate.Active);
    }

    [Fact]
    public async Task RaisedLimit_LetsWaitersIn_AndALoweredOneHoldsNewCallers()
    {
        var gate = new ConcurrencyGate();
        var limit = 1;
        var first = await gate.EnterAsync(() => limit, CancellationToken.None);
        var second = gate.EnterAsync(() => limit, CancellationToken.None);
        var third = gate.EnterAsync(() => limit, CancellationToken.None);

        limit = 3;
        first.Dispose();
        using var a = await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        using var b = await third.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, gate.Active);

        limit = 1;
        var fourth = gate.EnterAsync(() => limit, CancellationToken.None);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(fourth.IsCompleted);
        a.Dispose();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(fourth.IsCompleted);
        b.Dispose();
        using var c = await fourth.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, gate.Active);
    }

    [Fact]
    public async Task CancelledWaiter_GivesUpItsPlace()
    {
        var gate = new ConcurrencyGate();
        var held = await gate.EnterAsync(() => 1, CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var cancelled = gate.EnterAsync(() => 1, cancel.Token);
        var next = gate.EnterAsync(() => 1, CancellationToken.None);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        held.Dispose();

        using var entered = await next.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, gate.Active);
    }

    [Fact]
    public async Task LimitBelowOne_CountsAsOne()
    {
        var gate = new ConcurrencyGate();
        using var only = await gate.EnterAsync(() => 0, CancellationToken.None);

        Assert.Equal(1, gate.Active);
    }
}
