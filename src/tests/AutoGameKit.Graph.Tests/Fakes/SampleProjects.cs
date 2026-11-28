using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Tests.Fakes;

/// <summary>Builds the "daily gift" project of docs/Plan-vi.md section 3.</summary>
internal static class SampleProjects
{
    public static ProjectModel DailyGift()
    {
        ProjectModel project = new() { Name = "Demo game", Description = "Nhận quà ngày" };
        project.Settings["resolution"] = JsonNode.Parse("""{"width":1280,"height":720}""");
        project.Variables.Add(new VariableDefinition { Name = "giftCount", Type = VariableType.Integer, Default = 0 });

        project.Graph.Nodes.Add(Node("start", "flow.entry"));
        project.Graph.Nodes.Add(Node("login", "flow.callModule", ("module", "Đăng nhập")));
        project.Graph.Nodes.Add(Node("gift", "flow.callModule", ("module", "Nhận quà")));
        project.Graph.Nodes.Add(Node("end", "flow.return", ("result", "done")));
        project.Graph.Edges.Add(Edge("start", BranchIds.Next, "login"));
        project.Graph.Edges.Add(Edge("login", BranchIds.Success, "gift"));
        project.Graph.Edges.Add(Edge("login", BranchIds.Failure, "end"));
        project.Graph.Edges.Add(Edge("login", BranchIds.Stuck, "end"));
        project.Graph.Edges.Add(Edge("gift", BranchIds.Success, "end"));
        project.Graph.Edges.Add(Edge("gift", "noGift", "end"));
        project.Graph.Edges.Add(Edge("gift", BranchIds.Failure, "end"));
        project.Graph.Edges.Add(Edge("gift", BranchIds.Stuck, "end"));

        ModuleModel login = ModuleModel.Create("Đăng nhập");
        login.Graph.Nodes.Add(Node("in", "flow.entry"));
        login.Graph.Nodes.Add(Node("ok", "flow.return", ("result", BranchIds.Success)));
        login.Graph.Edges.Add(Edge("in", BranchIds.Next, "ok"));
        project.Modules[login.Name] = login;

        ModuleModel gift = ModuleModel.Create("Nhận quà");
        gift.Outputs.Add("noGift");
        gift.Graph.Nodes.Add(Node("in", "flow.entry"));
        gift.Graph.Nodes.Add(Node("find", "test.findImage", ("template", "assets/gift.png")));
        gift.Graph.Nodes.Add(Node("tap", "test.tap"));
        gift.Graph.Nodes.Add(Node("ok", "flow.return", ("result", BranchIds.Success)));
        gift.Graph.Nodes.Add(Node("none", "flow.return", ("result", "noGift")));
        gift.Graph.Edges.Add(Edge("in", BranchIds.Next, "find"));
        gift.Graph.Edges.Add(Edge("find", BranchIds.Found, "tap"));
        gift.Graph.Edges.Add(Edge("find", BranchIds.NotFound, "none"));
        gift.Graph.Edges.Add(Edge("tap", BranchIds.Next, "ok"));
        gift.Graph.Nodes[1].Parameters["region"] = JsonNode.Parse("""{"x":0,"y":0,"width":100,"height":50}""");
        gift.Graph.Nodes[1].Position = new NodePosition(120, 40.5);
        project.Modules[gift.Name] = gift;
        return project;
    }

    public static GraphNode Node(string id, string type, params (string Name, JsonNode? Value)[] parameters)
    {
        GraphNode node = new() { Id = id, Type = type };
        foreach ((string name, JsonNode? value) in parameters)
            node.Parameters[name] = value;
        return node;
    }

    public static GraphEdge Edge(string from, string branch, string to) => new() { From = from, Branch = branch, To = to };
}
