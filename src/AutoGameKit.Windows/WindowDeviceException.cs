namespace AutoGameKit.Windows;

/// <summary>Capture or input on a window failed.</summary>
public sealed class WindowDeviceException : Exception
{
    public WindowDeviceException(string deviceId, string message, Exception? innerException = null)
        : base($"[{deviceId}] {message}", innerException)
    {
        DeviceId = deviceId;
    }

    public string DeviceId { get; }
}
