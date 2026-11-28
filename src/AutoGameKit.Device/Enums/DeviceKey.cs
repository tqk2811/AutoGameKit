namespace AutoGameKit.Device.Enums;

/// <summary>
/// Platform independent keys for <c>IDevice.KeyAsync</c>. Each device maps them to its own key codes;
/// a key a device cannot send throws <see cref="NotSupportedException"/>.
/// </summary>
public enum DeviceKey
{
    Enter,
    Escape,
    Tab,
    Space,
    Backspace,
    Delete,
    Up,
    Down,
    Left,
    Right,
    Home,
    End,
    PageUp,
    PageDown,

    /// <summary>Android Back button.</summary>
    Back,

    /// <summary>Android Home button (go to launcher). Not the same as <see cref="Home"/> (caret to line start).</summary>
    AppHome,

    /// <summary>Android recent apps button.</summary>
    AppSwitch,

    VolumeUp,
    VolumeDown,
    Power,
}
