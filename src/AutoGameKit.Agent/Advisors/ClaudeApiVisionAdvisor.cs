using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Agent.Advisors;

/// <summary>
/// Calls the Claude Messages API through the official <c>Anthropic</c> SDK (Plan 4: preferred for bots running 24/7):
/// the PNG goes as a base64 image block, the answer is constrained to <see cref="AdvicePrompt.ResponseSchemaJson"/>
/// through structured outputs (<c>output_config.format</c>), effort is set explicitly, and by default a policy
/// decline is re-served by the server-side fallback (<c>fallbacks: "default"</c>, beta endpoint). A
/// <c>stop_reason</c> of <c>refusal</c> that survives the fallback is <see cref="Enums.VisionAdviceStatus.Failed"/>.
/// No sampling parameters (temperature/top_p) are sent.
/// <para>Owns its <see cref="AnthropicClient"/> (disposed with the advisor); an <see cref="HttpClient"/> passed in stays the caller's.</para>
/// </summary>
public sealed class ClaudeApiVisionAdvisor : IVisionAdvisor, IDisposable
{
    private static readonly IReadOnlyDictionary<string, JsonElement> Schema = ReadSchema();

    private readonly IAnthropicClient _client;

    /// <summary>
    /// The client built here, holding the SDK's own HttpClient. Disposing a client disposes the HttpClient in its
    /// options, so only this one is disposed: <see cref="_client"/> may carry the caller's HttpClient.
    /// </summary>
    private readonly AnthropicClient _ownedClient;
    private readonly ClaudeApiOptions _options;
    private readonly ILogger _logger;
    private readonly AgentActionSanitizer _sanitizer;

    /// <param name="http">
    /// Optional transport (tests, proxies); owned by the caller. Null = the SDK's own. Its own <see cref="HttpClient.Timeout"/>
    /// (100 s by default) should be infinite or above <see cref="ClaudeApiOptions.Timeout"/>, the SDK times the call itself.
    /// </param>
    /// <param name="sanitizer">Null = <see cref="AgentActionSanitizer.Default"/>.</param>
    public ClaudeApiVisionAdvisor(
        ClaudeApiOptions options,
        HttpClient? http = null,
        ILogger<ClaudeApiVisionAdvisor>? logger = null,
        AgentActionSanitizer? sanitizer = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.ApiKey))
            throw new ArgumentException("ClaudeApiOptions.ApiKey is empty.", nameof(options));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _sanitizer = sanitizer ?? AgentActionSanitizer.Default;

        _client = _ownedClient = new AnthropicClient
        {
            ApiKey = options.ApiKey,
            Timeout = options.Timeout,
            MaxRetries = options.MaxRetries,
        };
        if (options.BaseAddress is not null)
            _client = _client.WithOptions(x => x with { BaseUrl = options.BaseAddress.ToString().TrimEnd('/') });
        if (http is not null)
            _client = _client.WithOptions(x => x with { HttpClient = http });
    }

    public string Name => "claude-api:" + _options.Model;

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        MessageCreateParams parameters = BuildParams(request);
        try
        {
            BetaMessage response = await _client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);
            return ParseResponse(response, request);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The request was sent: the model may have run (and been billed) before the timeout.
            return VisionAdvice.Failed(Name, $"Claude API did not answer within {_options.Timeout.TotalSeconds:0} s.", reachedModel: true);
        }
        catch (AnthropicApiException ex)
        {
            _logger.LogWarning("Claude API returned {Status}", (int)ex.StatusCode);
            return VisionAdvice.Failed(Name, $"Claude API HTTP {(int)ex.StatusCode}: {Truncate(ex.Message)}", reachedModel: false);
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException)
        {
            _logger.LogWarning("Claude API call failed: {Error}", ex.GetType().Name);
            return VisionAdvice.Failed(Name, "Claude API call failed: " + Truncate(ex.Message), reachedModel: false);
        }
    }

    internal MessageCreateParams BuildParams(VisionAdviceRequest request)
    {
        var content = new List<BetaContentBlockParam>
        {
            new BetaImageBlockParam
            {
                Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(request.ImagePng.Span), MediaType = MediaType.ImagePng },
            },
            new BetaTextBlockParam { Text = AdvicePrompt.BuildUserText(request) },
        };

        var parameters = new MessageCreateParams
        {
            Model = _options.Model,
            MaxTokens = _options.MaxTokens,
            System = AdvicePrompt.SystemPrompt,
            Messages = [new BetaUserMessageParam { Content = content }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = _options.Effort,
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },
        };
        if (_options.UseServerSideFallback)
            parameters = parameters with { Betas = [AnthropicBeta.ServerSideFallback2026_07_01], Fallbacks = new Default() };
        return parameters;
    }

    internal VisionAdvice ParseResponse(BetaMessage response, VisionAdviceRequest request)
    {
        string? stopReason = response.StopReason?.Raw();
        if (stopReason == "refusal")
        {
            string detail = response.StopDetails?.Explanation is { Length: > 0 } explanation ? ": " + Truncate(explanation) : ".";
            return VisionAdvice.Failed(Name, "Claude declined the request (stop_reason refusal)" + detail, reachedModel: true);
        }
        if (stopReason == "max_tokens")
            return VisionAdvice.Failed(Name, "Claude answer was cut at max_tokens.", reachedModel: true);

        var text = new StringBuilder();
        foreach (BetaContentBlock block in response.Content)
        {
            if (block.TryPickText(out BetaTextBlock? textBlock))
                text.Append(textBlock.Text);
        }

        return AdviceResponseParser.Parse(Name, text.ToString(), request, _sanitizer);
    }

    public void Dispose() => _ownedClient.Dispose();

    private static IReadOnlyDictionary<string, JsonElement> ReadSchema()
    {
        using JsonDocument document = JsonDocument.Parse(AdvicePrompt.ResponseSchemaJson);
        return document.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
    }

    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500] + "...";
}
