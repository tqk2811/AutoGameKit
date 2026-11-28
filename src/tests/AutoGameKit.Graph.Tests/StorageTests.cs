using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Tests.Fakes;
using static AutoGameKit.Graph.Tests.Fakes.SampleProjects;

namespace AutoGameKit.Graph.Tests;

public class StorageTests
{
    [Fact]
    public void Folder_SaveThenLoad_RoundTripsEverything()
    {
        using TempDirectory temp = new();
        ProjectModel project = DailyGift();
        ProjectFolder folder = new(temp.Path);

        folder.Save(project);
        ProjectModel loaded = folder.Load();

        Assert.Equal(GraphJson.SerializeProject(project), GraphJson.SerializeProject(loaded));
        Assert.Equal(project.Modules.Count, loaded.Modules.Count);
        foreach (ModuleModel module in project.Modules.Values)
            Assert.Equal(GraphJson.SerializeModule(module), GraphJson.SerializeModule(loaded.Modules[module.Name]));

        GraphNode find = loaded.Modules[GiftModule].Graph.FindNode("find")!;
        Assert.Equal("assets/gift.png", find.GetString("template"));
        Assert.Equal(new NodePosition(120, 40.5), find.Position);
        Assert.Equal(100, find.Parameters["region"].GetProperty("width").GetInt32());
    }

    [Fact]
    public void Folder_Save_CreatesLayoutAndGitIgnore()
    {
        using TempDirectory temp = new();
        new ProjectFolder(temp.Path).Save(DailyGift());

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

        new ProjectFolder(temp.Path).Save(DailyGift());

        Assert.Equal("custom\n", File.ReadAllText(Path.Combine(temp.Path, ".gitignore")));
    }

    [Fact]
    public void Folder_Save_DeletesFilesOfRemovedModules()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = DailyGift();
        folder.Save(project);

        folder.Save(project with { Modules = project.Modules.Remove(LoginModule) });

        Assert.False(File.Exists(Path.Combine(temp.Path, "modules", "Đăng nhập.json")));
        Assert.Single(folder.Load().Modules);
    }

    [Fact]
    public void Folder_Save_CaseOnlyRename_RenamesTheFile()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = DailyGift();
        folder.Save(project);

        ModuleModel renamed = project.Modules[GiftModule] with { Name = "NHẬN QUÀ" };
        folder.Save(project with { Modules = project.Modules.Remove(GiftModule).Add(renamed.Name, renamed) });

        string[] files = Directory.GetFiles(Path.Combine(temp.Path, "modules")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;
        Assert.Equal(["NHẬN QUÀ.json", "Đăng nhập.json"], files);
        Assert.Equal("NHẬN QUÀ", folder.Load().Modules["nhận quà"].Name);
    }

    [Fact]
    public void Folder_Save_FailureBeforeMoving_LeavesEveryFileAsItWas()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = DailyGift();
        folder.Save(project);
        string projectJson = File.ReadAllText(Path.Combine(temp.Path, "project.json"));
        // A directory where the temp file of the gift module must go makes writing it fail.
        Directory.CreateDirectory(Path.Combine(temp.Path, "modules", "Nhận quà.json.tmp"));

        ProjectModel changed = project with { Description = "changed" };
        changed = changed.EditModule(GiftModule, m => m with { Description = "changed" });
        Assert.ThrowsAny<Exception>(() => folder.Save(changed));

        Assert.Equal(projectJson, File.ReadAllText(Path.Combine(temp.Path, "project.json")));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal("Nhận quà ngày", folder.Load().Description);
    }

    [Fact]
    public void Folder_StaleTempFiles_AreDeletedOnLoadAndSave()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        folder.Save(DailyGift());
        string moduleTemp = Path.Combine(temp.Path, "modules", "Nhận quà.json.tmp");
        string projectTemp = Path.Combine(temp.Path, "project.json.tmp");
        string orphanTemp = Path.Combine(temp.Path, "modules", "Mới.json.tmp");
        File.WriteAllText(moduleTemp, "{ half");
        File.WriteAllText(projectTemp, "{ half");
        File.WriteAllText(orphanTemp, "{ half");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(moduleTemp, old);
        File.SetLastWriteTimeUtc(projectTemp, old);

        Assert.Equal(2, folder.Load().Modules.Count);
        Assert.False(File.Exists(moduleTemp));
        Assert.False(File.Exists(projectTemp));
        Assert.False(File.Exists(orphanTemp));
        Assert.Empty(folder.KeptTempFiles);

        File.WriteAllText(moduleTemp, "{ half");
        folder.Save(DailyGift());
        Assert.False(File.Exists(moduleTemp));
    }

    [Fact]
    public void Folder_TempFileNewerThanItsTarget_IsKeptOnLoadAndReported()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        folder.Save(DailyGift());
        string projectTemp = Path.Combine(temp.Path, "project.json.tmp");
        File.WriteAllText(projectTemp, "{ newer work");
        File.SetLastWriteTimeUtc(Path.Combine(temp.Path, "project.json"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(2, folder.Load().Modules.Count);

        Assert.True(File.Exists(projectTemp));
        Assert.Equal([projectTemp], folder.KeptTempFiles);

        folder.Save(DailyGift());
        Assert.False(File.Exists(projectTemp));
    }

    [Fact]
    public void Folder_Save_FailureWhileMoving_KeepsProjectFileOldAndLeavesNoTempFiles()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = DailyGift();
        folder.Save(project);
        string projectJson = File.ReadAllText(Path.Combine(temp.Path, "project.json"));
        string gift = Path.Combine(temp.Path, "modules", "Nhận quà.json");
        ProjectModel changed = project with { Description = "changed" };
        changed = changed.EditModule(GiftModule, m => m with { Description = "changed" });
        // A locked target makes moving the module file fail; the project file would be moved after it.
        using FileStream locked = new(gift, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.ThrowsAny<Exception>(() => folder.Save(changed));

        Assert.Equal(projectJson, File.ReadAllText(Path.Combine(temp.Path, "project.json")));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Folder_Save_DoesNotRewriteUnchangedFiles()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        ProjectModel project = DailyGift();
        folder.Save(project);
        string path = Path.Combine(temp.Path, "modules", "Đăng nhập.json");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);

        folder.Save(project.EditModule(GiftModule, m => m with { Description = "changed" }));

        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void Json_IsStable_SortedIndentedLfAndReadable()
    {
        ProjectModel a = DailyGift();
        ProjectModel b = DailyGift();
        // Same content inserted in another order must give the same bytes.
        a = a with { Settings = a.Settings.Add("zeta", JsonValues.From(1)) };
        b = b with
        {
            Settings = ModelDefaultsForTests.EmptyMap
                .Add("zeta", JsonValues.From(1))
                .Add("resolution", JsonValues.Parse("""{"width":1280,"height":720}""")),
        };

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
        ModuleModel module = ModuleModel.Create("Login") with
        {
            Graph = new GraphModel
            {
                Nodes = [Node("in", "flow.entry"), Node("ok", "flow.return", ("result", "success"))],
                Edges = [Edge("in", "next", "ok")],
            },
        };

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

    [Fact]
    public void Json_UnknownProperties_SurviveReadAndWrite()
    {
        // Written by a newer build or a plugin: every level has a property this build does not know.
        const string module = """
            {
              "schemaVersion": 1,
              "name": "Login",
              "outputs": ["success"],
              "variables": [{ "name": "v", "type": "string", "unit": "px" }],
              "graph": {
                "nodes": [{ "id": "in", "type": "flow.entry", "color": "#ff0000" }],
                "edges": [{ "from": "in", "branch": "next", "to": "in", "bend": [1, 2] }],
                "groups": [{ "name": "g" }]
              },
              "zAuthor": "plugin",
              "aTags": ["x"]
            }
            """;

        ModuleModel model = GraphJson.DeserializeModule(module);
        string written = GraphJson.SerializeModule(model);
        ModuleModel again = GraphJson.DeserializeModule(written);

        Assert.Equal(written, GraphJson.SerializeModule(again));
        Assert.Equal("plugin", model.ExtensionData["zAuthor"].GetString());
        Assert.Equal("#ff0000", model.Graph.Nodes[0].ExtensionData["color"].GetString());
        Assert.Equal(2, model.Graph.Edges[0].ExtensionData["bend"].GetArrayLength());
        Assert.True(model.Graph.ExtensionData.ContainsKey("groups"));
        Assert.Equal("px", model.Variables[0].ExtensionData["unit"].GetString());
        Assert.Contains("\"zAuthor\": \"plugin\"", written);
        // Unknown properties come after the known ones, sorted, so the output does not depend on the input order.
        Assert.True(written.IndexOf("\"aTags\"", StringComparison.Ordinal) < written.IndexOf("\"zAuthor\"", StringComparison.Ordinal));
        Assert.True(written.IndexOf("\"graph\"", StringComparison.Ordinal) < written.IndexOf("\"aTags\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Json_UnknownProjectProperty_SurvivesFolderRoundTrip()
    {
        using TempDirectory temp = new();
        ProjectFolder folder = new(temp.Path);
        folder.Save(DailyGift());
        string path = Path.Combine(temp.Path, "project.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"name\": \"Demo game\",", "\"name\": \"Demo game\",\n  \"future\": 42,"));

        folder.Save(folder.Load());

        Assert.Equal(42, folder.Load().ExtensionData["future"].GetInt32());
        Assert.Contains("\"future\": 42", File.ReadAllText(path));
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
        folder.Save(DailyGift());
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
    [InlineData("..", false)]
    [InlineData("../evil", false)]
    [InlineData("a\\b", false)]
    [InlineData("a<b", false)]
    [InlineData("a|b", false)]
    [InlineData("a*b", false)]
    [InlineData("a\u0001b", false)]
    [InlineData("a:b", false)]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    [InlineData("COM\u00B9", false)]
    [InlineData("lpt\u00B3.json", false)]
    [InlineData("CONIN$", false)]
    [InlineData("conout$", false)]
    [InlineData(".hidden", false)]
    [InlineData("COM10", true)]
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
