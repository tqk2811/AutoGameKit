namespace AutoGameKit.Android;

/// <summary>An adb or scrcpy operation on an Android device failed.</summary>
public sealed class AndroidDeviceException : Exception
{
    public AndroidDeviceException(string deviceId, string message, Exception? innerException = null)
        : base($"[{deviceId}] {message}", innerException)
    {
        DeviceId = deviceId;
    }

    public string DeviceId { get; }
}
