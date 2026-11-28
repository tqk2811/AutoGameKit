using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Enums;

namespace AutoGameKit.Graph.Validation.Helpers;

/// <summary>Checks JSON values against parameter and variable kinds.</summary>
public static partial class ParameterValues
{
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierRegex();

    public static bool IsIdentifier(string? name) => name is not null && IdentifierRegex().IsMatch(name);

    /// <summary>Kind used to check the default value of a variable of <paramref name="type"/>.</summary>
    public static ParameterKind ToParameterKind(VariableType type) => type switch
    {
        VariableType.String => ParameterKind.String,
        VariableType.Integer => ParameterKind.Integer,
        VariableType.Number => ParameterKind.Number,
        VariableType.Boolean => ParameterKind.Boolean,
        VariableType.Point => ParameterKind.Point,
        VariableType.Region => ParameterKind.Region,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown variable type."),
    };

    /// <summary>
    /// Returns why <paramref name="value"/> does not fit <paramref name="definition"/>, or null when it
    /// fits. A null value means "not set" and is checked elsewhere.
    /// </summary>
    public static string? Check(ParameterDefinition definition, JsonNode value)
        => Check(definition.Kind, value, definition.EnumValues);

    public static string? Check(ParameterKind kind, JsonNode value, IReadOnlyList<string>? enumValues = null)
    {
        switch (kind)
        {
            case ParameterKind.String:
            case ParameterKind.Expression:
                return TryGetString(value, out _) ? null : "expected a string";
            case ParameterKind.Template:
            case ParameterKind.Module:
                return TryGetString(value, out string? text) && !string.IsNullOrWhiteSpace(text) ? null : "expected a non-empty string";
            case ParameterKind.Variable:
                return TryGetString(value, out string? name) && IsIdentifier(name) ? null : "expected a variable name";
            case ParameterKind.Integer:
                return IsInteger(value, out _) ? null : "expected an integer";
            case ParameterKind.Duration:
                return IsInteger(value, out double ms) && ms >= 0 ? null : "expected a non-negative integer (milliseconds)";
            case ParameterKind.Number:
                return value.GetValueKind() == JsonValueKind.Number ? null : "expected a number";
            case ParameterKind.Boolean:
                return value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? null : "expected true or false";
            case ParameterKind.Enum:
                return TryGetString(value, out string? item) && enumValues is not null && enumValues.Contains(item, StringComparer.Ordinal)
                    ? null
                    : $"expected one of: {string.Join(", ", enumValues ?? [])}";
            case ParameterKind.Point:
                return HasIntegers(value, "x", "y") ? null : "expected {\"x\", \"y\"} integers";
            case ParameterKind.Region:
                return HasIntegers(value, "x", "y", "width", "height")
                    && IsInteger(value["width"]!, out double width) && width > 0
                    && IsInteger(value["height"]!, out double height) && height > 0
                    ? null
                    : "expected {\"x\", \"y\", \"width\", \"height\"} integers with positive size";
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown parameter kind.");
        }
    }

    private static bool TryGetString(JsonNode value, out string? text)
    {
        text = null;
        return value.GetValueKind() == JsonValueKind.String && value.AsValue().TryGetValue(out text);
    }

    private static bool IsInteger(JsonNode value, out double number)
    {
        number = 0;
        // Through the JSON text: TryGetValue<double> fails for values created from int/long in code.
        return value.GetValueKind() == JsonValueKind.Number
            && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && Math.Floor(number) == number
            && Math.Abs(number) <= long.MaxValue;
    }

    private static bool HasIntegers(JsonNode value, params string[] names)
        => value is JsonObject obj && names.All(x => obj[x] is JsonNode item && IsInteger(item, out _));
}
