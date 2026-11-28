namespace AutoGameKit.Device.Interfaces;

/// <summary>
/// Android specific actions. Declared here (not in the Android project) so the Runtime can test a
/// device for these capabilities without referencing the Android implementation.
/// </summary>
public interface IAndroidDevice : IDevice
{
    Task BackAsync(CancellationToken cancellationToken = default);

    Task HomeAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts an app by package name; <paramref name="activity"/> null launches the default launcher activity.</summary>
    Task StartAppAsync(string packageName, string? activity = null, CancellationToken cancellationToken = default);

    /// <summary>Force-stops an app.</summary>
    Task StopAppAsync(string packageName, CancellationToken cancellationToken = default);
}
