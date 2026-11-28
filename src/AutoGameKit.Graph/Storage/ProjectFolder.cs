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

    /// <summary>Suffix of the files a save writes before moving them in place.</summary>
    public const string TempFileSuffix = ".tmp";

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

    /// <summary>
    /// Temp files the last <see cref="Load"/> kept because they are newer than the file they would
    /// replace: they may hold the work of a save that crashed after the first file was moved in
    /// place. Empty when there were none. The next <see cref="Save"/> overwrites them.
    /// </summary>
    public IReadOnlyList<string> KeptTempFiles { get; private set; } = [];

    public string GetModuleFilePath(string moduleName)
    {
        if (!ModuleNames.IsValid(moduleName))
            throw new ArgumentException($"'{moduleName}' is not a valid module name.", nameof(moduleName));
        return Path.Combine(ModulesDirectory, moduleName + ModuleFileExtension);
    }

    /// <summary>
    /// Reads <c>project.json</c> and every <c>modules/*.json</c>. Temp files left by a save that
    /// was interrupted are handled first, see <see cref="DeleteTempFiles"/>; the ones kept are
    /// listed in <see cref="KeptTempFiles"/>.
    /// </summary>
    /// <exception cref="GraphFormatException">A file cannot be read.</exception>
    public ProjectModel Load()
    {
        if (!Exists)
            throw new FileNotFoundException("Project file not found.", ProjectFilePath);
        KeptTempFiles = DeleteTempFiles();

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
    /// <list type="number">
    /// <item>Every changed file is written to a temp file first, so a failure while serializing or
    /// writing (disk full...) leaves every project file as it was.</item>
    /// <item>The temp files are then moved in place one after the other, module files first and
    /// <c>project.json</c> last, so the project file is the commit point. A crash in this short step
    /// can leave some files new and some old, but never a half written file; a move that fails
    /// removes the temp files still waiting.</item>
    /// <item>Module files of removed modules are deleted last, so a failure never loses a module that
    /// is still in the project.</item>
    /// </list>
    /// Module file names are compared ordinally: renaming a module by case only renames its file,
    /// also on file systems that ignore case.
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

        DeleteAllTempFiles();

        // Names as stored on disk; a case-insensitive file system may hold "login.json" for "Login".
        List<string> existing = ListModuleFiles();
        HashSet<string> wanted = new(StringComparer.Ordinal);
        List<PendingFile> pending = [];
        try
        {
            foreach (ModuleModel module in project.Modules.Values)
            {
                string fileName = module.Name + ModuleFileExtension;
                wanted.Add(fileName);
                // A file whose name differs only by case is renamed to the module's exact name.
                string? wrongCase = existing.Contains(fileName, StringComparer.Ordinal)
                    ? null
                    : existing.FirstOrDefault(x => string.Equals(x, fileName, StringComparison.OrdinalIgnoreCase));
                AddIfChanged(pending, GetModuleFilePath(module.Name), GraphJson.SerializeModule(module), wrongCase);
            }
            // Last, so it is moved last: the project file is the commit point of the save.
            AddIfChanged(pending, ProjectFilePath, GraphJson.SerializeProject(project), null);
        }
        catch
        {
            foreach (PendingFile file in pending)
                File.Delete(file.TempPath);
            throw;
        }

        try
        {
            foreach (PendingFile file in pending)
            {
                if (file.WrongCaseName is not null)
                    File.Move(Path.Combine(ModulesDirectory, file.WrongCaseName), file.Path);
                if (file.Content is not null)
                    File.Move(file.TempPath, file.Path, overwrite: true);
            }
        }
        catch
        {
            // Files already moved stay; the rest must not be left as temp files of this save.
            foreach (PendingFile file in pending)
            {
                try
                {
                    File.Delete(file.TempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            throw;
        }

        List<string> after = ListModuleFiles();
        foreach (string name in after)
        {
            if (wanted.Contains(name))
                continue;
            string? module = wanted.FirstOrDefault(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
            if (module is not null && !after.Contains(module, StringComparer.Ordinal))
            {
                // The only file of a kept module still has the wrong case: deleting it would lose the module.
                throw new IOException($"Module file '{name}' could not be renamed to '{module}'.");
            }
            // Removed module, or a stale twin differing by case on a case-sensitive file system.
            File.Delete(Path.Combine(ModulesDirectory, name));
        }
    }

    /// <summary>
    /// Cleans up the <c>*.tmp</c> files a save left behind in the project and modules folders.
    /// A temp file older than (or as old as) the file it would replace is stale and deleted, and so
    /// is one whose target does not exist (a new file never moved in place). A temp file newer than
    /// its target is kept: the save that wrote it may have crashed half way and it can hold work
    /// not yet in the target.
    /// </summary>
    /// <returns>Paths of the temp files that were kept.</returns>
    public IReadOnlyList<string> DeleteTempFiles()
    {
        List<string> kept = [];
        foreach (string directory in (string[])[RootPath, ModulesDirectory])
        {
            if (!Directory.Exists(directory))
                continue;
            foreach (string path in Directory.EnumerateFiles(directory, "*" + ModuleFileExtension + TempFileSuffix))
            {
                string target = path[..^TempFileSuffix.Length];
                if (File.Exists(target) && File.GetLastWriteTimeUtc(path) > File.GetLastWriteTimeUtc(target))
                    kept.Add(path);
                else
                    File.Delete(path);
            }
        }
        return kept;
    }

    // A save is about to write its own temp files and replace the targets, so older temp files go.
    private void DeleteAllTempFiles()
    {
        foreach (string directory in (string[])[RootPath, ModulesDirectory])
        {
            if (!Directory.Exists(directory))
                continue;
            foreach (string path in Directory.EnumerateFiles(directory, "*" + ModuleFileExtension + TempFileSuffix))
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

    private List<string> ListModuleFiles()
        => Directory.EnumerateFiles(ModulesDirectory, "*" + ModuleFileExtension)
            .Select(x => Path.GetFileName(x))
            .Where(x => x.EndsWith(ModuleFileExtension, StringComparison.OrdinalIgnoreCase))
            .ToList();

    // Skipping unchanged files keeps timestamps, so git and file watchers only see real edits.
    private static void AddIfChanged(List<PendingFile> pending, string path, string content, string? wrongCaseName)
    {
        if (wrongCaseName is null && File.Exists(path) && File.ReadAllText(path, _utf8NoBom) == content)
            return;
        bool unchanged = wrongCaseName is not null
            && File.ReadAllText(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, wrongCaseName), _utf8NoBom) == content;
        PendingFile file = new(path, path + TempFileSuffix, unchanged ? null : content, wrongCaseName);
        if (file.Content is not null)
            File.WriteAllText(file.TempPath, file.Content, _utf8NoBom);
        pending.Add(file);
    }

    /// <param name="Content">Null when only the case of the file name changes.</param>
    /// <param name="WrongCaseName">Current name of the file when it differs from the wanted one only by case.</param>
    private sealed record PendingFile(string Path, string TempPath, string? Content, string? WrongCaseName);
}
