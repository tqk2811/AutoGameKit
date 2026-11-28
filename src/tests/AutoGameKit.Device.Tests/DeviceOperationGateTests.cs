using AutoGameKit.Device.Helpers;

namespace AutoGameKit.Device.Tests;

public class DeviceOperationGateTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CloseAsync_WaitsForRunningOperationAndCancelsIt()
    {
        DeviceOperationGate gate = new(this);
        DeviceOperationGate.Operation op = gate.Enter(Ct);

        Task close = gate.CloseAsync();

        Assert.True(op.Token.IsCancellationRequested);
        Assert.False(close.IsCompleted, "Close must wait until the running operation left.");
        op.Dispose();
        await close.WaitAsync(Guard, Ct);
    }

    [Fact]
    public async Task Enter_AfterClose_ThrowsObjectDisposed()
    {
        DeviceOperationGate gate = new(this);
        await gate.CloseAsync();

        Assert.True(gate.IsClosed);
        Assert.Throws<ObjectDisposedException>(() => gate.Enter(Ct));
    }

    [Fact]
    public async Task CloseAsync_SecondCallWaitsToo()
    {
        DeviceOperationGate gate = new(this);
        DeviceOperationGate.Operation op = gate.Enter(Ct);

        Task first = gate.CloseAsync();
        Task second = gate.CloseAsync();
        Assert.False(second.IsCompleted);
        op.Dispose();
        op.Dispose();

        await Task.WhenAll(first, second).WaitAsync(Guard, Ct);
    }

    [Fact]
    public void Operation_TokenFollowsCallerToken()
    {
        DeviceOperationGate gate = new(this);
        using CancellationTokenSource cts = new();
        using DeviceOperationGate.Operation op = gate.Enter(cts.Token);

        cts.Cancel();

        Assert.True(op.Token.IsCancellationRequested);
        Assert.False(gate.IsClosed);
    }
}
