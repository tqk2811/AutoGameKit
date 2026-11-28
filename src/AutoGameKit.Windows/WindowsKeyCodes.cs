using AutoGameKit.Device.Enums;

namespace AutoGameKit.Windows;

/// <summary>Maps <see cref="DeviceKey"/> to Win32 virtual-key codes.</summary>
internal static class WindowsKeyCodes
{
    /// <summary>Virtual key and whether it is an extended key (needed in the keyboard message lParam).</summary>
    public readonly record struct VirtualKey(uint Code, bool Extended);

    private static readonly IReadOnlyDictionary<DeviceKey, VirtualKey> _codes = new Dictionary<DeviceKey, VirtualKey>
    {
        [DeviceKey.Enter] = new(0x0D, false),
        [DeviceKey.Escape] = new(0x1B, false),
        [DeviceKey.Tab] = new(0x09, false),
        [DeviceKey.Space] = new(0x20, false),
        [DeviceKey.Backspace] = new(0x08, false),
        [DeviceKey.Delete] = new(0x2E, true),
        [DeviceKey.Up] = new(0x26, true),
        [DeviceKey.Down] = new(0x28, true),
        [DeviceKey.Left] = new(0x25, true),
        [DeviceKey.Right] = new(0x27, true),
        [DeviceKey.Home] = new(0x24, true),
        [DeviceKey.End] = new(0x23, true),
        [DeviceKey.PageUp] = new(0x21, true),
        [DeviceKey.PageDown] = new(0x22, true),
        [DeviceKey.VolumeUp] = new(0xAF, true),
        [DeviceKey.VolumeDown] = new(0xAE, true),
        // Back, AppHome, AppSwitch and Power are Android only.
    };

    public static VirtualKey Get(DeviceKey key)
        => _codes.TryGetValue(key, out VirtualKey code)
            ? code
            : throw new NotSupportedException($"Key {key} cannot be sent to a Windows window.");

    /// <summary>True when the key is a printable key that also needs a WM_CHAR.</summary>
    public static char? GetChar(DeviceKey key) => key switch
    {
        DeviceKey.Enter => '\r',
        DeviceKey.Tab => '\t',
        DeviceKey.Space => ' ',
        DeviceKey.Backspace => '\b',
        DeviceKey.Escape => '\u001b',
        _ => null,
    };
}
