using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Pchp.CodeAnalysis;
using Pchp.Core;
using Pchp.Library;
using Peachpie.Library.MySql;
using Peachpie.Library.Network;
using Peachpie.Library.XmlDom;

namespace PeachPied.WordPress.HotPlug;

sealed class CompilerProvider(string rootPath)
{
	public string RootPath { get; } = rootPath ?? throw new ArgumentNullException(nameof(rootPath));

	private PhpCompilation  _compilation;
	private IAssemblySymbol _assemblytmp;

	private PhpCompilation CoreCompilation
	{
		get
		{
			if (_compilation == null)
			{
				if (Interlocked.CompareExchange(ref _compilation, CreateDefaultCompilation(), null) == null)
				{
					// bind reference manager, cache all references
					_assemblytmp = _compilation.Assembly;
				}
			}

			//
			return _compilation;
		}
	}

	private PhpCompilation CreateDefaultCompilation()
	{
		return PhpCompilation.Create("project",
		                             references: MetadataReferences().Select(CreateMetadataReference),
		                             syntaxTrees: [],
		                             options: new(
			                             specificDiagnosticOptions: IgnoredWarnings.Select(id => new KeyValuePair<string, ReportDiagnostic>(id, ReportDiagnostic.Hidden)),
			                             outputKind: OutputKind.DynamicallyLinkedLibrary,
			                             baseDirectory: RootPath,
			                             sdkDirectory: null));
	}

	public PhpCompilation CreateCompilation(string assemblyName, IEnumerable<PhpSyntaxTree> sources, bool debug)
	{
		var compilation = (PhpCompilation)CoreCompilation
		                                  //.WithLangVersion(languageVersion)
		                                  .WithAssemblyName(assemblyName)
		                                  .AddSyntaxTrees(sources)
			//.AddReferences(metadatareferences)
			;

		if (debug)
		{
			compilation = compilation.WithPhpOptions(compilation.Options.WithOptimizationLevel(OptimizationLevel.Debug).WithDebugPlusMode(true));
		}
		else
		{
			compilation = compilation.WithPhpOptions(compilation.Options.WithOptimizationLevel(OptimizationLevel.Release));
		}

		return compilation;
	}

	private static MetadataReference CreateMetadataReference(string path) => MetadataReference.CreateFromFile(path);

	/// <summary>
	/// Collect references we have to pass to the compilation.
	/// </summary>
	private static IEnumerable<string> MetadataReferences()
	{
		// implicit references
		var impl = new List<Assembly>(8)
		{
			typeof(object).Assembly,                 // mscorlib (or System.Runtime)
			typeof(Context).Assembly,      // Peachpie.Runtime
			typeof(Strings).Assembly,   // Peachpie.Library
			typeof(MySql).Assembly,
			typeof(CURLFunctions).Assembly,
			typeof(XmlDom).Assembly,
			typeof(WP).Assembly,                     // WordPress and its dependencies
		};

		var set = new HashSet<Assembly>();

		set.UnionWith(impl);
		set.UnionWith(Context.GetScriptReferences());  // PHP assemblies, excluding eval'ed code

		var todo = new List<Assembly>(set);

		for (var i = 0; i < todo.Count; i++)
		{
			foreach (var refname in todo[i].GetReferencedAssemblies())
			{
				Assembly refassembly;

				try
				{
					refassembly = Assembly.Load(refname);
				}
				catch (Exception)
				{
					continue;
				}

				if (refassembly != null && set.Add(refassembly))
				{
					todo.Add(refassembly);
				}
			}
		}

		return set.Select(ass => ass.Location);
	}

	/// <summary>
	/// Set of diagnostics that are not important for the user to know.
	/// </summary>
	public static readonly HashSet<string> IgnoredWarnings =
	[
		with(StringComparer.OrdinalIgnoreCase), "PHP0125", "PHP5006", "PHP5008",
		"PHP5010", "PHP5011", "PHP5026", "PHP5032",
		"PHP6002", "PHP6003", "PHP6005",
	];

}