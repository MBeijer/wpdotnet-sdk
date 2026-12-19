using Devsense.PHP.Syntax;
using Devsense.PHP.Syntax.Ast;
using Devsense.PHP.Text;
using System.Text;

namespace PeachPied.WordPress.Rider;

// Run outside Rider's UI and backend processes. Parse source only, without
// loading assemblies from the solution or executing PHP or project targets.
internal sealed class PhpIndex : TreeVisitor
{
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var projects = new PhpProjects(Path.TrimEndingDirectorySeparator(Path.GetFullPath(args.Single())));
        foreach (var (root, visible) in projects.Roots())
        {
            Console.WriteLine($"P\t{root}\t{string.Join('\t', visible)}");
            foreach (var file in projects.Sources(root)) Index(file);
        }
        return 0;
    }

    static void Index(string file)
    {
        try
        {
            if (file.IndexOfAny(['\t', '\n', '\r']) >= 0) return;
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            if (!text.Contains("<?")) return;
            var unit = new CodeSourceUnit(text, file, Encoding.UTF8, Lexer.LexicalStates.INITIAL, LanguageFeatures.Basic, 0);
            try
            {
                unit.Parse(new BasicNodesFactory(unit), null);
                Console.WriteLine($"F\t{file}");
                new PhpIndex().VisitElement(unit.Ast);
            }
            finally { unit.Close(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Unable to index {file}: {ex.Message}");
        }
    }

    public override void VisitUseStatement(UseStatement statement)
    {
        foreach (var import in statement.Uses)
        {
            if (import is GroupUse group)
                foreach (var item in group.Uses) Import(item);
            else if (import is SimpleUse item) Import(item);
        }

        static void Import(SimpleUse item)
        {
            if (item.Alias.Kind == AliasKind.Constant) return;
            var prefix = item.Alias.Kind == AliasKind.Type ? "#" : "";
            Console.WriteLine($"C\t{item.NameSpan.Start}\t{prefix}{item.QualifiedName}");
            if (item.HasSeparateAlias)
                Console.WriteLine($"C\t{item.AliasSpan.Start}\t{prefix}{item.QualifiedName}");
        }
    }

    public override void VisitFunctionDecl(FunctionDecl declaration)
    {
        var ns = declaration.ContainingNamespace;
        var name = ns != null && ns.QualifiedName.HasValue
            ? new QualifiedName(declaration.Name, ns.QualifiedName.QualifiedName.Namespaces)
            : new QualifiedName(declaration.Name);
        Console.WriteLine($"D\t{declaration.Name.Span.Start}\t{name}");
        base.VisitFunctionDecl(declaration);
    }

    public override void VisitNamedTypeDecl(NamedTypeDecl type)
    {
        Console.WriteLine($"D\t{type.Name.Span.Start}\t#{type.QualifiedName}");
        foreach (var trait in type.Members.OfType<TraitsUse>().SelectMany(t => t.TraitsList))
            Console.WriteLine($"B\t{type.QualifiedName}\t{trait.QualifiedName}");
        if (type.BaseClass != null)
            Console.WriteLine($"B\t{type.QualifiedName}\t{type.BaseClass.ClassName}");
        foreach (var method in type.Members.OfType<MethodDecl>())
            Console.WriteLine($"D\t{method.Name.Span.Start}\t{type.QualifiedName}::{method.Name.Name.Value}");
        base.VisitNamedTypeDecl(type);
    }

    static string? Owner(TypeRef reference)
    {
        var owner = reference.QualifiedName?.ToString();
        if (reference.ContainingType is NamedTypeDecl type)
        {
            owner = owner?.ToLowerInvariant() switch
            {
                "self" or "static" => type.QualifiedName.ToString(),
                "parent" => type.BaseClass?.ClassName.ToString(),
                _ => owner
            };
        }
        return owner;
    }

    static void TypeUse(TypeRef reference)
    {
        if (Owner(reference) is { } name)
            Console.WriteLine($"C\t{reference.Span.Start}\t#{name}");
    }

    public override void VisitClassTypeRef(ClassTypeRef reference) => TypeUse(reference);
    public override void VisitTranslatedTypeRef(TranslatedTypeRef reference) => TypeUse(reference);
    public override void VisitReservedTypeRef(ReservedTypeRef reference) => TypeUse(reference);

    public override void VisitDirectStMtdCall(DirectStMtdCall call)
    {
        Console.WriteLine($"C\t{call.MethodName.Span.Start}\t{Owner(call.TargetType)}::{call.MethodName.Name.Value}");
        base.VisitDirectStMtdCall(call);
    }

    static string? Receiver(Expression expression)
    {
        if (expression is NewEx created) return Owner(created.ClassNameRef);
        if (expression is not DirectVarUse { IsMemberOf: null } variable) return null;
        if (variable.VarName.Value == "this")
            return (variable.ContainingType as NamedTypeDecl)?.QualifiedName.ToString();

        for (var scope = variable.ContainingElement; scope != null; scope = scope.ContainingElement)
        {
            if (scope is LambdaFunctionExpr) break;
            if (scope is not (MethodDecl or FunctionDecl)) continue;
            var signature = scope is MethodDecl method ? method.Signature : ((FunctionDecl)scope).Signature;
            foreach (var parameter in signature.FormalParams)
                if (parameter.Name.Name == variable.VarName && parameter.TypeHint is { } hint)
                    return Owner(hint);
            break;
        }
        return null;
    }

    public override void VisitDirectFcnCall(DirectFcnCall call)
    {
        if (call.IsMemberOf != null)
        {
            var owner = Receiver(call.IsMemberOf);
            Console.WriteLine($"C\t{call.NameSpan.Start}\t{owner}::{call.SimpleName.Value}");
        }
        else
        {
            var offset = call.NameSpan.End - call.FullName.OriginalName.Name.Value.Length;
            Console.WriteLine($"C\t{offset}\t{call.FullName.Name.QualifiedName}\t{call.FullName.FallbackName}");
        }
        base.VisitDirectFcnCall(call);
    }
}
