namespace AutoGameKit.Runtime.Models;

/// <summary>One call taken from an <see cref="Interfaces.IAiCallBudget"/>; hand it back to refund exactly that call.</summary>
public readonly record struct AiCallTicket(long Id);
