using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>One fake Android device "fake1".</summary>
internal sealed class FakeDeviceProvider : IDeviceProvider
{
    public static readonly DeviceInfo Device = new() { Id = "fake1", Name = "Fake", Platform = DevicePlatform.Android };

    public FakeDevice? Opened { get; private set; }

    public DevicePlatform Platform => DevicePlatform.Android;

    public Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<DeviceInfo>>([Device]);

    public Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        Opened = new FakeDevice(info);
        return Task.FromResult<IDevice>(Opened);
    }
}
