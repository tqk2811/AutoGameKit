using System.Globalization;
using System.Text.Json;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Helpers;

namespace AutoGameKit.Editor.Helpers;

/// <summary>
/// Text shown in the property panel for a parameter value, and back. Points are written <c>x,y</c> and regions
/// <c>x,y,width,height</c>; empty text means "not set" (the parameter is removed).
/// </summary>
public static class ParameterText
{
    public static string Format(ParameterKind kind, JsonElement? value)
    {
        if (value is not JsonElement element)
            return "";
        switch (kind)
        {
            case ParameterKind.Point when element.ValueKind == JsonValueKind.Object:
                return $"{Raw(element, "x")},{Raw(element, "y")}";
            case ParameterKind.Region when element.ValueKind == JsonValueKind.Object:
                return $"{Raw(element, "x")},{Raw(element, "y")},{Raw(element, "width")},{Raw(element, "height")}";
            default:
                return element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString() ?? "",
                    JsonValueKind.Null or JsonValueKind.Undefined => "",
                    _ => element.GetRawText(),
                };
        }
    }

    /// <summary>False with an error message when <paramref name="text"/> does not fit <paramref name="kind"/>.</summary>
    public static bool TryParse(ParameterKind kind, string? text, out JsonElement? value, out string? error)
    {
        value = null;
        error = null;
        text = text?.Trim() ?? "";
        if (text.Length == 0)
            return true;
        switch (kind)
        {
            case ParameterKind.Integer:
            case ParameterKind.Duration:
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
                {
                    value = JsonValues.From(integer);
                    return true;
                }
                error = kind == ParameterKind.Duration ? "expected milliseconds (integer)" : "expected an integer";
                return false;
            case ParameterKind.Number:
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                {
                    value = JsonValues.From(number);
                    return true;
                }
                error = "expected a number (use '.' for decimals)";
                return false;
            case ParameterKind.Boolean:
                if (bool.TryParse(text, out bool flag))
                {
                    value = JsonValues.From(flag);
                    return true;
                }
                error = "expected true or false";
                return false;
            case ParameterKind.Point:
                if (TryParseIntegers(text, 2, out long[] point))
                {
                    value = JsonValues.From(new { x = point[0], y = point[1] });
                    return true;
                }
                error = "expected x,y";
                return false;
            case ParameterKind.Region:
                if (TryParseIntegers(text, 4, out long[] region))
                {
                    value = JsonValues.From(new { x = region[0], y = region[1], width = region[2], height = region[3] });
                    return true;
                }
                error = "expected x,y,width,height";
                return false;
            default:
                value = JsonValues.From(text);
                return true;
        }
    }

    private static string Raw(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement item) ? item.GetRawText() : "?";

    private static bool TryParseIntegers(string text, int count, out long[] numbers)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        numbers = new long[count];
        if (parts.Length != count)
            return false;
        for (int i = 0; i < count; i++)
        {
            if (!long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }
        return true;
    }
}
