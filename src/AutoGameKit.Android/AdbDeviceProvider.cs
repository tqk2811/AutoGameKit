using AutoGameKit.Android.Channels;
using AutoGameKit.Android.Interfaces;
using AutoGameKit.Android.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using TqkLibrary.AdbDotNet;
using TqkLibrary.AdbDotNet.Classes;

namespace AutoGameKit.Android;

/// <summary>Lists devices from <c>adb devices</c> (phones and emulators) and opens <see cref="AndroidDevice"/>.</summary>
public sealed class AdbDeviceProvider : IDeviceProvider
{
    private readonly AndroidDeviceOptions _options;

    public AdbDeviceProvider(AndroidDeviceOptions? options = null)
    {
        _options = options ?? new AndroidDeviceOptions();
        if (_options.AdbPath is not null)
        {
            // Process wide setting of TqkLibrary.AdbDotNet; throws FileNotFoundException when missing.
            Adb.AdbPath = _options.AdbPath;
        }
    }

    public DevicePlatform Platform => DevicePlatform.Android;

    /// <summary>Only devices in state "device" (online and authorized) are listed.</summary>
    public async Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        IEnumerable<IAdbDevice> devices = await Adb.DevicesAsync(cancellationToken);
        string[] ids = devices.Where(x => x.DeviceState == DeviceState.Device).Select(x => x.DeviceId).ToArray();
        return await Task.WhenAll(ids.Select(id => DescribeAsync(id, cancellationToken)));
    }

    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Platform != DevicePlatform.Android)
            throw new ArgumentException($"{info} is not an Android device.", nameof(info));

        AdbCommandRunner runner = new(info.Id, _options.CommandTimeout);
        // Fail fast on a device that is gone or unauthorized instead of on the first action.
        await runner.ShellAsync("echo ok", cancellationToken);

        IAndroidChannel channel = _options.UseScrcpy
            ? await ScrcpyChannel.StartAsync(info.Id, _options.AdbPath, _options.ScrcpyStartTimeout, cancellationToken)
            : new AdbChannel(runner);
        return new AndroidDevice(info, runner, channel);
    }

    private async Task<DeviceInfo> DescribeAsync(string id, CancellationToken cancellationToken)
    {
        string name = id;
        try
        {
            AdbCommandRunner runner = new(id, _options.CommandTimeout);
            string model = (await runner.ShellAsync("getprop ro.product.model", cancellationToken)).Trim();
            if (model.Length > 0)
                name = model;
        }
        catch (AndroidDeviceException)
        {
            // The name is cosmetic: keep the serial when the device does not answer.
        }
        return new DeviceInfo { Id = id, Name = name, Platform = DevicePlatform.Android };
    }
}
