using System.Drawing;
using AutoGameKit.Android.Models;
using AutoGameKit.Core.Models;
using AutoGameKit.Device;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Android.Tests;

/// <summary>
/// Runs against every Android device attached to adb. Skips when adb or devices are missing.
/// <list type="bullet">
/// <item><c>AUTOGAMEKIT_ADB</c>: adb.exe path (default <c>D:\IT\lib\adb\adb.exe</c>, then PATH).</item>
/// <item><c>AUTOGAMEKIT_ANDROID_INPUT=1</c>: also tap the devices (off by default: it touches real screens).</item>
/// <item><c>AUTOGAMEKIT_SCRCPY=1</c>: use scrcpy instead of plain adb.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public class AndroidIntegrationTests
{
    private const string DefaultAdbPath = @"D:\IT\lib\adb\adb.exe";

    [Fact]
    public async Task CaptureAndTap_OnAllDevicesInParallel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? adbPath = Environment.GetEnvironmentVariable("AUTOGAMEKIT_ADB");
        if (string.IsNullOrEmpty(adbPath) && File.Exists(DefaultAdbPath))
            adbPath = DefaultAdbPath;
        bool allowInput = Environment.GetEnvironmentVariable("AUTOGAMEKIT_ANDROID_INPUT") == "1";
        bool useScrcpy = Environment.GetEnvironmentVariable("AUTOGAMEKIT_SCRCPY") == "1";

        AdbDeviceProvider provider;
        IReadOnlyList<DeviceInfo> infos;
        try
        {
            provider = new AdbDeviceProvider(new AndroidDeviceOptions { AdbPath = adbPath, UseScrcpy = useScrcpy });
            infos = await provider.ListAsync(ct);
        }
        catch (Exception ex) when (ex is FileNotFoundException or System.ComponentModel.Win32Exception)
        {
            Assert.Skip($"adb not available: {ex.Message}");
            return;
        }
        Assert.SkipWhen(infos.Count == 0, "No Android device attached to adb.");

        await using DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(infos, ct);

        IReadOnlyList<DeviceRunResult> results = await manager.RunOnEachAsync(devices, async (device, token) =>
        {
            Size size = await device.GetScreenSizeAsync(token);
            using Frame frame = await device.CaptureAsync(token);
            Assert.Equal(size, frame.Size);
            if (allowInput)
                await device.TapAsync(new Point(size.Width / 2, 1), token);
        }, cancellationToken: ct);

        Assert.All(results, r => Assert.True(r.Succeeded, $"{r.Device.Info}: {r.Error}"));
    }
}
