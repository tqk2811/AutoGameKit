using System.Reflection;
using AutoGameKit.Graph.Validation.Attributes;
using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Helpers;

/// <summary>Reads <see cref="IssueInfoAttribute"/> of each <see cref="IssueCode"/>.</summary>
public static class IssueCodes
{
    private static readonly IReadOnlyDictionary<IssueCode, IssueInfoAttribute> _infos = BuildInfos();

    public static IssueSeverity GetSeverity(IssueCode code) => GetInfo(code).Severity;

    public static bool IsBlocking(IssueCode code) => GetInfo(code).Blocking;

    private static IssueInfoAttribute GetInfo(IssueCode code)
        => _infos.TryGetValue(code, out IssueInfoAttribute? info)
            ? info
            : throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown issue code.");

    private static IReadOnlyDictionary<IssueCode, IssueInfoAttribute> BuildInfos()
        => Enum.GetValues<IssueCode>().ToDictionary(
            x => x,
            x => typeof(IssueCode).GetField(x.ToString())!.GetCustomAttribute<IssueInfoAttribute>()
                ?? throw new InvalidOperationException($"IssueCode.{x} has no IssueInfo attribute."));
}
