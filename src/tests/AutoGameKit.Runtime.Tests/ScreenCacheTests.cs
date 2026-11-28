using System.Reflection;
using AutoGameKit.Core.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using AutoGameKit.Vision;

namespace AutoGameKit.Runtime.Tests;

public class ScreenCacheTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool IsDisposed(SearchImage image)
        => (bool)typeof(SearchImage).GetField("_disposed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(image)!;

    [Fact]
    public async Task AFailingSignature_ReleasesTheNewImageAndFrame_AndKeepsTheCachedScreen()
    {
        List<SearchImage> images = [];
        List<Frame> frames = [];
        bool fail = false;
        using ScreenCache cache = new(new FakeDevice(),
            frame =>
            {
                frames.Add(frame);
                SearchImage image = new(frame);
                images.Add(image);
                return image;
            },
            _ => fail ? throw new InvalidOperationException("signature failed") : 42UL);
        SearchImage first = await cache.GetImageAsync(false, Token);

        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetImageAsync(true, Token));

        Assert.True(IsDisposed(images[1]));
        Assert.Throws<ObjectDisposedException>(() => frames[1].Image);
        Assert.False(IsDisposed(first));
        Assert.Same(first, await cache.GetImageAsync(false, Token));
        Assert.Equal(42UL, cache.LastHash);
    }

    [Fact]
    public async Task Refresh_DisposesThePreviousImageAndFrame()
    {
        using ScreenCache cache = new(new FakeDevice());
        SearchImage oldImage = await cache.GetImageAsync(false, Token);
        Frame oldFrame = await cache.GetFrameAsync(false, Token);

        SearchImage newImage = await cache.GetImageAsync(true, Token);

        Assert.NotSame(oldImage, newImage);
        Assert.True(IsDisposed(oldImage));
        Assert.Throws<ObjectDisposedException>(() => oldFrame.Image);
    }
}
