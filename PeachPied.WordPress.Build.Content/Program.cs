using System.Text;
using System.Text.RegularExpressions;
using Devsense.PHP.Syntax;
using Devsense.PHP.Syntax.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Pchp.CodeAnalysis;

// The SDK passes its resolved reference and source lists, so this uses the same
// framework, PHP extensions and WordPress API as the calling project.
var root = Path.GetFullPath(args[0]);
var work = Path.GetFullPath(args[1]);
var manifest = Path.Combine(work, "modules.txt");
File.Delete(manifest);
var platform = File.ReadLines(Path.Combine(work, "references.txt"))
    .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
var options = new PhpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    baseDirectory: root, sdkDirectory: null, optimizationLevel: PhpOptimizationLevel.Debug);
var parser = new PhpParseOptions(kind: SourceCodeKind.Regular, shortOpenTags: false);

PhpSyntaxTree Parse(string path) => PhpSyntaxTree.ParseCode(
    SourceText.From(File.ReadAllText(path), Encoding.UTF8), parser, PhpParseOptions.Default, path);

static string LocationOf(Diagnostic diagnostic)
{
    var span = diagnostic.Location.GetLineSpan();
    var position = span.StartLinePosition;
    return $"{span.Path}({position.Line + 1},{position.Character + 1})";
}

static bool IsPluginEntryPoint(PhpSyntaxTree tree)
{
    var text = tree.GetText();
    var header = text.ToString(new TextSpan(0, Math.Min(text.Length, 8192)));
    return Regex.IsMatch(header, @"^[ \t/*#@]*Plugin Name\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase);
}

var input = File.ReadAllLines(Path.Combine(work, "sources.txt"));
var entryPoints = Path.Combine(work, "compile.txt");

// Keep bootstrap scripts in the SDK project. Package boundaries follow the
// installed directories, including packages not present at the previous build.
var bootstrap = new List<PhpSyntaxTree>();
var packages = new SortedDictionary<string, List<PhpSyntaxTree>>(StringComparer.Ordinal);
foreach (var file in input.Order(StringComparer.Ordinal))
{
    var path = Path.GetRelativePath(root, file).Replace('\\', '/');
    var parts = path.Split('/');
    if (parts.Length < 4)
    {
        bootstrap.Add(Parse(file));
        continue;
    }

    var package = string.Join('/', parts.Take(3));
    if (!packages.TryGetValue(package, out var scripts)) packages[package] = scripts = [];
    scripts.Add(Parse(file));
}

// Follow literal bootstrap imports relative to the WordPress root, without
// loading every Composer development dependency into the web application.
var imports = new RootImports(root);
foreach (var source in bootstrap) imports.VisitElement(source.Root);
if (args.Contains("--site"))
{
    // A .NET site has no PHP entry assembly. Top-level plugins and their
    // literal imports must also be available through the module manifest.
    if (bootstrap.Count != 0)
    {
        var existing = input.ToHashSet(StringComparer.Ordinal);
        bootstrap.AddRange(imports.Files.Where(existing.Add).Select(Parse));
        packages.Add("wp-content", bootstrap);
    }
}
else
{
    File.WriteAllLines(entryPoints, bootstrap.Select(t => t.FilePath).Concat(imports.Files).Distinct());
}

// Packages can bundle independent copies of a PHP class. Compiling a copy
// alongside each caller binds it to a different CLR type, even if another
// package already autoloaded that name. Compile all competing declarations
// together, keeping each original script path for require and __DIR__.
var shared = SeparateSharedDeclarations(packages);
const string sharedModule = "Shared declarations";
if (shared.Count != 0)
    packages.Add(sharedModule, shared.Values.SelectMany(scripts => scripts).ToList());

// Resolve inheritance across packages before considering optional integrations.
// Compile providers before consumers, keeping mutually dependent packages together.
var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
foreach (var (package, scripts) in packages)
    foreach (var type in scripts.SelectMany(t => t.Types))
        owners.TryAdd(type.QualifiedName.ToString(), package);

var dependencies = new Dictionary<string, HashSet<string>>();
foreach (var (package, scripts) in packages)
{
    var required = dependencies[package] = [];
    // A bundled polyfill can share a name with a PHP runtime type. Only
    // reference another package if PeachPie cannot bind the parent without it.
    var candidates = (from tree in scripts
                      from type in tree.Types
                      from parent in type.ImplementsList.Append(type.BaseClass)
                      where parent != null
                      let owner = owners.GetValueOrDefault(parent.ClassName.ToString())
                      where owner != null && owner != package
                      select (tree, parent, owner)).ToList();
    if (candidates.Count == 0) continue;

    var check = PhpCompilation.Create("Bindings", scripts, platform, options: options);
    var unresolved = check.GetDeclarationDiagnostics()
        .Where(d => d.Id == "PHP4044")
        .Select(d => (d.Location.SourceTree, d.Location.SourceSpan.Start)).ToHashSet();
    foreach (var (tree, parent, owner) in candidates)
    {
        if (unresolved.Contains((tree, parent.Span.Start))) required.Add(owner);
    }
}

// Keep dependency discovery strict so installed providers always take priority.
// The final compilation can then preserve scripts with optional class declarations.
options = options.WithDeferredMissingBases(true);

// Module references are transitive. Only supply actual providers to the
// compiler, avoiding unrelated symbol conflicts and repeated metadata scans.
var providers = new Dictionary<string, HashSet<PortableExecutableReference>>();
var modules = new List<string>();
var failed = new List<string>();
while (dependencies.Count != 0)
{
    var group = NextGroup(dependencies);
    var required = group.SelectMany(key => dependencies[key]).Except(group).ToArray();
    foreach (var key in group) dependencies.Remove(key);
    // Still diagnose the consumer when another package failed. A failed
    // provider already prevents the entire manifest from being published.
    var references = required.Where(providers.ContainsKey).SelectMany(key => providers[key]).ToHashSet();
    var name = $"WordPress.Content.{modules.Count:D4}";
    var output = Path.Combine(work, name + ".dll");
    var label = string.Join(", ", group.Select(key => key == sharedModule
        ? $"{key} ({string.Join(", ", shared.Keys)})" : key));
    var sources = group.SelectMany(key => packages[key]).ToList();
    try
    {
        var compilation = PhpCompilation.Create(name, sources, platform.Concat(references), options: options);
        using var buffer = new MemoryStream();
        // Keep the source map with the compiled module wherever it is loaded.
        var result = compilation.Emit(buffer, options: new EmitOptions(
            debugInformationFormat: DebugInformationFormat.Embedded, pdbFilePath: name + ".pdb"));
        var invalidEntryPoint = false;
        foreach (var warning in result.Diagnostics.Where(d => d.Id == "PHP5039"))
        {
            // An unconditional missing base in a plugin entry point prevents activation.
            if (warning.Location.SourceTree is PhpSyntaxTree tree && IsPluginEntryPoint(tree) &&
                tree.Types.Any(t => !t.IsConditional && t.HeadingSpan.Contains(warning.Location.SourceSpan.Start)))
            {
                Console.Error.WriteLine($"{LocationOf(warning)}: error WPC004: {label}: {warning.GetMessage()}");
                invalidEntryPoint = true;
            }
            else
                Console.WriteLine($"{LocationOf(warning)}: warning {warning.Id}: {warning.GetMessage()}");
        }
        if (!result.Success || invalidEntryPoint)
        {
            foreach (var error in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
                Console.Error.WriteLine($"{LocationOf(error)}: error {error.Id}: {label}: {error.GetMessage()}");
            failed.Add(label);
            continue;
        }
        File.WriteAllBytes(output, buffer.ToArray());
        modules.Add(Path.GetFileName(output));
        references.Add(MetadataReference.CreateFromFile(output));
        foreach (var key in group) providers.Add(key, references);
        Console.WriteLine($"Compiled {label} ({sources.Count} PHP sources)");
    }
    catch (Exception ex) when (ex.GetBaseException() is NotImplementedException or NotSupportedException)
    {
        var cause = ex.GetBaseException();
        Console.Error.WriteLine($"error WPC002: {label}: {cause.TargetSite?.DeclaringType}.{cause.TargetSite?.Name}: {cause.Message}");
        failed.Add(label);
    }
}

if (failed.Count != 0)
{
    Console.Error.WriteLine($"error WPC003: Compilation failed for {string.Join(", ", failed)}");
    return 1;
}
// Rider can navigate global function calls in PHP without re-parsing the
// installed plugins. Keep this index in obj, outside the deployment manifest.
if (args.Contains("--site"))
{
    var functions = from tree in packages.Values.SelectMany(trees => trees).Distinct()
                    from function in tree.Functions
                    let ns = function.ContainingNamespace
                    let name = ns != null && ns.QualifiedName.HasValue
                        ? new QualifiedName(function.Name, ns.QualifiedName.QualifiedName.Namespaces)
                        : new QualifiedName(function.Name)
                    let position = tree.GetText().Lines.GetLinePosition(function.Name.Span.Start)
                    select $"{name}\t{position.Line}\t{position.Character}\t{Path.GetRelativePath(root, tree.FilePath)}";
    File.WriteAllLines(Path.Combine(work, "php-functions.tsv"), functions);
}
File.WriteAllLines(manifest, modules);
return 0;

static Dictionary<string, List<PhpSyntaxTree>> SeparateSharedDeclarations(
    SortedDictionary<string, List<PhpSyntaxTree>> packages)
{
    var declarations = from package in packages
                       from tree in package.Value
                       from type in tree.Types
                       select (package.Key, tree, name: type.QualifiedName.ToString());
    var sharedTrees = declarations.GroupBy(d => d.name, StringComparer.OrdinalIgnoreCase)
        .Where(group => group.Any(d => d.Key != group.First().Key))
        .SelectMany(group => group.Select(d => d.tree))
        .ToHashSet();

    var shared = new Dictionary<string, List<PhpSyntaxTree>>();
    foreach (var (key, scripts) in packages.ToArray())
    {
        var matches = scripts.FindAll(sharedTrees.Contains);
        if (matches.Count == 0) continue;

        shared.Add(key, matches);
        scripts.RemoveAll(sharedTrees.Contains);
        if (scripts.Count == 0) packages.Remove(key);
    }
    return shared;
}

// Select a package with no pending dependencies, or the smallest closed
// group when packages mutually extend one another.
static string[] NextGroup(Dictionary<string, HashSet<string>> pending)
{
    foreach (var (key, required) in pending)
        if (!required.Any(pending.ContainsKey)) return [key];

    HashSet<string> Reachable(string key)
    {
        HashSet<string> seen = [];
        var queue = new Stack<string>();
        queue.Push(key);
        while (queue.TryPop(out var current))
            if (seen.Add(current))
                foreach (var dependency in pending[current].Where(pending.ContainsKey))
                    queue.Push(dependency);
        return seen;
    }
    return pending.Keys.Select(Reachable).MinBy(set => set.Count)!.Order(StringComparer.Ordinal).ToArray();
}

sealed class RootImports(string root) : TreeVisitor
{
    public HashSet<string> Files { get; } = [];

    public override void VisitIncludingEx(IncludingEx expression)
    {
        if (expression.Target is BinaryEx { Operation: Operations.Concat, LeftExpr: GlobalConstUse constant, RightExpr: StringLiteral path }
            && constant.Name.ToString() == "ABSPATH")
        {
            var file = Path.GetFullPath(path.Value, root);
            if (file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(file))
                Files.Add(file);
        }
        base.VisitIncludingEx(expression);
    }
}
