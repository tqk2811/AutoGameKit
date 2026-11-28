using System.Globalization;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Windows.Models;
using TqkLibrary.WinApi.Helpers;

namespace AutoGameKit.Windows;

/// <summary>
/// Lists visible top-level windows (the Alt+Tab list) and opens them as <see cref="WindowDevice"/>.
/// Device id is the window handle in hex (<c>0x1A2B3C</c>); it is only valid while the window lives.
/// </summary>
public sealed class WindowDeviceProvider : IDeviceProvider
{
    private readonly WindowDeviceOptions _options;

    public WindowDeviceProvider(WindowDeviceOptions? options = null)
    {
        _options = options ?? new WindowDeviceOptions();
    }

    public DevicePlatform Platform => DevicePlatform.Windows;

    public Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<DeviceInfo> list = [];
        foreach (WindowHelper window in WindowHelper.AllAltTabWindows)
        {
            if (!window.IsWindowVisible || window.IsIconic)
                continue;
            string title = window.Title;
            if (string.IsNullOrWhiteSpace(title))
                continue;
            if (_options.TitleContains is string part && !title.Contains(part, StringComparison.OrdinalIgnoreCase))
                continue;
            if (_options.ProcessName is string processName && !IsProcess(window, processName))
                continue;
            list.Add(Describe(window.WindowHandle, title));
        }
        return Task.FromResult<IReadOnlyList<DeviceInfo>>(list);
    }

    public Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.Platform != DevicePlatform.Windows)
            throw new ArgumentException($"{info} is not a Windows device.", nameof(info));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IDevice>(WindowDevice.Open(info, ParseHandle(info.Id), _options));
    }

    /// <summary>Builds the <see cref="DeviceInfo"/> of a window handle, e.g. one picked by the user.</summary>
    public static DeviceInfo Describe(nint hwnd, string? title = null)
        => new()
        {
            Id = FormatHandle(hwnd),
            Name = title ?? new WindowHelper(hwnd).Title,
            Platform = DevicePlatform.Windows,
        };

    internal static string FormatHandle(nint hwnd) => "0x" + ((long)hwnd).ToString("X", CultureInfo.InvariantCulture);

    internal static nint ParseHandle(string id)
    {
        string hex = id.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? id[2..] : id;
        if (!long.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long value) || value == 0)
            throw new ArgumentException($"'{id}' is not a window handle.", nameof(id));
        return (nint)value;
    }

    private static bool IsProcess(WindowHelper window, string processName)
    {
        try
        {
            string? imagePath = window.Process?.ProcessImageName;
            string? name = string.IsNullOrEmpty(imagePath) ? null : Path.GetFileNameWithoutExtension(imagePath);
            return name is not null && string.Equals(name, processName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // Process exited or access denied (elevated process).
            return false;
        }
    }
}
