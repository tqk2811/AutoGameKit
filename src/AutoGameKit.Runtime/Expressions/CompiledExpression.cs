using System.Globalization;
using System.Text;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime.Expressions;

/// <summary>
/// A parsed condition or value expression. A small, closed language: no method calls, no reflection,
/// no dynamic code; evaluating can only read variables.
/// <list type="bullet">
/// <item>Literals: numbers (<c>12</c>, <c>0.5</c>), strings (<c>'a'</c> or <c>"a"</c>, <c>\</c> escapes), <c>true</c>, <c>false</c>, <c>null</c>.</item>
/// <item>Variables by name, members with a dot: <c>match.x</c>, <c>matches.count</c>, <c>text.length</c>.</item>
/// <item>Operators by precedence: <c>or ||</c>, <c>and &amp;&amp;</c>, <c>== !=</c>, <c>&lt; &lt;= &gt; &gt;=</c>, <c>+ -</c>, <c>* / %</c>, unary <c>not ! -</c>; parentheses.</item>
/// </list>
/// <c>and</c>/<c>or</c> short-circuit; <c>+</c> concatenates when one side is a string.
/// <para>Immutable and thread-safe once parsed.</para>
/// </summary>
public sealed class CompiledExpression
{
    /// <summary>Longest accepted source: bounds parse time.</summary>
    public const int MaxLength = 4096;

    /// <summary>
    /// Deepest syntax tree, every node counted (operators included, so a chain <c>a + a + ...</c> of more than 64
    /// terms is too deep): bounds the stack used by evaluation, which recurses once per tree level.
    /// </summary>
    public const int MaxDepth = 64;

    /// <summary>Most syntax tree nodes (literals, variables, members, operators): bounds evaluation time and memory.</summary>
    public const int MaxNodes = 512;

    private readonly Node _root;

    private CompiledExpression(string source, Node root)
    {
        Source = source;
        _root = root;
    }

    public string Source { get; }

    /// <summary>Parses <paramref name="source"/>; throws <see cref="ExpressionException"/> when invalid.</summary>
    public static CompiledExpression Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaxLength)
            throw new ExpressionException($"Expression is longer than {MaxLength} characters.");
        Parser parser = new(source);
        Node root = parser.ParseAll();
        return new CompiledExpression(source, root);
    }

    /// <summary>Evaluates against <paramref name="variables"/>; throws <see cref="ExpressionException"/> on errors.</summary>
    public object? Evaluate(IVariableReader variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        return _root.Evaluate(variables);
    }

    public bool EvaluateBool(IVariableReader variables) => RuntimeValues.ToBool(Evaluate(variables));

    public override string ToString() => Source;

    private abstract class Node(int depth)
    {
        /// <summary>Levels of the subtree rooted here (1 for a leaf).</summary>
        public int Depth { get; } = depth;

        public abstract object? Evaluate(IVariableReader variables);
    }

    private sealed class Literal(object? value) : Node(1)
    {
        public override object? Evaluate(IVariableReader variables) => value;
    }

    private sealed class Variable(string name) : Node(1)
    {
        public override object? Evaluate(IVariableReader variables)
            => variables.TryGet(name, out object? value) ? value : throw new ExpressionException($"Variable '{name}' is not set.");
    }

    private sealed class Member(Node target, string name) : Node(target.Depth + 1)
    {
        public override object? Evaluate(IVariableReader variables) => RuntimeValues.GetMember(target.Evaluate(variables), name);
    }

    private sealed class Unary(string op, Node operand) : Node(operand.Depth + 1)
    {
        public override object? Evaluate(IVariableReader variables)
        {
            object? value = operand.Evaluate(variables);
            return op == "-"
                ? -(RuntimeValues.ToNumber(value) ?? throw new ExpressionException($"Cannot negate '{RuntimeValues.ToText(value)}'."))
                : !RuntimeValues.ToBool(value);
        }
    }

    private sealed class Binary(string op, Node left, Node right) : Node(Math.Max(left.Depth, right.Depth) + 1)
    {
        public override object? Evaluate(IVariableReader variables)
        {
            switch (op)
            {
                case "and":
                    return RuntimeValues.ToBool(left.Evaluate(variables)) && RuntimeValues.ToBool(right.Evaluate(variables));
                case "or":
                    return RuntimeValues.ToBool(left.Evaluate(variables)) || RuntimeValues.ToBool(right.Evaluate(variables));
            }
            object? a = left.Evaluate(variables);
            object? b = right.Evaluate(variables);
            switch (op)
            {
                case "==":
                    return RuntimeValues.AreEqual(a, b);
                case "!=":
                    return !RuntimeValues.AreEqual(a, b);
                case "<":
                    return RuntimeValues.Compare(a, b) < 0;
                case "<=":
                    return RuntimeValues.Compare(a, b) <= 0;
                case ">":
                    return RuntimeValues.Compare(a, b) > 0;
                case ">=":
                    return RuntimeValues.Compare(a, b) >= 0;
                case "+" when a is string || b is string:
                    return RuntimeValues.ToText(a) + RuntimeValues.ToText(b);
            }
            double x = Number(a);
            double y = Number(b);
            return op switch
            {
                "+" => x + y,
                "-" => x - y,
                "*" => x * y,
                "/" => y == 0 ? throw new ExpressionException("Division by zero.") : x / y,
                "%" => y == 0 ? throw new ExpressionException("Division by zero.") : x % y,
                _ => throw new ExpressionException($"Unknown operator '{op}'."),
            };
        }

        private double Number(object? value)
            => RuntimeValues.ToNumber(value) ?? throw new ExpressionException($"'{op}' needs numbers, got '{RuntimeValues.ToText(value)}'.");
    }

    private enum TokenKind
    {
        Number,
        String,
        Identifier,
        Operator,
        End,
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Position, object? Value = null);

    // Recursive descent; depth is bounded so a hostile input cannot overflow the stack.
    private sealed class Parser
    {
        private readonly string _source;
        private readonly List<Token> _tokens;
        private int _index;
        private int _depth;
        private int _nodes;

        public Parser(string source)
        {
            _source = source;
            _tokens = Tokenize(source);
        }

        public Node ParseAll()
        {
            if (_tokens[0].Kind == TokenKind.End)
                throw new ExpressionException("Expression is empty.");
            Node node = ParseOr();
            if (Current.Kind != TokenKind.End)
                throw Error($"Unexpected '{Current.Text}'");
            return node;
        }

        private Token Current => _tokens[_index];

        private Node ParseOr()
        {
            Node left = ParseAnd();
            while (Accept("or", "||"))
                left = Make(new Binary("or", left, ParseAnd()));
            return left;
        }

        private Node ParseAnd()
        {
            Node left = ParseEquality();
            while (Accept("and", "&&"))
                left = Make(new Binary("and", left, ParseEquality()));
            return left;
        }

        private Node ParseEquality()
        {
            Node left = ParseComparison();
            while (AcceptOperator(out string? op, "==", "!="))
                left = Make(new Binary(op, left, ParseComparison()));
            return left;
        }

        private Node ParseComparison()
        {
            Node left = ParseAdditive();
            while (AcceptOperator(out string? op, "<", "<=", ">", ">="))
                left = Make(new Binary(op, left, ParseAdditive()));
            return left;
        }

        private Node ParseAdditive()
        {
            Node left = ParseMultiplicative();
            while (AcceptOperator(out string? op, "+", "-"))
                left = Make(new Binary(op, left, ParseMultiplicative()));
            return left;
        }

        private Node ParseMultiplicative()
        {
            Node left = ParseUnary();
            while (AcceptOperator(out string? op, "*", "/", "%"))
                left = Make(new Binary(op, left, ParseUnary()));
            return left;
        }

        private Node ParseUnary()
        {
            Enter();
            Node node;
            if (Accept("not", "!"))
                node = Make(new Unary("not", ParseUnary()));
            else if (AcceptOperator(out _, "-"))
                node = Make(new Unary("-", ParseUnary()));
            else
                node = ParsePostfix();
            _depth--;
            return node;
        }

        private Node ParsePostfix()
        {
            Node node = ParsePrimary();
            while (AcceptOperator(out _, "."))
            {
                if (Current.Kind != TokenKind.Identifier)
                    throw Error("Expected a member name after '.'");
                node = Make(new Member(node, Current.Text));
                _index++;
            }
            return node;
        }

        private Node ParsePrimary()
        {
            Token token = Current;
            switch (token.Kind)
            {
                case TokenKind.Number:
                case TokenKind.String:
                    _index++;
                    return Make(new Literal(token.Value));
                case TokenKind.Identifier:
                    _index++;
                    return token.Text switch
                    {
                        "true" => Make(new Literal(true)),
                        "false" => Make(new Literal(false)),
                        "null" => Make(new Literal(null)),
                        "and" or "or" or "not" => throw Error($"Unexpected '{token.Text}'"),
                        _ => Make(new Variable(token.Text)),
                    };
                case TokenKind.Operator when token.Text == "(":
                    _index++;
                    Enter();
                    Node inner = ParseOr();
                    _depth--;
                    if (!AcceptOperator(out _, ")"))
                        throw Error("Expected ')'");
                    return inner;
                case TokenKind.End:
                    throw Error("Unexpected end of expression");
                default:
                    throw Error($"Unexpected '{token.Text}'");
            }
        }

        // Every tree node goes through here: counts it and checks the depth of the tree built so far.
        private Node Make(Node node)
        {
            if (++_nodes > MaxNodes)
                throw Error($"Expression has more than {MaxNodes} parts");
            if (node.Depth > MaxDepth)
                throw Error($"Expression nests deeper than {MaxDepth} levels");
            return node;
        }

        private void Enter()
        {
            if (++_depth > MaxDepth)
                throw Error($"Expression nests deeper than {MaxDepth} levels");
        }

        private bool Accept(string word, string symbol)
        {
            Token token = Current;
            if ((token.Kind == TokenKind.Identifier && token.Text == word) || (token.Kind == TokenKind.Operator && token.Text == symbol))
            {
                _index++;
                return true;
            }
            return false;
        }

        private bool AcceptOperator([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? op, params string[] operators)
        {
            Token token = Current;
            if (token.Kind == TokenKind.Operator && operators.Contains(token.Text))
            {
                _index++;
                op = token.Text;
                return true;
            }
            op = null;
            return false;
        }

        private ExpressionException Error(string message) => new($"{message} at position {Current.Position + 1} in '{_source}'.");

        private static readonly string[] _operators = ["==", "!=", "<=", ">=", "&&", "||", "<", ">", "+", "-", "*", "/", "%", "!", "(", ")", "."];

        private static List<Token> Tokenize(string source)
        {
            List<Token> tokens = [];
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                }
                else if (char.IsAsciiDigit(c))
                {
                    int start = i;
                    while (i < source.Length && (char.IsAsciiDigit(source[i]) || source[i] == '.'))
                        i++;
                    string text = source[start..i];
                    if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
                        throw new ExpressionException($"Invalid number '{text}' at position {start + 1} in '{source}'.");
                    tokens.Add(new Token(TokenKind.Number, text, start, RuntimeValues.Normalize(number)));
                }
                else if (c is '\'' or '"')
                {
                    int start = i++;
                    StringBuilder text = new();
                    while (true)
                    {
                        if (i >= source.Length)
                            throw new ExpressionException($"Unterminated string at position {start + 1} in '{source}'.");
                        char ch = source[i++];
                        if (ch == c)
                            break;
                        if (ch == '\\' && i < source.Length)
                        {
                            char escaped = source[i++];
                            text.Append(escaped switch { 'n' => '\n', 't' => '\t', _ => escaped });
                        }
                        else
                        {
                            text.Append(ch);
                        }
                    }
                    tokens.Add(new Token(TokenKind.String, source[start..i], start, text.ToString()));
                }
                else if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(new Token(TokenKind.Identifier, source[start..i], start));
                }
                else
                {
                    string? op = _operators.FirstOrDefault(x => string.CompareOrdinal(source, i, x, 0, x.Length) == 0);
                    if (op is null)
                        throw new ExpressionException($"Unexpected character '{c}' at position {i + 1} in '{source}'.");
                    tokens.Add(new Token(TokenKind.Operator, op, i));
                    i += op.Length;
                }
            }
            tokens.Add(new Token(TokenKind.End, "", source.Length));
            return tokens;
        }
    }
}
