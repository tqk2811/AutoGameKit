using AutoGameKit.Android.Channels;
using AutoGameKit.Android.Helpers;
using AutoGameKit.Android.Interfaces;
using AutoGameKit.Android.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Android;

/// <summary>Lists devices from <c>adb devices</c> (phones and emulators) and opens <see cref="AndroidDevice"/>.</summary>
public sealed class AdbDeviceProvider : IDeviceProvider
{
    private const string DefaultAdb = "adb.exe";

    private readonly AndroidDeviceOptions _options;
    private readonly AdbClient _client;

    /// <exception cref="FileNotFoundException"><see cref="AndroidDeviceOptions.AdbPath"/> does not exist.</exception>
    public AdbDeviceProvider(AndroidDeviceOptions? options = null)
    {
        _options = options ?? new AndroidDeviceOptions();
        if (_options.AdbPath is string path && !File.Exists(path))
            throw new FileNotFoundException("adb not found.", path);
        _client = new AdbClient(_options.AdbPath ?? DefaultAdb, _options.CommandTimeout);
    }

    public DevicePlatform Platform => DevicePlatform.Android;

    /// <summary>Only devices in state "device" (online and authorized) are listed.</summary>
    public async Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        AdbResult result = await _client.RunAsync(["devices"], cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"adb devices exited with {result.ExitCode}: {result.Stderr.Trim()}");
        IReadOnlyList<string> ids = AdbOutputParser.ParseOnlineDevices(result.StdoutText);
        return await Task.WhenAll(ids.Select(id => DescribeAsync(id, cancellationToken)));
    }

    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Platform != DevicePlatform.Android)
            throw new ArgumentException($"{info} is not an Android device.", nameof(info));

        AdbCommandRunner runner = new(_client, info.Id);
        // Fail fast on a device that is gone or unauthorized instead of on the first action.
        await runner.ShellAsync("echo ok", cancellationToken);

        IAndroidChannel channel = _options.UseScrcpy
            ? await ScrcpyChannel.StartAsync(info.Id, _client.AdbPath, _options.ScrcpyStartTimeout, _options.CaptureTimeout, cancellationToken)
            : new AdbChannel(runner);
        return new AndroidDevice(info, runner, channel);
    }

    private async Task<DeviceInfo> DescribeAsync(string id, CancellationToken cancellationToken)
    {
        string name = id;
        try
        {
            AdbCommandRunner runner = new(_client, id);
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
