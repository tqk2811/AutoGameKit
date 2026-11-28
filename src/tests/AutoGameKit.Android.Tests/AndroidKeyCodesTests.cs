using AutoGameKit.Device.Enums;

namespace AutoGameKit.Android.Tests;

public class AndroidKeyCodesTests
{
    [Fact]
    public void EveryDeviceKeyHasAnAndroidCode()
    {
        foreach (DeviceKey key in Enum.GetValues<DeviceKey>())
            Assert.True(AndroidKeyCodes.Get(key) > 0, $"{key} has no code");
    }

    [Fact]
    public void BackAndHomeUseAndroidSystemKeys()
    {
        Assert.Equal(4, AndroidKeyCodes.Get(DeviceKey.Back));
        Assert.Equal(3, AndroidKeyCodes.Get(DeviceKey.AppHome));
    }

    [Fact]
    public void UnknownValueThrowsNotSupported()
        => Assert.Throws<NotSupportedException>(() => AndroidKeyCodes.Get((DeviceKey)999));
}
