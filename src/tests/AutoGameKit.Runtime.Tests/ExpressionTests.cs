using System.Drawing;
using AutoGameKit.Runtime.Expressions;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Tests;

public class ExpressionTests
{
    private readonly ExpressionEvaluator _evaluator = new();
    private readonly VariableScope _variables = new();

    public ExpressionTests()
    {
        _variables.Set("count", 3);
        _variables.Set("name", "boss");
        _variables.Set("done", false);
        _variables.Set("ratio", 0.5);
        _variables.Set("match", new MatchResult(new Rectangle(10, 20, 30, 40), 0.95, 1));
        _variables.Set("list", new List<object?> { 1L, 2L });
    }

    [Theory]
    [InlineData("count == 3", true)]
    [InlineData("count != 3", false)]
    [InlineData("count >= 3 and not done", true)]
    [InlineData("count > 3 or done", false)]
    [InlineData("count > 3 || !done", true)]
    [InlineData("count < 10 && ratio <= 0.5", true)]
    [InlineData("name == 'boss'", true)]
    [InlineData("name == \"Boss\"", false)]
    [InlineData("name < 'zzz'", true)]
    [InlineData("'3' == count", true)]
    [InlineData("(count + 1) * 2 == 8", true)]
    [InlineData("count % 2 == 1", true)]
    [InlineData("-count == 0 - 3", true)]
    [InlineData("match.x == 25 and match.y == 40", true)]
    [InlineData("match.score > 0.9", true)]
    [InlineData("list.count == 2", true)]
    [InlineData("name.length == 4", true)]
    [InlineData("null == null", true)]
    [InlineData("done == null", false)]
    [InlineData("not (count == 3)", false)]
    public void EvaluateBool(string expression, bool expected)
        => Assert.Equal(expected, _evaluator.EvaluateBool(expression, _variables));

    [Fact]
    public void Evaluate_ConcatenatesWithStrings_AndKeepsNumbers()
    {
        Assert.Equal("boss3", _evaluator.Evaluate("name + count", _variables));
        Assert.Equal(1.5, _evaluator.Evaluate("ratio * count", _variables));
    }

    [Fact]
    public void AndOr_ShortCircuit_SoTheRightSideIsNotEvaluated()
    {
        Assert.False(_evaluator.EvaluateBool("done and missing > 1", _variables));
        Assert.True(_evaluator.EvaluateBool("count == 3 or missing > 1", _variables));
    }

    [Theory]
    [InlineData("")]
    [InlineData("count ==")]
    [InlineData("(count")]
    [InlineData("count = 3")]
    [InlineData("'open")]
    [InlineData("count 3")]
    [InlineData("System.IO.File.Delete('x')(1)")]
    [InlineData("a.")]
    [InlineData("1.2.3")]
    public void Parse_Invalid_Throws(string expression)
        => Assert.Throws<ExpressionException>(() => CompiledExpression.Parse(expression));

    [Fact]
    public void Parse_TooDeep_Throws()
        => Assert.Throws<ExpressionException>(() => CompiledExpression.Parse(new string('(', 100) + "1" + new string(')', 100)));

    [Theory]
    [InlineData("missing == 1")]
    [InlineData("count / 0")]
    [InlineData("name > 3")]
    [InlineData("count.x")]
    [InlineData("name * 2")]
    public void Evaluate_Errors_Throw(string expression)
        => Assert.Throws<ExpressionException>(() => _evaluator.Evaluate(expression, _variables));

    [Fact]
    public void Interpolate_ReplacesPlaceholders()
    {
        Assert.Equal("boss has 4 hp, ${x}", _evaluator.Interpolate("${name} has ${count + 1} hp, $${x}", _variables));
        Assert.Throws<ExpressionException>(() => _evaluator.Interpolate("${name", _variables));
    }

    [Fact]
    public void VariableScope_LocalsShadowGlobals_AndSetWritesWhereTheNameLives()
    {
        VariableScope local = new(_variables);
        local.Set("count", 10);
        Assert.Equal(10L, _variables.Get("count"));

        VariableScope shadow = new(_variables, [new Graph.Models.VariableDefinition { Name = "count" }]);
        shadow.Set("count", 99);
        Assert.Equal(99L, shadow.Get("count"));
        Assert.Equal(10L, _variables.Get("count"));

        shadow.Set("fresh", 1);
        Assert.False(_variables.Contains("fresh"));
        Assert.Equal(99L, shadow.Snapshot()["count"]);
    }

    [Fact]
    public void ALongOperatorChain_IsRefused_AsTooDeep()
    {
        // Left-associative: 65 terms make a tree 65 levels deep, which evaluation would recurse through.
        string ok = string.Join(" + ", Enumerable.Repeat("1", 64));
        string tooDeep = string.Join(" + ", Enumerable.Repeat("1", 65));

        Assert.Equal(64.0, CompiledExpression.Parse(ok).Evaluate(_variables));
        ExpressionException error = Assert.Throws<ExpressionException>(() => CompiledExpression.Parse(tooDeep));
        Assert.Contains("deeper than 64", error.Message);
    }

    [Fact]
    public void TooManyParts_AreRefused_EvenWhenShallow()
    {
        // 9 groups of 32 terms: about 41 levels deep but 575 nodes.
        string group = "(" + string.Join("+", Enumerable.Repeat("1", 32)) + ")";
        string wide = string.Join("+", Enumerable.Repeat(group, 9));

        ExpressionException error = Assert.Throws<ExpressionException>(() => CompiledExpression.Parse(wide));
        Assert.Contains("more than 512 parts", error.Message);
    }
}
