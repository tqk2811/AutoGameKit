using System.Text.Json.Nodes;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Tests.Fakes;

namespace AutoGameKit.Graph.Tests;

public class StorageTests
{
    [Fact]
    public void Folder_SaveThenLoad_RoundTripsEverything()
    {
        using TempDirectory temp = new();
        ProjectModel project = SampleProjects.DailyGift();
        ProjectFolder folder = new(temp.Path);

        folder.Save(project);
        ProjectModel loaded = folder.Load();

        Assert.Equal(GraphJson.SerializeProject(project), GraphJson.SerializeProject(loaded));
        Assert.Equal(project.Modules.Count, loaded.Modules.Count);
        foreach (ModuleModel module in project.Modules.Values)
            Assert.Equal(GraphJson.SerializeModule(module), GraphJson.SerializeModule(loaded.Modules[module.Name]));

        GraphNode find = loaded.Modules["Nhận quà"].Graph.FindNode("find")!;
        Assert.Equal("assets/gift.png", find.Parameters["template"]!.GetValue<string>());
        Assert.Equal(new NodePosition(120, 40.5), find.Position);
        Assert.Equal(100, find.Parameters["region"]!["width"]!.GetValue<int>());
    }

    [Fact]
    public void Folder_Save_CreatesLayoutAndGitIgnore()
    {
        using TempDirectory temp = new();
        new ProjectFolder(temp.Path).Save(SampleProjects.DailyGift());

        Assert.True(File.Exists(Path.Combine(temp.Path, "project.json")));
        Assert.True(File.Exists(Path.Combine(temp.Path, "modules", "Nhận quà.json")));
        Assert.True(Directory.Exists(Path.Combine(temp.Path, "assets")));
        Assert.True(Directory.Exists(Path.Combine(temp.Path, "crops")));
        Assert.Contains("qdrant/", File.ReadAllText(Path.Combine(temp.Path, ".gitignore")));
    }

    [Fact]
    public void Folder_Save_KeepsExistingGitIgnore()
    {
        using TempDirectory temp = new();
        File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "custom\n");

        new ProjectFolder(temp.Path).Save(SampleProjects.DailyGift());

        Assert.Equal("custom\n", File.ReadAllText(Path.Combine(temp.Path, ".gitignore")));
    }

    [Fact]
    public void Folder_Save_DeletesFilesOfRemovedModules()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = SampleProjects.DailyGift();
        folder.Save(project);

        project.Modules.Remove("Đăng nhập");
        folder.Save(project);

        Assert.False(File.Exists(Path.Combine(temp.Path, "modules", "Đăng nhập.json")));
        Assert.Single(folder.Load().Modules);
    }

    [Fact]
    public void Folder_Save_DoesNotRewriteUnchangedFiles()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = SampleProjects.DailyGift();
        folder.Save(project);
        string path = Path.Combine(temp.Path, "modules", "Đăng nhập.json");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);

        project.Modules["Nhận quà"].Description = "changed";
        folder.Save(project);

        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void Json_IsStable_SortedIndentedLfAndReadable()
    {
        ProjectModel a = SampleProjects.DailyGift();
        ProjectModel b = SampleProjects.DailyGift();
        // Same content inserted in another order must give the same bytes.
        b.Settings.Clear();
        b.Settings["zeta"] = 1;
        b.Settings["resolution"] = JsonNode.Parse("""{"width":1280,"height":720}""");
        a.Settings["zeta"] = 1;

        string json = GraphJson.SerializeProject(a);

        Assert.Equal(json, GraphJson.SerializeProject(b));
        Assert.DoesNotContain("\r", json);
        Assert.StartsWith("{\n  \"schemaVersion\": 1,\n  \"name\": \"Demo game\",", json);
        Assert.Contains("Nhận quà ngày", json);
        Assert.DoesNotContain("\"modules\"", json);
        Assert.True(json.IndexOf("\"resolution\"", StringComparison.Ordinal) < json.IndexOf("\"zeta\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Json_Module_ShortExample()
    {
        ModuleModel module = ModuleModel.Create("Login");
        module.Graph.Nodes.Add(SampleProjects.Node("in", "flow.entry"));
        module.Graph.Nodes.Add(SampleProjects.Node("ok", "flow.return", ("result", "success")));
        module.Graph.Edges.Add(SampleProjects.Edge("in", "next", "ok"));

        string json = GraphJson.SerializeModule(module);

        Assert.Equal(
            """
            {
              "schemaVersion": 1,
              "name": "Login",
              "outputs": [
                "success",
                "failure"
              ],
              "variables": [],
              "graph": {
                "nodes": [
                  {
                    "id": "in",
                    "type": "flow.entry",
                    "position": {
                      "x": 0,
                      "y": 0
                    },
                    "parameters": {}
                  },
                  {
                    "id": "ok",
                    "type": "flow.return",
                    "position": {
                      "x": 0,
                      "y": 0
                    },
                    "parameters": {
                      "result": "success"
                    }
                  }
                ],
                "edges": [
                  {
                    "from": "in",
                    "branch": "next",
                    "to": "ok"
                  }
                ]
              }
            }

            """.ReplaceLineEndings("\n"),
            json);
    }

    [Theory]
    [InlineData("""{"schemaVersion": 2, "name": "x"}""")]
    [InlineData("""{"schemaVersion": 0, "name": "x"}""")]
    [InlineData("""{"name": "x"}""")]
    [InlineData("""[1]""")]
    [InlineData("""{ not json""")]
    public void Json_RejectsBadFiles(string json)
        => Assert.Throws<GraphFormatException>(() => GraphJson.DeserializeProject(json));

    [Fact]
    public void Folder_Load_RejectsModuleNameDifferentFromFileName()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        folder.Save(SampleProjects.DailyGift());
        File.WriteAllText(Path.Combine(temp.Path, "modules", "Other.json"),
            GraphJson.SerializeModule(ModuleModel.Create("Wrong")));

        Assert.Throws<GraphFormatException>(folder.Load);
    }

    [Theory]
    [InlineData("Đăng nhập", true)]
    [InlineData("boss.v2", true)]
    [InlineData("", false)]
    [InlineData(" lead", false)]
    [InlineData("dot.", false)]
    [InlineData("a/b", false)]
    [InlineData("a:b", false)]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    public void ModuleNames_IsValid(string name, bool expected) => Assert.Equal(expected, ModuleNames.IsValid(name));

    [Theory]
    [InlineData("assets/a.png", true)]
    [InlineData("crops\\b.json", true)]
    [InlineData("../a.png", false)]
    [InlineData("assets/../../a.png", false)]
    [InlineData("C:/a.png", false)]
    [InlineData("/a.png", false)]
    [InlineData("", false)]
    public void IsSafeRelativePath(string path, bool expected) => Assert.Equal(expected, ProjectFolder.IsSafeRelativePath(path));
}
