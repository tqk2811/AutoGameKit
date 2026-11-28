using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Agent.Advisors;

/// <summary>
/// Calls the Claude Messages API directly with an API key (Plan 4: preferred for bots running 24/7): the PNG goes
/// as a base64 image block, the answer is constrained to <see cref="AdvicePrompt.ResponseSchemaJson"/> through
/// structured outputs (<c>output_config.format</c>). Plain HttpClient on purpose (the brief allows it; no SDK dependency).
/// </summary>
public sealed class ClaudeApiVisionAdvisor : IVisionAdvisor
{
    private const string FallbackBeta = "server-side-fallback-2026-07-01";
    private static readonly JsonNode Schema = JsonNode.Parse(AdvicePrompt.ResponseSchemaJson)!;

    private readonly HttpClient _http;
    private readonly ClaudeApiOptions _options;
    private readonly ILogger _logger;

    /// <param name="http">Owned by the caller; its own timeout should be at least <see cref="ClaudeApiOptions.Timeout"/>.</param>
    public ClaudeApiVisionAdvisor(HttpClient http, ClaudeApiOptions options, ILogger<ClaudeApiVisionAdvisor>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.ApiKey))
            throw new ArgumentException("ClaudeApiOptions.ApiKey is empty.", nameof(options));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Name => "claude-api:" + _options.Model;

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Timeout);

        using HttpRequestMessage message = BuildRequest(request);
        try
        {
            // Default ResponseContentRead: the body is read inside SendAsync, under the timeout.
            using HttpResponseMessage response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Claude API returned {Status}", (int)response.StatusCode);
                return VisionAdvice.Failed(Name, $"Claude API HTTP {(int)response.StatusCode}: {Truncate(ReadErrorMessage(body))}");
            }

            return ParseResponse(body, request.Context);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return VisionAdvice.Failed(Name, $"Claude API did not answer within {_options.Timeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Claude API call failed");
            return VisionAdvice.Failed(Name, "Claude API call failed: " + ex.Message);
        }
    }

    internal HttpRequestMessage BuildRequest(VisionAdviceRequest request)
    {
        var outputConfig = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = Schema.DeepClone() } };
        if (_options.Effort is not null)
            outputConfig["effort"] = _options.Effort;

        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["max_tokens"] = _options.MaxTokens,
            ["system"] = AdvicePrompt.SystemPrompt,
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject
                            {
                                ["type"] = "base64",
                                ["media_type"] = "image/png",
                                ["data"] = Convert.ToBase64String(request.ImagePng.Span),
                            },
                        },
                        new JsonObject { ["type"] = "text", ["text"] = AdvicePrompt.BuildUserText(request) },
                    },
                },
            },
            ["output_config"] = outputConfig,
        };
        if (_options.UseServerSideFallback)
            body["fallbacks"] = "default";

        var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_options.BaseAddress, "v1/messages"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        message.Headers.Add("x-api-key", _options.ApiKey);
        message.Headers.Add("anthropic-version", _options.ApiVersion);
        if (_options.UseServerSideFallback)
            message.Headers.Add("anthropic-beta", FallbackBeta);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    internal VisionAdvice ParseResponse(string body, SituationContext context)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            string? stopReason = root.TryGetProperty("stop_reason", out JsonElement stop) ? stop.GetString() : null;
            if (stopReason == "refusal")
                return VisionAdvice.Failed(Name, "Claude declined the request (stop_reason refusal).");
            if (stopReason == "max_tokens")
                return VisionAdvice.Failed(Name, "Claude answer was cut at max_tokens.");

            var text = new StringBuilder();
            if (root.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement block in content.EnumerateArray())
                {
                    if (block.TryGetProperty("type", out JsonElement type) && type.GetString() == "text")
                        text.Append(block.GetProperty("text").GetString());
                }
            }

            return AdviceResponseParser.Parse(Name, text.ToString(), context);
        }
        catch (JsonException ex)
        {
            return VisionAdvice.Failed(Name, "Claude API body is not JSON: " + ex.Message);
        }
    }

    private static string ReadErrorMessage(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out JsonElement error) && error.TryGetProperty("message", out JsonElement message))
                return message.GetString() ?? body;
        }
        catch (JsonException)
        {
        }
        return body;
    }

    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500] + "...";
}
