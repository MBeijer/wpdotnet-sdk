using JetBrains.Application.Parts;
using JetBrains.ReSharper.Feature.Services.Navigation;
using JetBrains.ReSharper.Feature.Services.Navigation.NavigationProviders;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.Util;

namespace PeachPied.WordPress.Rider;

[SolutionFeaturePart(Instantiation.DemandAnyThreadSafe)]
public sealed class PhpNavigationProvider(FileSystemPathNavigator navigator) :
    INavigationProvider<ICompiledElement>, INavigationProvider<CompiledElementNavigationInfo>
{
    public bool IsApplicable(CompiledElementNavigationInfo info) => IsApplicable(info.ElementToSearchIn);

    public IEnumerable<INavigationPoint> CreateNavigationPoints(CompiledElementNavigationInfo info) =>
        CreateNavigationPoints(info.ElementToSearchIn);

    private static IAttributeInstance? SourceAttribute(ICompiledElement element)
    {
        var type = element as ITypeElement ?? (element as ITypeMember)?.ContainingType;
        return type?.GetAttributeInstances(AttributesSource.Self)
            .FirstOrDefault(a => a.GetClrName().FullName == "Pchp.Core.PhpTypeAttribute" && a.PositionParameterCount >= 2);
    }

    public bool IsApplicable(ICompiledElement element) => SourceAttribute(element) != null;

    public IEnumerable<INavigationPoint> CreateNavigationPoints(ICompiledElement element)
    {
        if (element.Module is not IAssemblyPsiModule module || SourceAttribute(element) is not { } attr ||
            attr.PositionParameter(0).ConstantValue.StringValue is not string type ||
            attr.PositionParameter(1).ConstantValue.StringValue is not string relative)
            return [];

        var location = module.Assembly.Location;
        var path = location.AssemblyPhysicalPath.FullPath;
        var member = element is ITypeElement ? null : element is IConstructor ? "__construct" : element.ShortName;
        try
        {
            if (PhpSource.Locate(path, relative, type, member) is { } match)
            {
                var source = VirtualFileSystemPath.Parse(match.File, location.Context);
                var range = new TextRange(match.Span.Start, match.Span.End);
                return [navigator.CreateNavigationPoint(source, range, element.ShortName, relative)];
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return [];
    }
}
