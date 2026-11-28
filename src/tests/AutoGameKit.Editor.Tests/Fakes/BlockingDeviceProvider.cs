using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>A device whose open does not finish until <see cref="Release"/> (or the test ends).</summary>
internal sealed class BlockingDeviceProvider : IDeviceProvider
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DevicePlatform Platform => DevicePlatform.Android;

    public Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<DeviceInfo>>([FakeDeviceProvider.Device]);

    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        OpenStarted.TrySetResult();
        await _release.Task.WaitAsync(cancellationToken);
        return new FakeDevice(info);
    }

    public void Release() => _release.TrySetResult();
}
