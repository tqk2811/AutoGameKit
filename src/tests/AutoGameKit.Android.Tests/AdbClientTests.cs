using System.Diagnostics;

namespace AutoGameKit.Android.Tests;

public class AdbClientTests
{
    [Fact]
    public void CreateStartInfo_PassesShellCommandAsOneArgument()
    {
        const string command = "input text 'a \"b\" \\ c'";
        ProcessStartInfo info = AdbClient.CreateStartInfo("adb.exe", ["-s", "emulator-5554", "shell", command]);

        Assert.Equal(["-s", "emulator-5554", "shell", command], info.ArgumentList);
        Assert.True(string.IsNullOrEmpty(info.Arguments));
    }

    /// <summary>
    /// A fake adb (batch file) whose child process keeps the output pipe open: killing the client alone
    /// does not close the pipe, so waiting for EOF would block until the child ends.
    /// </summary>
    [Fact]
    public async Task RunAsync_Timeout_KillsAdbAndDoesNotWaitForInheritedPipes()
    {
        string fakeAdb = CreateHangingAdb();
        try
        {
            AdbClient client = new(fakeAdb, TimeSpan.FromMilliseconds(500));
            Stopwatch stopwatch = Stopwatch.StartNew();

            await Assert.ThrowsAsync<TimeoutException>(() => client.RunAsync(["devices"], TestContext.Current.CancellationToken));

            // Timeout (0.5 s) + pipe grace (2 s), far below the 60 s the child holds the pipe.
            Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(15));
        }
        finally
        {
            TryDelete(fakeAdb);
        }
    }

    [Fact]
    public async Task RunAsync_Cancel_ThrowsOperationCanceled()
    {
        string fakeAdb = CreateHangingAdb();
        try
        {
            AdbClient client = new(fakeAdb, TimeSpan.FromSeconds(60));
            using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(300));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RunAsync(["devices"], cts.Token));
        }
        finally
        {
            TryDelete(fakeAdb);
        }
    }

    private static string CreateHangingAdb()
    {
        string path = Path.Combine(Path.GetTempPath(), $"agk-fake-adb-{Guid.NewGuid():N}.cmd");
        // ping inherits stdout: it holds the pipe for about 60 s after cmd.exe is killed.
        File.WriteAllText(path, "@echo off\r\nping -n 60 127.0.0.1\r\n");
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
