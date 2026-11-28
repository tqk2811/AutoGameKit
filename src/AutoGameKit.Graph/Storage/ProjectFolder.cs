using System.Text;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Storage;

/// <summary>
/// A script project folder: everything needed to copy the project to another machine and run it.
/// <code>
/// project.json        module graph + settings
/// modules/&lt;name&gt;.json  command graph of each module
/// assets/             template images (paths in parameters are relative: assets/...)
/// crops/              crop data of templates (source capture, region, resolution)
/// qdrant/             local situation store, ignored by git (see .gitignore)
/// </code>
/// </summary>
public sealed class ProjectFolder
{
    public const string ProjectFileName = "project.json";
    public const string ModulesDirectoryName = "modules";
    public const string AssetsDirectoryName = "assets";
    public const string CropsDirectoryName = "crops";
    public const string QdrantDirectoryName = "qdrant";
    public const string SnapshotsDirectoryName = "snapshots";
    public const string GitIgnoreFileName = ".gitignore";
    public const string ModuleFileExtension = ".json";

    /// <summary>Written once when the folder has no <c>.gitignore</c>; never overwritten.</summary>
    public const string GitIgnoreTemplate =
        "# Local Qdrant data: binary and written continuously. Share the store through snapshots/ instead.\n" +
        "qdrant/\n";

    private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public ProjectFolder(string rootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        RootPath = Path.GetFullPath(rootPath);
    }

    public string RootPath { get; }

    public string ProjectFilePath => Path.Combine(RootPath, ProjectFileName);

    public string ModulesDirectory => Path.Combine(RootPath, ModulesDirectoryName);

    public bool Exists => File.Exists(ProjectFilePath);

    public string GetModuleFilePath(string moduleName)
    {
        if (!ModuleNames.IsValid(moduleName))
            throw new ArgumentException($"'{moduleName}' is not a valid module name.", nameof(moduleName));
        return Path.Combine(ModulesDirectory, moduleName + ModuleFileExtension);
    }

    /// <summary>Reads <c>project.json</c> and every <c>modules/*.json</c>.</summary>
    /// <exception cref="GraphFormatException">A file cannot be read.</exception>
    public ProjectModel Load()
    {
        if (!Exists)
            throw new FileNotFoundException("Project file not found.", ProjectFilePath);

        ProjectModel project = GraphJson.DeserializeProject(File.ReadAllText(ProjectFilePath, _utf8NoBom), ProjectFilePath);
        if (!Directory.Exists(ModulesDirectory))
            return project;

        Dictionary<string, ModuleModel> modules = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(ModulesDirectory, "*" + ModuleFileExtension).Order(StringComparer.Ordinal))
        {
            ModuleModel module = GraphJson.DeserializeModule(File.ReadAllText(path, _utf8NoBom), path);
            string fileStem = Path.GetFileNameWithoutExtension(path);
            if (!string.Equals(module.Name, fileStem, StringComparison.OrdinalIgnoreCase))
                throw new GraphFormatException($"Module name '{module.Name}' does not match the file name.", path);
            // File name wins on case differences so the next save does not rename the file.
            module = module with { Name = fileStem };
            if (!modules.TryAdd(module.Name, module))
                throw new GraphFormatException($"Duplicate module '{module.Name}'.", path);
        }
        return project with { Modules = ProjectModel.CreateModules(modules.Values) };
    }

    /// <summary>
    /// Writes <c>project.json</c> and one file per module, deletes module files of removed modules,
    /// creates <c>assets/</c> and <c>crops/</c>, and writes the template <c>.gitignore</c> if missing.
    /// </summary>
    public void Save(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (ModuleModel module in project.Modules.Values)
        {
            if (!ModuleNames.IsValid(module.Name))
                throw new ArgumentException($"'{module.Name}' is not a valid module name.", nameof(project));
        }

        Directory.CreateDirectory(RootPath);
        Directory.CreateDirectory(ModulesDirectory);
        Directory.CreateDirectory(Path.Combine(RootPath, AssetsDirectoryName));
        Directory.CreateDirectory(Path.Combine(RootPath, CropsDirectoryName));

        string gitIgnorePath = Path.Combine(RootPath, GitIgnoreFileName);
        if (!File.Exists(gitIgnorePath))
            File.WriteAllText(gitIgnorePath, GitIgnoreTemplate, _utf8NoBom);

        WriteIfChanged(ProjectFilePath, GraphJson.SerializeProject(project));

        HashSet<string> written = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModuleModel module in project.Modules.Values)
        {
            string path = GetModuleFilePath(module.Name);
            WriteIfChanged(path, GraphJson.SerializeModule(module));
            written.Add(Path.GetFileName(path));
        }

        foreach (string path in Directory.EnumerateFiles(ModulesDirectory, "*" + ModuleFileExtension))
        {
            if (!written.Contains(Path.GetFileName(path)))
                File.Delete(path);
        }
    }

    /// <summary>
    /// True when <paramref name="relativePath"/> is a safe project-relative path (no rooted path,
    /// no <c>..</c>) and the file exists.
    /// </summary>
    public bool AssetExists(string relativePath)
        => IsSafeRelativePath(relativePath) && File.Exists(Path.Combine(RootPath, relativePath));

    /// <summary>A path stored in a parameter must stay inside the project folder.</summary>
    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return false;
        string[] parts = relativePath.Split('/', '\\');
        return parts.All(x => x.Length > 0 && x != "." && x != "..") && parts[0].IndexOf(':') < 0;
    }

    // Skipping unchanged files keeps timestamps, so git and file watchers only see real edits.
    // Writes go to a temp file first so a crash never leaves a half written file.
    private static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path) && File.ReadAllText(path, _utf8NoBom) == content)
            return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, content, _utf8NoBom);
        File.Move(temp, path, overwrite: true);
    }
}
