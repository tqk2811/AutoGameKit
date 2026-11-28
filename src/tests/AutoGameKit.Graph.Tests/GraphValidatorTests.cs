using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Enums;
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

    private static ModuleModel Gift(ProjectModel project) => project.Modules["Nhận quà"];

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
        ProjectModel project = DailyGift();
        Gift(project).Graph.Edges.RemoveAll(x => x.From == "find" && x.Branch == BranchIds.NotFound);

        GraphIssue issue = Single(Validate(project), IssueCode.UnconnectedBranch);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("Nhận quà", issue.Module);
        Assert.Equal(("find", BranchIds.NotFound), (issue.NodeId, issue.Branch));
    }

    [Fact]
    public void UnconnectedTimeout_IsValid_MeansStuck()
    {
        ProjectModel project = DailyGift();
        Assert.Null(Gift(project).Graph.FindEdge("find", BranchIds.Timeout));

        Assert.DoesNotContain(Validate(project).Issues, x => x.Branch == BranchIds.Timeout);
    }

    [Fact]
    public void UnconnectedStuckOfModuleCall_IsValid()
    {
        ProjectModel project = DailyGift();
        project.Graph.Edges.RemoveAll(x => x.Branch == BranchIds.Stuck);

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void MissingRequiredParameter_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("find")!.Parameters.Remove("template");

        GraphIssue issue = Single(Validate(project), IssueCode.MissingParameter);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("template", issue.Parameter);
    }

    [Fact]
    public void NullParameterValue_CountsAsMissing()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("find")!.Parameters["template"] = null;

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
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("find")!.Parameters[parameter] = JsonNode.Parse(json);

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
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("find")!.Parameters[parameter] = JsonNode.Parse(json);

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void ValuesCreatedInCode_AreAccepted()
    {
        ProjectModel project = DailyGift();
        GraphNode find = Gift(project).Graph.FindNode("find")!;
        find.Parameters["retries"] = 3;
        find.Parameters["threshold"] = 0.5;
        find.Parameters["grayscale"] = false;
        find.Parameters["region"] = new JsonObject { ["x"] = 1, ["y"] = 2, ["width"] = 3, ["height"] = 4L };

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void UnknownParameter_IsWarning()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("tap")!.Parameters["speed"] = 3;

        Assert.Equal(IssueSeverity.Warning, Single(Validate(project), IssueCode.UnknownParameter).Severity);
    }

    [Fact]
    public void EdgeToMissingNode_IsBlockingError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Edges.RemoveAll(x => x.From == "tap");
        Gift(project).Graph.Edges.Add(Edge("tap", BranchIds.Next, "ghost"));

        GraphIssue issue = Single(Validate(project), IssueCode.DanglingEdge);

        Assert.True(issue.IsBlocking);
        Assert.Equal("tap", issue.NodeId);
    }

    [Fact]
    public void EdgeFromMissingNode_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Edges.Add(Edge("ghost", BranchIds.Next, "tap"));

        Single(Validate(project), IssueCode.DanglingEdge);
    }

    [Fact]
    public void UnknownBranchAndDuplicateEdge_AreErrors()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Edges.Add(Edge("tap", "maybe", "ok"));
        Gift(project).Graph.Edges.Add(Edge("tap", BranchIds.Next, "none"));

        ValidationReport report = Validate(project);

        Assert.Equal("maybe", Single(report, IssueCode.UnknownBranch).Branch);
        Assert.Equal(BranchIds.Next, Single(report, IssueCode.DuplicateEdge).Branch);
    }

    [Fact]
    public void CallMissingModule_IsError_AndSkipsBranchChecks()
    {
        ProjectModel project = DailyGift();
        project.Graph.FindNode("gift")!.Parameters["module"] = "Không có";

        ValidationReport report = Validate(project);

        GraphIssue issue = Single(report, IssueCode.ModuleNotFound);
        Assert.Equal("gift", issue.NodeId);
        Assert.DoesNotContain(report.Issues, x => x.Code == IssueCode.UnknownBranch);
    }

    [Fact]
    public void ModuleNameLookup_IsCaseInsensitive()
    {
        ProjectModel project = DailyGift();
        project.Graph.FindNode("gift")!.Parameters["module"] = "NHẬN QUÀ";

        Assert.Empty(Validate(project).Issues);
    }

    [Fact]
    public void ProjectEdgeOnUndeclaredModuleOutput_IsUnknownBranch()
    {
        ProjectModel project = DailyGift();
        project.Graph.Edges.Add(Edge("login", "noGift", "end"));

        Single(Validate(project), IssueCode.UnknownBranch);
    }

    [Fact]
    public void ReturnOfUndeclaredResult_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("none")!.Parameters["result"] = "other";

        Assert.Equal("none", Single(Validate(project), IssueCode.ReturnResultNotDeclared).NodeId);
    }

    [Fact]
    public void MissingEntry_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Nodes.RemoveAll(x => x.Id == "in");
        Gift(project).Graph.Edges.RemoveAll(x => x.From == "in");

        GraphIssue issue = Single(Validate(project), IssueCode.MissingEntry);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("Nhận quà", issue.Module);
    }

    [Fact]
    public void TwoEntries_IsError()
    {
        ProjectModel project = DailyGift();
        project.Graph.Nodes.Add(Node("start2", EntryCommand.Id));
        project.Graph.Edges.Add(Edge("start2", BranchIds.Next, "login"));

        Assert.Equal("start2", Single(Validate(project), IssueCode.MultipleEntries).NodeId);
    }

    [Fact]
    public void UnreachableNode_IsWarning()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Nodes.Add(Node("lost", ReturnCommand.Id, ("result", "success")));

        Assert.Equal("lost", Single(Validate(project), IssueCode.UnreachableNode).NodeId);
    }

    [Fact]
    public void LoopWithoutExit_IsError_ReportedOnce()
    {
        ProjectModel project = DailyGift();
        ModuleModel module = Gift(project);
        // in -> find; found -> tap -> tap2 -> tap (no way out); notFound -> none.
        module.Graph.Nodes.Add(Node("tap2", "test.tap"));
        module.Graph.Edges.RemoveAll(x => x.From == "tap");
        module.Graph.Edges.Add(Edge("tap", BranchIds.Next, "tap2"));
        module.Graph.Edges.Add(Edge("tap2", BranchIds.Next, "tap"));
        module.Graph.Nodes.RemoveAll(x => x.Id == "ok");

        ValidationReport report = Validate(project);

        GraphIssue issue = Single(report, IssueCode.LoopWithoutExit);
        Assert.Contains("tap -> tap2", issue.Message);
    }

    [Fact]
    public void SelfLoop_WithoutExit_IsError()
    {
        ProjectModel project = DailyGift();
        ModuleModel module = Gift(project);
        module.Graph.Edges.RemoveAll(x => x.From == "tap");
        module.Graph.Edges.Add(Edge("tap", BranchIds.Next, "tap"));
        module.Graph.Nodes.RemoveAll(x => x.Id == "ok");

        Assert.Equal("tap", Single(Validate(project), IssueCode.LoopWithoutExit).NodeId);
    }

    [Fact]
    public void Loop_WithExitBranch_IsValid()
    {
        ProjectModel project = DailyGift();
        ModuleModel module = Gift(project);
        // Retry loop: tap -> find again; find can still leave through notFound -> none.
        module.Graph.Edges.RemoveAll(x => x.From == "tap");
        module.Graph.Edges.Add(Edge("tap", BranchIds.Next, "find"));
        module.Graph.Nodes.RemoveAll(x => x.Id == "ok");

        Assert.DoesNotContain(Validate(project).Issues, x => x.Code == IssueCode.LoopWithoutExit);
    }

    [Fact]
    public void Loop_LeavingThroughUnconnectedTimeout_IsNotLoopWithoutExit()
    {
        ProjectModel project = DailyGift();
        ModuleModel module = Gift(project);
        module.Graph.Edges.RemoveAll(x => x.From == "tap" || (x.From == "find" && x.Branch == BranchIds.NotFound));
        module.Graph.Edges.Add(Edge("tap", BranchIds.Next, "find"));
        module.Graph.Edges.Add(Edge("find", BranchIds.NotFound, "tap"));

        Assert.DoesNotContain(Validate(project).Issues, x => x.Code == IssueCode.LoopWithoutExit);
    }

    [Fact]
    public void UnknownCommandType_IsBlockingError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Nodes.Add(Node("x", "plugin.missing"));

        GraphIssue issue = Single(Validate(project), IssueCode.UnknownCommandType);

        Assert.True(issue.IsBlocking);
    }

    [Fact]
    public void ModuleCommandInProjectGraph_IsError()
    {
        ProjectModel project = DailyGift();
        project.Graph.Nodes.Add(Node("tap", "test.tap"));
        project.Graph.Edges.Add(Edge("tap", BranchIds.Next, "end"));
        project.Graph.Edges.RemoveAll(x => x.From == "login" && x.Branch == BranchIds.Failure);
        project.Graph.Edges.Add(Edge("login", BranchIds.Failure, "tap"));

        Assert.Equal("tap", Single(Validate(project), IssueCode.NodeNotAllowedHere).NodeId);
    }

    [Fact]
    public void DuplicateNodeId_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.Nodes.Add(Node("tap", "test.tap"));

        Single(Validate(project), IssueCode.InvalidNodeId);
    }

    [Theory]
    [InlineData("stuck")]
    [InlineData("success")]
    public void BadModuleOutputs_AreErrors(string extra)
    {
        ProjectModel project = DailyGift();
        Gift(project).Outputs.Add(extra);

        Single(Validate(project), IssueCode.InvalidModuleOutputs);
    }

    [Fact]
    public void Variables_DeclarationAndUse()
    {
        ProjectModel project = DailyGift();
        ModuleModel module = Gift(project);
        module.Variables.Add(new VariableDefinition { Name = "local", Type = VariableType.String });
        module.Graph.Nodes.Add(Node("set1", "test.setVariable", ("variable", "giftCount")));
        module.Graph.Nodes.Add(Node("set2", "test.setVariable", ("variable", "local")));
        module.Graph.Nodes.Add(Node("set3", "test.setVariable", ("variable", "undeclared")));
        module.Graph.Edges.RemoveAll(x => x.From == "tap");
        module.Graph.Edges.Add(Edge("tap", BranchIds.Next, "set1"));
        module.Graph.Edges.Add(Edge("set1", BranchIds.Next, "set2"));
        module.Graph.Edges.Add(Edge("set2", BranchIds.Next, "set3"));
        module.Graph.Edges.Add(Edge("set3", BranchIds.Next, "ok"));

        Assert.Equal("set3", Single(Validate(project), IssueCode.VariableNotDeclared).NodeId);
    }

    [Fact]
    public void BadVariableDeclarations_AreErrors()
    {
        ProjectModel project = DailyGift();
        project.Variables.Add(new VariableDefinition { Name = "giftCount", Type = VariableType.Integer });
        project.Variables.Add(new VariableDefinition { Name = "1bad", Type = VariableType.Integer });
        project.Variables.Add(new VariableDefinition { Name = "flag", Type = VariableType.Boolean, Default = "yes" });

        Assert.Equal(3, Validate(project).Issues.Count(x => x.Code == IssueCode.InvalidVariable));
    }

    [Fact]
    public void TemplatePath_OutsideProject_IsError()
    {
        ProjectModel project = DailyGift();
        Gift(project).Graph.FindNode("find")!.Parameters["template"] = "../secret.png";

        Single(Validate(project), IssueCode.InvalidAssetPath);
    }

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
        ProjectModel project = DailyGift();
        ModuleModel bad = ModuleModel.Create("a/b");
        bad.Graph.Nodes.Add(Node("in", EntryCommand.Id));
        bad.Graph.Nodes.Add(Node("ok", ReturnCommand.Id, ("result", "success")));
        bad.Graph.Edges.Add(Edge("in", BranchIds.Next, "ok"));
        project.Modules[bad.Name] = bad;

        Single(Validate(project), IssueCode.InvalidModuleName);
    }
}
