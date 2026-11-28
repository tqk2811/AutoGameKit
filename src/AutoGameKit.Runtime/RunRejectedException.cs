using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Runtime;

/// <summary>A project refused before running because its validation report has blocking issues.</summary>
public sealed class RunRejectedException : InvalidOperationException
{
    public RunRejectedException(ValidationReport report)
        : base("The project has blocking issues and cannot run: "
            + string.Join("; ", (report ?? throw new ArgumentNullException(nameof(report))).Issues.Where(x => x.IsBlocking).Take(5)))
    {
        Report = report;
    }

    public ValidationReport Report { get; }
}
