using System.Collections;
using System.Drawing;
using System.Globalization;
using System.Text.Json;
using AutoGameKit.Runtime.Expressions;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Helpers;

/// <summary>
/// Conversions between the values a session keeps in variables and what expressions and commands need.
/// Variable values are: null, <see cref="bool"/>, <see cref="long"/>, <see cref="double"/>, <see cref="string"/>,
/// <see cref="Point"/>, <see cref="Rectangle"/>, <see cref="MatchResult"/>, or a list of them.
/// </summary>
public static class RuntimeValues
{
    /// <summary>Converts a JSON value (variable default, parameter) to a variable value.</summary>
    public static object? FromJson(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Number:
                return value.TryGetInt64(out long integer) ? integer : value.GetDouble();
            case JsonValueKind.Array:
                return value.EnumerateArray().Select(FromJson).ToList();
            case JsonValueKind.Object:
                if (TryGetInt(value, "x", out int x) && TryGetInt(value, "y", out int y))
                {
                    if (TryGetInt(value, "width", out int width) && TryGetInt(value, "height", out int height))
                        return new Rectangle(x, y, width, height);
                    return new Point(x, y);
                }
                return value.Clone();
            default:
                return null;
        }
    }

    /// <summary>Number value of numbers, numeric strings and booleans; null otherwise.</summary>
    public static double? ToNumber(object? value) => value switch
    {
        double d => d,
        long l => l,
        int i => i,
        float f => f,
        decimal m => (double)m,
        bool b => b ? 1 : 0,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
        _ => null,
    };

    /// <summary>Truth value: false for null, false, 0 and the empty string or list.</summary>
    public static bool ToBool(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        ICollection c => c.Count > 0,
        _ when ToNumber(value) is double d => d != 0,
        _ => true,
    };

    /// <summary>Text of a value for logs, OCR comparisons and string concatenation (invariant culture).</summary>
    public static string ToText(object? value) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        Point p => $"{p.X},{p.Y}",
        Rectangle r => $"{r.X},{r.Y},{r.Width},{r.Height}",
        MatchResult m => $"{m.Center.X},{m.Center.Y} ({m.Score.ToString("0.###", CultureInfo.InvariantCulture)})",
        IEnumerable e => "[" + string.Join(", ", e.Cast<object?>().Select(ToText)) + "]",
        _ => value.ToString() ?? "",
    };

    /// <summary>Equality used by <c>==</c>: numeric when both sides are numbers (or numeric strings), else ordinal.</summary>
    public static bool AreEqual(object? left, object? right)
    {
        if (left is null || right is null)
            return left is null && right is null;
        if (left is bool lb && right is bool rb)
            return lb == rb;
        if (IsNumber(left) || IsNumber(right))
            return ToNumber(left) is double a && ToNumber(right) is double b && a == b;
        if (left is string ls && right is string rs)
            return string.Equals(ls, rs, StringComparison.Ordinal);
        return Equals(left, right);
    }

    /// <summary>Ordering used by <c>&lt;</c>, <c>&gt;</c>...: numeric when both are numbers, ordinal for two strings.</summary>
    public static int Compare(object? left, object? right)
    {
        if (left is string ls && right is string rs && !(IsNumber(left) || IsNumber(right)))
            return string.CompareOrdinal(ls, rs);
        if (ToNumber(left) is double a && ToNumber(right) is double b)
            return a.CompareTo(b);
        throw new ExpressionException($"Cannot compare {Describe(left)} with {Describe(right)}.");
    }

    /// <summary>Member of a value: <c>x</c>/<c>y</c> of points and matches, <c>width</c>, <c>count</c>, <c>length</c>...</summary>
    public static object? GetMember(object? value, string member)
    {
        object? result = (value, member.ToLowerInvariant()) switch
        {
            (Point p, "x") => (long)p.X,
            (Point p, "y") => (long)p.Y,
            (Rectangle r, "x" or "left") => (long)r.X,
            (Rectangle r, "y" or "top") => (long)r.Y,
            (Rectangle r, "width") => (long)r.Width,
            (Rectangle r, "height") => (long)r.Height,
            (MatchResult m, "x") => (long)m.Center.X,
            (MatchResult m, "y") => (long)m.Center.Y,
            (MatchResult m, "left") => (long)m.Bounds.X,
            (MatchResult m, "top") => (long)m.Bounds.Y,
            (MatchResult m, "width") => (long)m.Bounds.Width,
            (MatchResult m, "height") => (long)m.Bounds.Height,
            (MatchResult m, "score") => m.Score,
            (string s, "length") => (long)s.Length,
            (ICollection c, "count" or "length") => (long)c.Count,
            _ => _missing,
        };
        return ReferenceEquals(result, _missing)
            ? throw new ExpressionException($"{Describe(value)} has no member '{member}'.")
            : result;
    }

    /// <summary>Point of a value: a point, the center of a region or of a match; null otherwise.</summary>
    public static Point? ToPoint(object? value) => value switch
    {
        Point p => p,
        Rectangle r => new Point(r.X + r.Width / 2, r.Y + r.Height / 2),
        MatchResult m => m.Center,
        _ => null,
    };

    /// <summary>Normalizes a computed value before storing it: whole doubles become longs.</summary>
    public static object? Normalize(object? value) => value switch
    {
        double d when Math.Floor(d) == d && Math.Abs(d) < 9e15 => (long)d,
        int i => (long)i,
        float f => Normalize((double)f),
        _ => value,
    };

    private static readonly object _missing = new();

    private static bool IsNumber(object? value) => value is double or long or int or float or decimal;

    private static string Describe(object? value) => value is null ? "null" : $"'{ToText(value)}' ({value.GetType().Name})";

    private static bool TryGetInt(JsonElement value, string name, out int result)
    {
        result = 0;
        return value.TryGetProperty(name, out JsonElement item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out result);
    }
}
