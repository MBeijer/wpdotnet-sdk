using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PeachPied.WordPress.Rider;

internal sealed class PhpProjects
{
    readonly Dictionary<string, HashSet<string>> references = new();
    readonly HashSet<string> directories = new();

    public PhpProjects(string root)
    {
        foreach (var solution in Directory.EnumerateFiles(root, "*.sln"))
        foreach (var line in File.ReadLines(solution))
        {
            var match = Regex.Match(line, """^Project\(.*?\).*?=\s*"[^"]+",\s*"([^"]+\.[^"]*proj)",""", RegexOptions.IgnoreCase);
            if (match.Success) AddProject(Resolve(root, match.Groups[1].Value));
        }
        foreach (var solution in Directory.EnumerateFiles(root, "*.slnx"))
        foreach (var project in XDocument.Load(solution).Descendants("Project"))
            if (project.Attribute("Path") is { } path) AddProject(Resolve(root, path.Value));
        if (references.Count == 0)
        {
            foreach (var project in Directory.EnumerateFiles(root, "*.*proj")) AddProject(project);
            if (references.Count == 0) references[root] = [];
        }
    }

    static string Resolve(string dir, string path) => Path.GetFullPath(path.Replace('\\', '/'), dir);

    void AddProject(string project)
    {
        if (!File.Exists(project) || !references.TryAdd(project, [])) return;
        var dir = Path.GetDirectoryName(project)!;
        directories.Add(dir);
        var deps = references[project];
        // Restore resolves conditional references, MSBuild properties and SDK imports.
        var assets = Path.Combine(dir, "obj", "project.assets.json");
        if (File.Exists(assets))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(assets));
            var restore = json.RootElement.GetProperty("project").GetProperty("restore");
            if (restore.GetProperty("projectPath").GetString() == project)
                foreach (var framework in restore.GetProperty("frameworks").EnumerateObject())
                    if (framework.Value.TryGetProperty("projectReferences", out var projects))
                        foreach (var dep in projects.EnumerateObject()) deps.Add(Resolve(dir, dep.Name));
        }

        // Build-only references (ReferenceOutputAssembly=false) may not be
        // present in NuGet's graph. Read literal local imports without running MSBuild.
        var visited = new HashSet<string>();
        void ReadReferences(string file)
        {
            if (!File.Exists(file) || !visited.Add(file)) return;
            var here = Path.GetDirectoryName(file)!;
            foreach (var item in XDocument.Load(file).Descendants())
            {
                bool import = item.Name.LocalName == "Import";
                if (!import && item.Name.LocalName != "ProjectReference") continue;
                var path = item.Attribute(import ? "Project" : "Include")?.Value
                    .Replace("$(MSBuildThisFileDirectory)", here + Path.DirectorySeparatorChar)
                    .Replace("$(MSBuildProjectDirectory)", dir);
                if (string.IsNullOrEmpty(path) || path.IndexOfAny(['$', '*', '?', '@']) >= 0) continue;
                if (import) ReadReferences(Resolve(here, path));
                else if (!File.Exists(assets) || item.Attribute("ReferenceOutputAssembly")?.Value == "false")
                    deps.Add(Resolve(dir, path));
            }
        }
        ReadReferences(project);
        foreach (var dep in deps) AddProject(dep);
    }

    public IEnumerable<(string directory, IEnumerable<string> visible)> Roots()
    {
        foreach (var group in references.Keys.GroupBy(p => File.Exists(p) ? Path.GetDirectoryName(p)! : p))
        {
            var seen = new HashSet<string>();
            var pending = new Stack<string>(group);
            while (pending.TryPop(out var project))
                if (seen.Add(project) && references.TryGetValue(project, out var deps))
                    foreach (var dep in deps) pending.Push(dep);
            yield return (group.Key, seen.Where(File.Exists).Select(p => Path.GetDirectoryName(p)!).Append(group.Key).Distinct());
        }
    }

    public IEnumerable<string> Sources(string root)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.php", options)) yield return file;
            foreach (var child in Directory.EnumerateDirectories(dir, "*", options))
                if (!directories.Contains(child) && Path.GetFileName(child) is not ("obj" or "bin" or "node_modules"))
                    pending.Push(child);
        }
    }
}
