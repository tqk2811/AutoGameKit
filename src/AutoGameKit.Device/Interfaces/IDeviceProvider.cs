using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device.Interfaces;

/// <summary>Finds and opens devices of one platform.</summary>
public interface IDeviceProvider
{
    DevicePlatform Platform { get; }

    /// <summary>Lists devices currently available (connected adb devices, visible windows...).</summary>
    Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a device ready to use. The caller owns the returned device and must dispose it;
    /// <c>DeviceManager</c> does this for devices it opened.
    /// </summary>
    Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default);
}
