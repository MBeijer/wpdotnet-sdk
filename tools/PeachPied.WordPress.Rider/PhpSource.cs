using Devsense.PHP.Text;

namespace PeachPied.WordPress.Rider;

internal static class PhpSource
{
    internal static (string File, Span Span)? Locate(string assembly, string relative, string type, string? member)
    {
        if (string.IsNullOrEmpty(assembly) || string.IsNullOrEmpty(relative) ||
            Path.IsPathRooted(relative) || relative.Split('/', '\\').Contains("..") ||
            !relative.EndsWith(".php", StringComparison.OrdinalIgnoreCase))
            return null;

        relative = relative.Replace('\\', '/');
        // A bridge can be compiled with a virtual installation path. Check its
        // physical source name too, always verifying the full PHP declaration.
        for (var dir = Directory.GetParent(assembly); dir != null; dir = dir.Parent)
        {
            foreach (var name in new[] { relative, Path.GetFileName(relative) }.Distinct())
            {
                var file = Path.Combine(dir.FullName, name);
                if (!File.Exists(file)) continue;

                var text = File.ReadAllText(file).ReplaceLineEndings("\n");
                if (PhpDeclaration.Find(text, file, type, member) is { } span)
                    return (file, span);
            }
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
                break;
        }
        return null;
    }
}
