using System.Net;
using System.Security.Cryptography;
using System.Text;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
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
/// (<c>Authorization: Bearer &lt;key&gt;</c> or <c>X-Api-Key</c>; accepted when either one is right). A key set for
/// localhost is checked too.</item>
/// <item>On loopback, requests whose <c>Host</c> is not a loopback name, or whose <c>Origin</c> (when sent) is not a
/// loopback origin, get 403: a web page cannot reach the server through DNS rebinding. The port is not compared: a
/// page served from any <c>localhost:&lt;port&gt;</c> (another local app or dev server) is accepted, so on shared
/// machines set an API key. ModelContextProtocol.AspNetCore
/// 2.4.0 does not check either header itself. A missing <c>Origin</c> is allowed (CLI clients do not send it).</item>
/// <item>Run tools (<see cref="RunTools"/>) only run on devices allowed by <see cref="McpRunPolicy"/>, and are not
/// offered outside localhost unless <see cref="EditorSettings.McpRunOutsideLocalhost"/> is on.</item>
/// <item>Owns the web host it starts; does not own the session or the run controller.</item>
/// </list>
/// </summary>
public sealed class McpServerHost : IAsyncDisposable
{
    public const string EndpointPath = "/mcp";

    private readonly EditorSession _session;
    private readonly RunController? _runs;
    private readonly Func<EditorSettings> _settings;
    private readonly ILoggerFactory? _loggerFactory;
    private WebApplication? _app;

    /// <param name="runs">Null = no run tools (tests).</param>
    /// <param name="settings">Current settings (MCP run permissions); null = defaults.</param>
    public McpServerHost(EditorSession session, RunController? runs, Func<EditorSettings>? settings = null,
        ILoggerFactory? loggerFactory = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _runs = runs;
        _settings = settings ?? (() => new EditorSettings());
        _loggerFactory = loggerFactory;
    }

    /// <summary>Endpoint URL once started (with the real port when 0 was asked); null when stopped.</summary>
    public Uri? Endpoint { get; private set; }

    public bool IsRunning => _app is not null;

    /// <summary>
    /// Tests only: socket address actually bound, while every rule still follows the address passed to
    /// <see cref="StartAsync"/>. Lets tests cover the outside-localhost rules on 127.0.0.1, so a test run
    /// never opens a port to the network (and never raises a Windows Firewall prompt).
    /// </summary>
    internal IPAddress? TestBindAddress { get; init; }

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
        IPAddress ip = TestBindAddress
            ?? (string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase) ? IPAddress.Loopback : IPAddress.Parse(address));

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
        // Run tools drive a real device: outside localhost only when the user turned that on explicitly.
        if (_runs is not null && (loopback || _settings().McpRunOutsideLocalhost))
        {
            builder.Services.AddSingleton(_runs);
            builder.Services.AddSingleton(new McpRunPolicy(_settings, _runs));
            mcp.WithTools<RunTools>();
        }

        WebApplication app = builder.Build();
        if (loopback)
        {
            app.Use(async (context, next) =>
            {
                if (!IsLoopbackRequest(context.Request))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await next(context);
            });
        }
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
        // The address really bound (0.0.0.0 stays 0.0.0.0: the server is reachable from the network, not only localhost).
        Uri baseUri = bound is null ? new Uri($"http://{ip}:{port}") : new Uri(bound);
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

    /// <summary>Host is localhost / 127.0.0.1 / [::1] (any port) and Origin, when present, is a loopback http(s) origin.</summary>
    internal static bool IsLoopbackRequest(HttpRequest request)
    {
        if (!IsLoopbackHostName(request.Host.Host))
            return false;
        string? origin = request.Headers.Origin.FirstOrDefault();
        if (origin is null)
            return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && IsLoopbackHostName(uri.Host);
    }

    private static bool IsLoopbackHostName(string? host)
    {
        if (string.IsNullOrEmpty(host))
            return false;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;
        string bare = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        return IPAddress.TryParse(bare, out IPAddress? ip) && IPAddress.IsLoopback(ip);
    }

    /// <summary>True when <c>X-Api-Key</c> or the <c>Authorization: Bearer</c> token matches (either one is enough).</summary>
    private static bool HasKey(HttpRequest request, byte[] expected)
    {
        string? apiKey = request.Headers["X-Api-Key"].FirstOrDefault();
        string? authorization = request.Headers.Authorization.FirstOrDefault();
        string? bearer = authorization is not null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : null;
        return Matches(apiKey, expected) | Matches(bearer, expected);
    }

    private static bool Matches(string? given, byte[] expected)
        => given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), expected);
}
