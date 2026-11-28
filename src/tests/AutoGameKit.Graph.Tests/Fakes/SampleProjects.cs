using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Tests.Fakes;

/// <summary>Builds the "daily gift" project of docs/Plan-vi.md section 3.</summary>
internal static class SampleProjects
{
    public const string LoginModule = "Đăng nhập";
    public const string GiftModule = "Nhận quà";

    public static ProjectModel DailyGift()
    {
        ModuleModel login = ModuleModel.Create(LoginModule) with
        {
            Graph = new GraphModel
            {
                Nodes = [Node("in", "flow.entry"), Node("ok", "flow.return", ("result", BranchIds.Success))],
                Edges = [Edge("in", BranchIds.Next, "ok")],
            },
        };

        GraphNode find = Node("find", "test.findImage", ("template", "assets/gift.png"),
            ("region", JsonValues.Parse("""{"x":0,"y":0,"width":100,"height":50}""")))
            with { Position = new NodePosition(120, 40.5) };
        ModuleModel gift = ModuleModel.Create(GiftModule) with
        {
            Outputs = [BranchIds.Success, BranchIds.Failure, "noGift"],
            Graph = new GraphModel
            {
                Nodes =
                [
                    Node("in", "flow.entry"),
                    find,
                    Node("tap", "test.tap"),
                    Node("ok", "flow.return", ("result", BranchIds.Success)),
                    Node("none", "flow.return", ("result", "noGift")),
                ],
                Edges =
                [
                    Edge("in", BranchIds.Next, "find"),
                    Edge("find", BranchIds.Found, "tap"),
                    Edge("find", BranchIds.NotFound, "none"),
                    Edge("tap", BranchIds.Next, "ok"),
                ],
            },
        };

        return new ProjectModel
        {
            Name = "Demo game",
            Description = "Nhận quà ngày",
            Settings = ModelDefaultsForTests.EmptyMap.Add("resolution", JsonValues.Parse("""{"width":1280,"height":720}""")),
            Variables = [new VariableDefinition { Name = "giftCount", Type = VariableType.Integer, Default = JsonValues.From(0) }],
            Graph = new GraphModel
            {
                Nodes =
                [
                    Node("start", "flow.entry"),
                    Node("login", "flow.callModule", ("module", LoginModule)),
                    Node("gift", "flow.callModule", ("module", GiftModule)),
                    Node("end", "flow.return", ("result", "done")),
                ],
                Edges =
                [
                    Edge("start", BranchIds.Next, "login"),
                    Edge("login", BranchIds.Success, "gift"),
                    Edge("login", BranchIds.Failure, "end"),
                    Edge("login", BranchIds.Stuck, "end"),
                    Edge("gift", BranchIds.Success, "end"),
                    Edge("gift", "noGift", "end"),
                    Edge("gift", BranchIds.Failure, "end"),
                    Edge("gift", BranchIds.Stuck, "end"),
                ],
            },
            Modules = ProjectModel.CreateModules([login, gift]),
        };
    }

    /// <summary>A node whose parameters are CLR values (or <see cref="System.Text.Json.JsonElement"/>s).</summary>
    public static GraphNode Node(string id, string type, params (string Name, object Value)[] parameters)
        => new()
        {
            Id = id,
            Type = type,
            Parameters = ModelDefaultsForTests.EmptyMap.AddRange(
                parameters.Select(x => KeyValuePair.Create(x.Name, ModelChanges.ToElement(x.Value)))),
        };

    public static GraphEdge Edge(string from, string branch, string to) => new() { From = from, Branch = branch, To = to };
}
