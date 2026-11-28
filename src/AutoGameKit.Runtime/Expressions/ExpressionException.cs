namespace AutoGameKit.Runtime.Expressions;

/// <summary>An expression that does not parse, or fails while evaluating (unknown variable, wrong type).</summary>
public sealed class ExpressionException : Exception
{
    public ExpressionException(string message) : base(message)
    {
    }
}
