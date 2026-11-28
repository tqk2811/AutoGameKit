using AutoGameKit.Runtime.Expressions;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Stuck;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Runtime;

/// <summary>Services shared by every session (all thread-safe). Not owned: nothing here is disposed by the runtime.</summary>
public sealed record RuntimeServices
{
    public VisionServices Vision { get; init; } = VisionServices.None;

    public IStuckHandler StuckHandler { get; init; } = new DefaultStuckHandler();

    public IAiAdvisor AiAdvisor { get; init; } = NullAiAdvisor.Instance;

    /// <summary>Hourly AI quota per device, used by "ask AI" and handed to the stuck handler.</summary>
    public AiCallLimiter AiLimiter { get; init; } = new();

    public ExpressionEvaluator Expressions { get; init; } = new();

    public ILoggerFactory LoggerFactory { get; init; } = NullLoggerFactory.Instance;

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
