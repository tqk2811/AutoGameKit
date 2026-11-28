using System.Text.Json;
using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Advisors;

/// <summary>
/// Turns the model's JSON answer (see <see cref="AdvicePrompt.ResponseSchemaJson"/>) into a <see cref="VisionAdvice"/>:
/// tolerates a code fence or text around the object, converts pixel coordinates to 0..1, then runs the actions
/// through <see cref="AgentActionSanitizer"/> (count, waits, keys, text, jump targets) and cuts the explanation.
/// The text is the model's answer, so every result has <see cref="VisionAdvice.ReachedModel"/> true.
/// </summary>
public static class AdviceResponseParser
{
    /// <param name="request">Screen size (pixel to 0..1) and <see cref="VisionAdviceRequest.AvailableNodes"/> (allowed jump targets).</param>
    /// <param name="sanitizer">Null = <see cref="AgentActionSanitizer.Default"/>.</param>
    public static VisionAdvice Parse(string advisorName, string? modelText, VisionAdviceRequest request, AgentActionSanitizer? sanitizer = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        sanitizer ??= AgentActionSanitizer.Default;
        SituationContext context = request.Context;
        string? json = ExtractJsonObject(modelText);
        if (json is null)
            return VisionAdvice.Failed(advisorName, "Advisor answer contains no JSON object.", reachedModel: true);

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            string status = GetString(root, "status") ?? string.Empty;
            string? explanation = sanitizer.TrimExplanation(GetString(root, "explanation"));

            var parsed = new List<AgentAction>();
            if (root.TryGetProperty("actions", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in array.EnumerateArray())
                {
                    AgentAction? action = ParseAction(item, context);
                    if (action is not null)
                        parsed.Add(action);
                }
            }

            IReadOnlyList<AgentAction> actions = sanitizer.Sanitize(parsed, request.AvailableNodes);

            if (status.Equals("give_up", StringComparison.OrdinalIgnoreCase))
                return new VisionAdvice { Status = VisionAdviceStatus.GaveUp, AdvisorName = advisorName, Explanation = explanation };
            if (!status.Equals("resolved", StringComparison.OrdinalIgnoreCase))
                return VisionAdvice.Failed(advisorName, $"Unknown advisor status '{status}'.", reachedModel: true);
            if (actions.Count == 0)
                return new VisionAdvice { Status = VisionAdviceStatus.GaveUp, AdvisorName = advisorName, Explanation = explanation ?? "No usable action." };

            return new VisionAdvice { Status = VisionAdviceStatus.Resolved, AdvisorName = advisorName, Explanation = explanation, Actions = actions };
        }
        catch (JsonException ex)
        {
            return VisionAdvice.Failed(advisorName, "Advisor answer is not valid JSON: " + ex.Message, reachedModel: true);
        }
    }

    /// <summary>The outermost <c>{...}</c> of the text (models sometimes wrap it in a fence or a sentence).</summary>
    internal static string? ExtractJsonObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static AgentAction? ParseAction(JsonElement item, SituationContext context)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;

        AgentActionKind? kind = (GetString(item, "kind") ?? string.Empty).ToLowerInvariant() switch
        {
            "tap" => AgentActionKind.Tap,
            "swipe" => AgentActionKind.Swipe,
            "key" => AgentActionKind.Key,
            "text" => AgentActionKind.Text,
            "wait" => AgentActionKind.Wait,
            "back" => AgentActionKind.Back,
            "home" => AgentActionKind.Home,
            "jump_to_node" => AgentActionKind.JumpToNode,
            _ => null,
        };
        if (kind is null)
            return null;

        // Unusable actions (missing coordinates, unknown key...) are dropped by the sanitizer.
        return new AgentAction
        {
            Kind = kind.Value,
            X = Normalize(GetNumber(item, "x"), context.ScreenWidth),
            Y = Normalize(GetNumber(item, "y"), context.ScreenHeight),
            X2 = Normalize(GetNumber(item, "x2"), context.ScreenWidth),
            Y2 = Normalize(GetNumber(item, "y2"), context.ScreenHeight),
            DurationMs = GetNumber(item, "duration_ms") is double d ? (int)Math.Clamp(d, 0, 60_000) : null,
            Key = GetString(item, "key"),
            Text = GetString(item, "text"),
            NodeId = GetString(item, "node_id"),
        };
    }

    private static double? Normalize(double? pixels, int size)
        => pixels is double p && size > 0 ? Math.Clamp(p / size, 0, 1) : null;

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? GetNumber(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
