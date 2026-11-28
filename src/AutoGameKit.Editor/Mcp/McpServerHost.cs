using System.Net;
using System.Security.Cryptography;
using System.Text;
using AutoGameKit.Editor.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace AutoGameKit.Editor.Mcp;

/// <summary>
/// MCP server (Streamable HTTP, endpoint <c>/mcp</c>) living inside the Editor process: it only runs while the
/// Editor is open and edits the same <see cref="EditorSession"/> (Plan 8, 8.2).
/// <list type="bullet">
/// <item>Listens on localhost by default; any other address requires an API key, checked on every request
/// (<c>Authorization: Bearer &lt;key&gt;</c> or <c>X-Api-Key</c>). A key set for localhost is checked too.</item>
/// <item>Owns the web host it starts; does not own the session or the run controller.</item>
/// </list>
/// </summary>
public sealed class McpServerHost : IAsyncDisposable
{
    public const string EndpointPath = "/mcp";

    private readonly EditorSession _session;
    private readonly RunController? _runs;
    private readonly ILoggerFactory? _loggerFactory;
    private WebApplication? _app;

    /// <param name="runs">Null = no run tools (tests).</param>
    public McpServerHost(EditorSession session, RunController? runs, ILoggerFactory? loggerFactory = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _runs = runs;
        _loggerFactory = loggerFactory;
    }

    /// <summary>Endpoint URL once started (with the real port when 0 was asked); null when stopped.</summary>
    public Uri? Endpoint { get; private set; }

    public bool IsRunning => _app is not null;

    public static bool IsLoopback(string address)
        => string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(address, out IPAddress? ip) && IPAddress.IsLoopback(ip));

    /// <param name="address">IP address or "localhost".</param>
    /// <param name="port">0 = any free port (tests).</param>
    /// <param name="apiKey">Required unless <paramref name="address"/> is loopback.</param>
    public async Task StartAsync(string address, int port, string? apiKey, CancellationToken cancellationToken = default)
    {
        if (_app is not null)
            throw new InvalidOperationException("The MCP server is already running.");
        bool loopback = IsLoopback(address);
        if (!loopback && string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Listening outside localhost requires an MCP API key.");
        IPAddress ip = string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase) ? IPAddress.Loopback : IPAddress.Parse(address);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = [],
        });
        builder.Logging.ClearProviders();
        if (_loggerFactory is not null)
            builder.Services.AddSingleton(_loggerFactory);
        builder.WebHost.ConfigureKestrel(options => options.Listen(ip, port));
        builder.Services.AddSingleton(_session);
        IMcpServerBuilder mcp = builder.Services
            .AddMcpServer(options => options.ServerInfo = new Implementation { Name = "AutoGameKit.Editor", Version = "1.0" })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<GraphTools>();
        if (_runs is not null)
        {
            builder.Services.AddSingleton(_runs);
            mcp.WithTools<RunTools>();
        }

        WebApplication app = builder.Build();
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            byte[] expected = Encoding.UTF8.GetBytes(apiKey);
            app.Use(async (context, next) =>
            {
                if (!HasKey(context.Request, expected))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
                await next(context);
            });
        }
        app.MapMcp(EndpointPath);
        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        _app = app;

        string? bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        Uri baseUri = bound is null ? new Uri($"http://{ip}:{port}") : new Uri(bound.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost"));
        Endpoint = new Uri(baseUri, EndpointPath);
    }

    public async Task StopAsync()
    {
        WebApplication? app = _app;
        _app = null;
        Endpoint = null;
        if (app is null)
            return;
        // On the thread pool: some awaits inside the web host capture the caller's context, and the Editor stops the
        // server from a blocked UI thread at exit.
        await Task.Run(async () =>
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private static bool HasKey(HttpRequest request, byte[] expected)
    {
        string? given = request.Headers["X-Api-Key"].FirstOrDefault();
        string? authorization = request.Headers.Authorization.FirstOrDefault();
        if (given is null && authorization is not null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            given = authorization["Bearer ".Length..].Trim();
        return given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), expected);
    }
}
