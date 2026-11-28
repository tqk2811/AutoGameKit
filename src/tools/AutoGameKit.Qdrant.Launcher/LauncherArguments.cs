namespace AutoGameKit.Qdrant.Launcher;

/// <summary>Command line of the launcher.</summary>
internal sealed record LauncherArguments
{
    public string? ProjectDirectory { get; init; }

    public string? InstallDirectory { get; init; }

    public int? HttpPort { get; init; }

    public int? GrpcPort { get; init; }

    public bool Export { get; init; }

    public bool Verbose { get; init; }

    public static LauncherArguments Parse(string[] args)
    {
        var result = new LauncherArguments();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value after {args[i]}.");
            result = args[i] switch
            {
                "--project" => result with { ProjectDirectory = Next() },
                "--install" => result with { InstallDirectory = Next() },
                "--http-port" => result with { HttpPort = int.Parse(Next()) },
                "--grpc-port" => result with { GrpcPort = int.Parse(Next()) },
                "--export" => result with { Export = true },
                "--verbose" => result with { Verbose = true },
                _ => throw new ArgumentException($"Unknown argument {args[i]}."),
            };
        }

        return result;
    }
}
