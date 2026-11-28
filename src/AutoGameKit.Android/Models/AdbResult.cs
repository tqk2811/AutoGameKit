namespace AutoGameKit.Android.Models;

/// <summary>Exit code and output of one adb run.</summary>
internal sealed record AdbResult(int ExitCode, byte[] Stdout, string Stderr)
{
    public string StdoutText => System.Text.Encoding.UTF8.GetString(Stdout);
}
