using System.Collections.Concurrent;
using System.Text;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime.Expressions;

/// <summary>
/// Parses expressions once and caches them (the same node runs many times in loops and on many devices).
/// Thread-safe. See <see cref="CompiledExpression"/> for the language.
/// </summary>
public sealed class ExpressionEvaluator
{
    /// <summary>Above this many cached expressions the cache starts over, so it cannot grow without bound.</summary>
    public const int MaxCached = 4096;

    private readonly ConcurrentDictionary<string, CompiledExpression> _cache = new(StringComparer.Ordinal);

    public CompiledExpression Compile(string source)
    {
        if (_cache.TryGetValue(source, out CompiledExpression? cached))
            return cached;
        CompiledExpression compiled = CompiledExpression.Parse(source);
        if (_cache.Count >= MaxCached)
            _cache.Clear();
        return _cache.GetOrAdd(source, compiled);
    }

    public object? Evaluate(string source, IVariableReader variables) => Compile(source).Evaluate(variables);

    public bool EvaluateBool(string source, IVariableReader variables) => Compile(source).EvaluateBool(variables);

    /// <summary>The expressions inside the <c>${...}</c> of <paramref name="text"/>; throws when a <c>}</c> is missing.</summary>
    public static IReadOnlyList<string> GetPlaceholders(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> result = [];
        int i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, "$${", 0, 3) == 0)
            {
                i += 3;
            }
            else if (string.CompareOrdinal(text, i, "${", 0, 2) == 0)
            {
                int end = text.IndexOf('}', i + 2);
                if (end < 0)
                    throw new ExpressionException($"Missing '}}' after position {i + 1} in '{text}'.");
                result.Add(text[(i + 2)..end]);
                i = end + 1;
            }
            else
            {
                i++;
            }
        }
        return result;
    }

    /// <summary>
    /// Replaces every <c>${expression}</c> in <paramref name="text"/> with its value as text; <c>$${</c> writes a literal <c>${</c>.
    /// </summary>
    public string Interpolate(string text, IVariableReader variables)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains("${", StringComparison.Ordinal))
            return text;
        StringBuilder result = new(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, "$${", 0, 3) == 0)
            {
                result.Append("${");
                i += 3;
                continue;
            }
            if (string.CompareOrdinal(text, i, "${", 0, 2) == 0)
            {
                int end = text.IndexOf('}', i + 2);
                if (end < 0)
                    throw new ExpressionException($"Missing '}}' after position {i + 1} in '{text}'.");
                result.Append(RuntimeValues.ToText(Evaluate(text[(i + 2)..end], variables)));
                i = end + 1;
                continue;
            }
            result.Append(text[i++]);
        }
        return result.ToString();
    }
}
