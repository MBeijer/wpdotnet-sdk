using Devsense.PHP.Syntax;
using Devsense.PHP.Syntax.Ast;
using Devsense.PHP.Text;

namespace PeachPied.WordPress.Rider;

// Parse only the document named by PeachPie's metadata. Never execute site code.
internal sealed class PhpDeclaration(string type, string? member) : TreeVisitor
{
    private Span? match;

    public static Span? Find(string source, string file, string type, string? member)
    {
        var unit = new CodeSourceUnit(source, file, System.Text.Encoding.UTF8, Lexer.LexicalStates.INITIAL, LanguageFeatures.Basic, 0);
        try
        {
            unit.Parse(new BasicNodesFactory(unit), null);
            var visitor = new PhpDeclaration(type.TrimStart('\\'), member);
            visitor.VisitElement(unit.Ast);
            return visitor.match;
        }
        finally
        {
            unit.Close();
        }
    }

    public override void VisitNamedTypeDecl(NamedTypeDecl declaration)
    {
        if (!string.Equals(declaration.QualifiedName.ToString(), type, StringComparison.OrdinalIgnoreCase))
            return;

        if (member == null)
        {
            match = declaration.Name.Span;
            return;
        }

        foreach (var item in declaration.Members)
        {
            if (item is MethodDecl method && string.Equals(method.Name.Name.Value, member, StringComparison.OrdinalIgnoreCase))
                match = method.Name.Span;
            if (item is FieldDeclList fields)
                foreach (var field in fields.Fields)
                    if (field.Name.Value == member)
                        match = field.NameSpan;
        }
    }
}
