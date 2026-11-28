using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Helpers;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Graph.Tests.Fakes;
using static AutoGameKit.Graph.Tests.Fakes.SampleProjects;

namespace AutoGameKit.Graph.Tests;

public class GraphValidatorTests
{
    private readonly GraphValidator _validator = new(TestRegistry.Create());

    private ValidationReport Validate(ProjectModel project) => _validator.Validate(project);

    private static ProjectModel EditGift(Func<GraphModel, GraphModel> change) => DailyGift().EditGraph(GiftModule, change);

    private static GraphIssue Single(ValidationReport report, IssueCode code)
        => Assert.Single(report.Issues, x => x.Code == code);

    [Fact]
    public void SampleProject_HasNoIssue()
        => Assert.Empty(Validate(DailyGift()).Issues);

    [Fact]
    public void EveryIssueCode_HasInfo()
    {
        foreach (IssueCode code in Enum.GetValues<IssueCode>())
            _ = IssueCodes.GetSeverity(code);
    }

    [Fact]
    public void UnconnectedBranch_IsWarning()
    {
        ProjectModel project = EditGift(g => g.RemoveEdges(x => x.From == "find" && x.Branch == BranchIds.NotFound));

        GraphIssue issue = Single(Validate(project), IssueCode.UnconnectedBranch);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(GiftModule, issue.Module);
        Assert.Equal(("find", BranchIds.NotFound), (issue.NodeId, issue.Branch));
    }

    [Fact]
    public void UnconnectedTimeout_IsValid_MeansStuck()
    {
        ProjectModel project = DailyGift();
        Assert.Null(project.GetGraph(GiftModule).FindEdge("find", BranchIds.Timeout));

        Assert.DoesNotContain(Validate(project).Issues, x => x.Branch == BranchIds.Timeout);
    }

    [Fact]
    public void UnconnectedStuckOfModuleCall_IsValid()
    {
        ProjectModel project = DailyGift().EditGraph(null, g => g.RemoveEdges(x => x.Branch == BranchIds.Stuck));

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void MissingRequiredParameter_IsError()
    {
        ProjectModel project = EditGift(g => g.SetParameter("find", "template", null));

        GraphIssue issue = Single(Validate(project), IssueCode.MissingParameter);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("template", issue.Parameter);
    }

    [Fact]
    public void NullParameterValue_CountsAsMissing()
    {
        ProjectModel project = EditGift(g => g.SetParameter("find", "template", JsonValues.Parse("null")));

        Single(Validate(project), IssueCode.MissingParameter);
    }

    [Theory]
    [InlineData("template", "5")]
    [InlineData("template", "\"\"")]
    [InlineData("region", """{"x":0,"y":0,"width":0,"height":5}""")]
    [InlineData("region", """{"x":0,"y":0}""")]
    [InlineData("region", "\"0,0,1,1\"")]
    [InlineData("threshold", "\"high\"")]
    [InlineData("mode", "\"slow\"")]
    [InlineData("timeoutMs", "-1")]
    [InlineData("timeoutMs", "1.5")]
    [InlineData("retries", "2.5")]
    [InlineData("grayscale", "1")]
    public void WrongParameterType_IsError(string parameter, string json)
    {
        ProjectModel project = EditGift(g => g.SetParameter("find", parameter, JsonValues.Parse(json)));

        GraphIssue issue = Single(Validate(project), IssueCode.InvalidParameterValue);

        Assert.Equal(parameter, issue.Parameter);
        Assert.True(issue.IsBlocking);
    }

    [Theory]
    [InlineData("region", """{"x":1,"y":2,"width":3,"height":4}""")]
    [InlineData("threshold", "0.75")]
    [InlineData("threshold", "1")]
    [InlineData("mode", "\"exact\"")]
    [InlineData("timeoutMs", "0")]
    [InlineData("retries", "-3")]
    [InlineData("grayscale", "true")]
    public void RightParameterType_IsAccepted(string parameter, string json)
    {
        ProjectModel project = EditGift(g => g.SetParameter("find", parameter, JsonValues.Parse(json)));

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void ValuesCreatedInCode_AreAccepted()
    {
        ProjectModel project = EditGift(g => g
            .SetParameter("find", "retries", 3)
            .SetParameter("find", "threshold", 0.5)
            .SetParameter("find", "grayscale", false)
            .SetParameter("find", "region", new { x = 1, y = 2, width = 3, height = 4L }));

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void UnknownParameter_IsWarning()
    {
        ProjectModel project = EditGift(g => g.SetParameter("tap", "speed", 3));

        Assert.Equal(IssueSeverity.Warning, Single(Validate(project), IssueCode.UnknownParameter).Severity);
    }

    [Fact]
    public void EdgeToMissingNode_IsBlockingError()
    {
        ProjectModel project = EditGift(g => g.RemoveEdges(x => x.From == "tap").AddEdges(Edge("tap", BranchIds.Next, "ghost")));

        GraphIssue issue = Single(Validate(project), IssueCode.DanglingEdge);

        Assert.True(issue.IsBlocking);
        Assert.Equal("tap", issue.NodeId);
    }

    [Fact]
    public void EdgeFromMissingNode_IsError()
        => Single(Validate(EditGift(g => g.AddEdges(Edge("ghost", BranchIds.Next, "tap")))), IssueCode.DanglingEdge);

    [Fact]
    public void UnknownBranchAndDuplicateEdge_AreErrors()
    {
        ProjectModel project = EditGift(g => g.AddEdges(Edge("tap", "maybe", "ok"), Edge("tap", BranchIds.Next, "none")));

        ValidationReport report = Validate(project);

        Assert.Equal("maybe", Single(report, IssueCode.UnknownBranch).Branch);
        Assert.Equal(BranchIds.Next, Single(report, IssueCode.DuplicateEdge).Branch);
    }

    [Fact]
    public void CallMissingModule_IsError_AndSkipsBranchChecks()
    {
        ProjectModel project = DailyGift().EditGraph(null, g => g.SetParameter("gift", "module", "Không có"));

        ValidationReport report = Validate(project);

        GraphIssue issue = Single(report, IssueCode.ModuleNotFound);
        Assert.Equal("gift", issue.NodeId);
        Assert.DoesNotContain(report.Issues, x => x.Code == IssueCode.UnknownBranch);
    }

    [Fact]
    public void ModuleNameLookup_IsCaseInsensitive()
    {
        ProjectModel project = DailyGift().EditGraph(null, g => g.SetParameter("gift", "module", "NHẬN QUÀ"));

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void ProjectEdgeOnUndeclaredModuleOutput_IsUnknownBranch()
        => Single(Validate(DailyGift().EditGraph(null, g => g.AddEdges(Edge("login", "noGift", "end")))), IssueCode.UnknownBranch);

    [Fact]
    public void ReturnOfUndeclaredResult_IsError()
    {
        ProjectModel project = EditGift(g => g.SetParameter("none", "result", "other"));

        Assert.Equal("none", Single(Validate(project), IssueCode.ReturnResultNotDeclared).NodeId);
    }

    [Fact]
    public void MissingEntry_IsError()
    {
        ProjectModel project = EditGift(g => g.RemoveNodes(x => x.Id == "in").RemoveEdges(x => x.From == "in"));

        GraphIssue issue = Single(Validate(project), IssueCode.MissingEntry);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal(GiftModule, issue.Module);
    }

    [Fact]
    public void TwoEntries_IsError()
    {
        ProjectModel project = DailyGift().EditGraph(null, g => g
            .AddNodes(Node("start2", EntryCommand.Id))
            .AddEdges(Edge("start2", BranchIds.Next, "login")));

        Assert.Equal("start2", Single(Validate(project), IssueCode.MultipleEntries).NodeId);
    }

    [Fact]
    public void UnreachableNode_IsWarning()
    {
        ProjectModel project = EditGift(g => g.AddNodes(Node("lost", ReturnCommand.Id, ("result", "success"))));

        Assert.Equal("lost", Single(Validate(project), IssueCode.UnreachableNode).NodeId);
    }

    [Fact]
    public void LoopWithoutExit_IsError_ReportedOnce()
    {
        // in -> find; found -> tap -> tap2 -> tap (no way out); notFound -> none.
        ProjectModel project = EditGift(g => g
            .AddNodes(Node("tap2", "test.tap"))
            .RemoveEdges(x => x.From == "tap")
            .AddEdges(Edge("tap", BranchIds.Next, "tap2"), Edge("tap2", BranchIds.Next, "tap"))
            .RemoveNodes(x => x.Id == "ok"));

        ValidationReport report = Validate(project);

        GraphIssue issue = Single(report, IssueCode.LoopWithoutExit);
        Assert.Contains("tap -> tap2", issue.Message);
    }

    [Fact]
    public void SelfLoop_WithoutExit_IsError()
    {
        ProjectModel project = EditGift(g => g
            .RemoveEdges(x => x.From == "tap")
            .AddEdges(Edge("tap", BranchIds.Next, "tap"))
            .RemoveNodes(x => x.Id == "ok"));

        Assert.Equal("tap", Single(Validate(project), IssueCode.LoopWithoutExit).NodeId);
    }

    [Fact]
    public void Loop_WithExitBranch_IsValid()
    {
        // Retry loop: tap -> find again; find can still leave through notFound -> none.
        ProjectModel project = EditGift(g => g
            .RemoveEdges(x => x.From == "tap")
            .AddEdges(Edge("tap", BranchIds.Next, "find"))
            .RemoveNodes(x => x.Id == "ok"));

        Assert.DoesNotContain(Validate(project).Issues, x => x.Code == IssueCode.LoopWithoutExit);
    }

    [Fact]
    public void Loop_LeavingThroughUnconnectedTimeout_IsNotLoopWithoutExit()
    {
        ProjectModel project = EditGift(g => g
            .RemoveEdges(x => x.From == "tap" || (x.From == "find" && x.Branch == BranchIds.NotFound))
            .AddEdges(Edge("tap", BranchIds.Next, "find"), Edge("find", BranchIds.NotFound, "tap")));

        Assert.DoesNotContain(Validate(project).Issues, x => x.Code == IssueCode.LoopWithoutExit);
    }

    [Fact]
    public void TwoLoopsWithoutExit_AndChainLeadingIntoThem_ReportEachLoopOnce()
    {
        // in -> find; found -> a <-> b (trap); notFound -> c -> d -> c (trap); e leads into c.
        ProjectModel project = EditGift(g => g
            .RemoveNodes(x => x.Id is "tap" or "ok" or "none")
            .RemoveEdges(x => x.From != "in")
            .AddNodes(Node("a", "test.tap"), Node("b", "test.tap"), Node("c", "test.tap"), Node("d", "test.tap"), Node("e", "test.tap"))
            .AddEdges(
                Edge("find", BranchIds.Found, "a"), Edge("find", BranchIds.NotFound, "e"),
                Edge("a", BranchIds.Next, "b"), Edge("b", BranchIds.Next, "a"),
                Edge("e", BranchIds.Next, "c"), Edge("c", BranchIds.Next, "d"), Edge("d", BranchIds.Next, "c")));

        List<GraphIssue> loops = Validate(project).Issues.Where(x => x.Code == IssueCode.LoopWithoutExit).ToList();

        Assert.Equal(["a", "c"], loops.Select(x => x.NodeId));
        Assert.Contains("a -> b", loops[0].Message);
        Assert.Contains("c -> d", loops[1].Message);
    }

    [Fact]
    public void LargeLoopWithoutExit_IsFoundInLinearTime()
    {
        const int count = 20_000;
        GraphNode[] nodes = Enumerable.Range(0, count).Select(i => Node($"t{i}", "test.tap")).ToArray();
        GraphEdge[] edges = Enumerable.Range(0, count).Select(i => Edge($"t{i}", BranchIds.Next, $"t{(i + 1) % count}")).ToArray();
        ProjectModel project = EditGift(g => g
            .RemoveEdges(x => x.From == "tap")
            .AddNodes(nodes)
            .AddEdges(edges)
            .AddEdges(Edge("tap", BranchIds.Next, "t0")));

        // A quadratic search would not finish in the test timeout; no timing assertion is needed.
        GraphIssue issue = Single(Validate(project), IssueCode.LoopWithoutExit);

        Assert.Equal("t0", issue.NodeId);
        Assert.StartsWith("Loop without exit: t0 -> t1 -> ", issue.Message);
        // The loop lists every member once: 20000 members, 19999 arrows. "tap" leads into it but is not part of it.
        Assert.Equal(count - 1, issue.Message.Split(" -> ").Length - 1);
        Assert.DoesNotContain("tap", issue.Message);
    }

    [Fact]
    public void Validate_WithPrevious_ReusesUnchangedScopes()
    {
        ProjectModel before = DailyGift();
        ValidationReport first = Validate(before);

        ProjectModel after = before.EditGraph(GiftModule, g => g.SetParameter("find", "template", "assets/x.png"));
        ValidationReport second = _validator.Validate(after, first);

        Assert.Same(first.ModuleScopes[LoginModule], second.ModuleScopes[LoginModule]);
        Assert.Same(first.ProjectScope, second.ProjectScope);
        Assert.NotSame(first.ModuleScopes[GiftModule], second.ModuleScopes[GiftModule]);
    }

    [Fact]
    public void Validate_WithPrevious_ModuleOutputsChange_RevalidatesEveryScope()
    {
        ProjectModel before = DailyGift();
        ValidationReport first = Validate(before);

        ProjectModel after = before.EditModule(GiftModule, m => m with { Outputs = [BranchIds.Success, BranchIds.Failure] });
        ValidationReport second = _validator.Validate(after, first);

        Assert.NotSame(first.ProjectScope, second.ProjectScope);
        Assert.NotSame(first.ModuleScopes[LoginModule], second.ModuleScopes[LoginModule]);
        // The project graph still connects gift.noGift, which is no longer an output.
        Assert.Contains(second.Issues, x => x.Code == IssueCode.UnknownBranch && x.Module is null);
    }

    [Fact]
    public void Validate_WithPreviousOfOtherValidator_DoesNotReuse()
    {
        ProjectModel project = DailyGift();
        ValidationReport other = new GraphValidator(TestRegistry.Create(), _ => false).Validate(project);

        ValidationReport report = _validator.Validate(project, other);

        Assert.Empty(report.Issues);
        Assert.NotSame(other.ProjectScope, report.ProjectScope);
    }

    [Fact]
    public void UnknownCommandType_IsBlockingError()
    {
        ProjectModel project = EditGift(g => g.AddNodes(Node("x", "plugin.missing")));

        GraphIssue issue = Single(Validate(project), IssueCode.UnknownCommandType);

        Assert.True(issue.IsBlocking);
    }

    [Fact]
    public void ModuleCommandInProjectGraph_IsError()
    {
        ProjectModel project = DailyGift().EditGraph(null, g => g
            .AddNodes(Node("tap", "test.tap"))
            .AddEdges(Edge("tap", BranchIds.Next, "end"))
            .RemoveEdges(x => x.From == "login" && x.Branch == BranchIds.Failure)
            .AddEdges(Edge("login", BranchIds.Failure, "tap")));

        Assert.Equal("tap", Single(Validate(project), IssueCode.NodeNotAllowedHere).NodeId);
    }

    [Fact]
    public void DuplicateNodeId_IsError()
        => Single(Validate(EditGift(g => g.AddNodes(Node("tap", "test.tap")))), IssueCode.InvalidNodeId);

    [Theory]
    [InlineData("stuck")]
    [InlineData("success")]
    public void BadModuleOutputs_AreErrors(string extra)
    {
        ProjectModel project = DailyGift().EditModule(GiftModule, m => m with { Outputs = m.Outputs.Add(extra) });

        Single(Validate(project), IssueCode.InvalidModuleOutputs);
    }

    [Fact]
    public void Variables_DeclarationAndUse()
    {
        ProjectModel project = DailyGift().EditModule(GiftModule, m => m with
        {
            Variables = [new VariableDefinition { Name = "local", Type = VariableType.String }],
            Graph = m.Graph
                .AddNodes(
                    Node("set1", "test.setVariable", ("variable", "giftCount")),
                    Node("set2", "test.setVariable", ("variable", "local")),
                    Node("set3", "test.setVariable", ("variable", "undeclared")))
                .RemoveEdges(x => x.From == "tap")
                .AddEdges(
                    Edge("tap", BranchIds.Next, "set1"),
                    Edge("set1", BranchIds.Next, "set2"),
                    Edge("set2", BranchIds.Next, "set3"),
                    Edge("set3", BranchIds.Next, "ok")),
        });

        Assert.Equal("set3", Single(Validate(project), IssueCode.VariableNotDeclared).NodeId);
    }

    [Fact]
    public void BadVariableDeclarations_AreErrors()
    {
        ProjectModel project = DailyGift();
        project = project with
        {
            Variables = project.Variables.AddRange(
                new VariableDefinition { Name = "giftCount", Type = VariableType.Integer },
                new VariableDefinition { Name = "1bad", Type = VariableType.Integer },
                new VariableDefinition { Name = "flag", Type = VariableType.Boolean, Default = JsonValues.From("yes") }),
        };

        Assert.Equal(3, Validate(project).Issues.Count(x => x.Code == IssueCode.InvalidVariable));
    }

    [Fact]
    public void TemplatePath_OutsideProject_IsError()
        => Single(Validate(EditGift(g => g.SetParameter("find", "template", "../secret.png"))), IssueCode.InvalidAssetPath);

    [Fact]
    public void TemplateFile_Missing_IsWarning_WhenCheckerGiven()
    {
        GraphValidator validator = new(TestRegistry.Create(), path => path == "assets/other.png");

        GraphIssue issue = Single(validator.Validate(DailyGift()), IssueCode.AssetNotFound);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
    }

    [Fact]
    public void InvalidModuleName_IsError()
    {
        ModuleModel bad = ModuleModel.Create("a/b") with
        {
            Graph = new GraphModel
            {
                Nodes = [Node("in", EntryCommand.Id), Node("ok", ReturnCommand.Id, ("result", "success"))],
                Edges = [Edge("in", BranchIds.Next, "ok")],
            },
        };

        Single(Validate(DailyGift().WithModule(bad)), IssueCode.InvalidModuleName);
    }

    [Fact]
    public void HasBlocking_OnlyForStructuralIssues()
    {
        Assert.False(Validate(EditGift(g => g.SetParameter("find", "template", null))).HasBlocking);
        Assert.True(Validate(EditGift(g => g.AddNodes(Node("x", "plugin.missing")))).HasBlocking);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThrowingPlugin_BecomesBlockingIssue_AndDoesNotThrow(bool inBranches)
    {
        CommandRegistry registry = TestRegistry.Create();
        registry.Register(new ThrowingTestCommand("vendor.bug", inBranches));
        GraphValidator validator = new(registry);
        ProjectModel project = EditGift(g => g.AddNodes(Node("bug", "vendor.bug")));

        ValidationReport report = validator.Validate(project);

        GraphIssue issue = Single(report, IssueCode.CommandValidationFailed);
        Assert.True(issue.IsBlocking);
        Assert.Equal((GiftModule, "bug"), (issue.Module, issue.NodeId));
        Assert.Contains(inBranches ? "branches bug" : "validate bug", issue.Message);
        Assert.True(report.HasBlocking);
    }

    [Fact]
    public void Validate_WithPrevious_ProjectSettingsChange_RevalidatesPluginChecks()
    {
        CommandRegistry registry = TestRegistry.Create();
        registry.Register(new SettingsReadingTestCommand("vendor.settings"));
        GraphValidator validator = new(registry);
        ProjectModel before = EditGift(g => g.AddNodes(Node("s", "vendor.settings")));
        ValidationReport first = validator.Validate(before);
        Assert.DoesNotContain(first.Issues, x => x.Code == IssueCode.Custom);

        ProjectModel after = before with { Settings = before.Settings.SetItem("strict", JsonValues.From(true)) };
        ValidationReport second = validator.Validate(after, first);

        Assert.Contains(second.Issues, x => x.Code == IssueCode.Custom && x.NodeId == "s");
        Assert.NotSame(first.ModuleScopes[GiftModule], second.ModuleScopes[GiftModule]);
    }
}
