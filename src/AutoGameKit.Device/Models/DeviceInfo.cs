using AutoGameKit.Device.Enums;

namespace AutoGameKit.Device.Models;

/// <summary>A device found by an <c>IDeviceProvider</c>, before it is opened.</summary>
public sealed record DeviceInfo
{
    /// <summary>Platform specific id: adb serial for Android, window handle (hex) for Windows.</summary>
    public required string Id { get; init; }

    /// <summary>Human readable name (device model, window title).</summary>
    public required string Name { get; init; }

    public required DevicePlatform Platform { get; init; }

    /// <summary>Unique key across all providers, used by <c>DeviceManager</c> and <c>Frame.DeviceKey</c>.</summary>
    public string Key => $"{Platform}:{Id}";

    public override string ToString() => $"{Key} ({Name})";
}
