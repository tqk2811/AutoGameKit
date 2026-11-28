using AutoGameKit.Device.Enums;

namespace AutoGameKit.Android;

/// <summary>Maps <see cref="DeviceKey"/> to Android <c>KeyEvent.KEYCODE_*</c> values.</summary>
internal static class AndroidKeyCodes
{
    private static readonly IReadOnlyDictionary<DeviceKey, int> _codes = new Dictionary<DeviceKey, int>
    {
        [DeviceKey.Enter] = 66,
        [DeviceKey.Escape] = 111,
        [DeviceKey.Tab] = 61,
        [DeviceKey.Space] = 62,
        [DeviceKey.Backspace] = 67, // KEYCODE_DEL
        [DeviceKey.Delete] = 112, // KEYCODE_FORWARD_DEL
        [DeviceKey.Up] = 19,
        [DeviceKey.Down] = 20,
        [DeviceKey.Left] = 21,
        [DeviceKey.Right] = 22,
        [DeviceKey.Home] = 122, // KEYCODE_MOVE_HOME
        [DeviceKey.End] = 123, // KEYCODE_MOVE_END
        [DeviceKey.PageUp] = 92,
        [DeviceKey.PageDown] = 93,
        [DeviceKey.Back] = 4,
        [DeviceKey.AppHome] = 3,
        [DeviceKey.AppSwitch] = 187,
        [DeviceKey.VolumeUp] = 24,
        [DeviceKey.VolumeDown] = 25,
        [DeviceKey.Power] = 26,
    };

    public static int Get(DeviceKey key)
        => _codes.TryGetValue(key, out int code)
            ? code
            : throw new NotSupportedException($"Key {key} has no Android key code.");
}
