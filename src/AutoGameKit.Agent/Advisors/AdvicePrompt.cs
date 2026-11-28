using System.Text;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Advisors;

/// <summary>Prompt and answer schema shared by every advisor, so all of them are parsed by <see cref="AdviceResponseParser"/>.</summary>
public static class AdvicePrompt
{
    /// <summary>JSON Schema of the answer (used as structured output by the API advisor, quoted in the CLI prompts).</summary>
    public const string ResponseSchemaJson = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["status", "explanation", "actions"],
          "properties": {
            "status": { "type": "string", "enum": ["resolved", "give_up"] },
            "explanation": { "type": "string" },
            "actions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["kind", "x", "y", "x2", "y2", "duration_ms", "key", "text", "node_id"],
                "properties": {
                  "kind": { "type": "string", "enum": ["tap", "swipe", "key", "text", "wait", "back", "home", "jump_to_node"] },
                  "x": { "type": ["integer", "null"] },
                  "y": { "type": ["integer", "null"] },
                  "x2": { "type": ["integer", "null"] },
                  "y2": { "type": ["integer", "null"] },
                  "duration_ms": { "type": ["integer", "null"] },
                  "key": { "type": ["string", "null"] },
                  "text": { "type": ["string", "null"] },
                  "node_id": { "type": ["string", "null"] }
                }
              }
            }
          }
        }
        """;

    public const string SystemPrompt =
        "You help a game automation bot that is stuck on an unexpected screen (popup, dialog, ad, error). "
        + "Look at the screenshot and give the shortest sequence of input actions that gets the game back to normal play "
        + "so the script can continue. Coordinates are integer pixels of the screenshot, origin top-left. "
        + "Never buy anything, never spend premium currency, never accept terms you cannot read, never log out. "
        + "If no safe action exists, answer status \"give_up\" with an empty action list and explain why.";

    /// <summary>The user message: context of the run and the answer format.</summary>
    public static string BuildUserText(VisionAdviceRequest request, string? imagePath = null)
    {
        SituationContext context = request.Context;
        var text = new StringBuilder();
        if (imagePath is not null)
            text.AppendLine($"The screenshot is the PNG file at: {imagePath}");
        text.AppendLine($"Screenshot size: {context.ScreenWidth}x{context.ScreenHeight} pixels.");
        if (context.GameId is not null)
            text.AppendLine($"Game: {context.GameId}");
        text.AppendLine($"Script project: {context.ProjectId}");
        if (context.ModuleId is not null)
            text.AppendLine($"Current module: {context.ModuleId}");
        if (context.NodeId is not null)
            text.AppendLine($"Current node: {context.NodeId}");
        if (!string.IsNullOrWhiteSpace(request.Goal))
            text.AppendLine($"The script was trying to: {request.Goal}");
        if (request.RecentHistory is { Count: > 0 } history)
        {
            text.AppendLine("Recent steps (oldest first):");
            foreach (string step in history)
                text.AppendLine("- " + step);
        }
        if (request.AvailableNodes is { Count: > 0 } nodes)
            text.AppendLine("Nodes you may jump to with kind jump_to_node: " + string.Join(", ", nodes));

        text.AppendLine();
        text.AppendLine("Action kinds: tap (x,y), swipe (x,y to x2,y2, duration_ms), key (key name such as Enter, Escape), text (text), wait (duration_ms), back, home, jump_to_node (node_id). Unused fields are null.");
        text.AppendLine("Answer with ONLY one JSON object matching this JSON Schema, no prose, no code fence:");
        text.AppendLine(ResponseSchemaJson);
        return text.ToString();
    }
}
