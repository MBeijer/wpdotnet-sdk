using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.HotPlug;

/// <summary>
/// Compiles scripts in the given path into in-memory assembly, and loads them.
/// Watches for changes within the directory and re-compiles them.
/// </summary>
class FolderCompiler : IDisposable
{
	#region CompilationResult

	/// <summary>
	/// The result of successful compilation.
	/// </summary>
	[DebuggerDisplay("CompilationResult ({AssemblyName,nq})")]
	private sealed class CompilationResult
	{
		/// <summary>
		/// Informational assembly name.
		/// </summary>
		public string AssemblyName;

		/// <summary>
		/// Content of the compiled assembly.
		/// Can't be <c>null</c>.
		/// </summary>
		public byte[] RawAssembly;

		/// <summary>
		/// Optional. Content of the corresponding symbol file (portable PDB).
		/// </summary>
		public byte[] RawSymbols;

		/// <summary>
		/// Loads the assembly into app domain,
		/// processes contyained scripts and injects them into <see cref="Context"/>.
		/// </summary>
		public void Load()
		{
			// load in-memory assembly
			// parse its scripts and register them in Context
			Context.AddScriptReference(Assembly.Load(RawAssembly, RawSymbols));
		}
	}

	#endregion

	#region Fields & Properties

	private CompilerProvider Compiler { get; }

	/// <summary>
	/// Compilation helper.
	/// </summary>
	private FolderCompilation _compilation = new();

	/// <summary>Optional. Logger for build events.</summary>
	private IWpPluginLogger Logger { get; }

	/// <summary>
	/// The root folder absolute path. Usually ".../wordpress".
	/// </summary>
	public string RootPath => Compiler.RootPath;

	/// <summary>
	/// The path relative to <see cref="RootPath"/> being watched for scripts.
	/// </summary>
	public string SubPath { get; }

	/// <summary>
	/// Full path to the folder.
	/// Normalized slashes important for the file system watcher.
	/// </summary>
	public string FullPath => Path.GetFullPath(Path.Combine(RootPath, SubPath)); // normalize slashes

	/// <summary>
	/// The in-memory assembly name.
	/// </summary>
	public string AssemblyNamePrefix { get; }

	private int    _assemblyNameCounter;

	/// <summary>
	/// Top-level package directories owned by the precompiled assemblies.
	/// </summary>
	private HashSet<string> _ignored;

	/// <summary>
	/// Determines if the given file is allowed to be watched and compiled.
	/// </summary>
	private static bool IsAllowedFile(string fullpath) =>
		!fullpath.EndsWith(".phpstorm.meta.php", StringComparison.OrdinalIgnoreCase);

	private bool IsAllowedDirectory(string dir)
	{
		foreach (var exclude in s_excludeDirectories)
		{
			// check the path within the root
			var lookat = FullPath.Length;
			var match  = dir.IndexOf(exclude, lookat, StringComparison.InvariantCultureIgnoreCase);
			if (match >= 0)
			{
				// separated with / on both ends
				if ((match == 0 || dir[match - 1] == Path.DirectorySeparatorChar) &&
				    (match + exclude.Length == dir.Length || dir[match + exclude.Length] == Path.DirectorySeparatorChar))
				{
					// this directory is know it should not be compiled
					return false;
				}

				lookat = match + 1;
			}
		}

		//
		return true;
	}

	/// <summary>
	/// Optional. The file system watcher of <see cref="FullPath"/>.
	/// </summary>
	private FileSystemWatcher _fsWatcher;

	/// <summary>
	/// Successfully built assembly, waiting to be loaded in memory lazily.
	/// </summary>
	private CompilationResult _pendingBuild;

	/// <summary>
	/// Postponed action, invokes in-memory build and eventual inject into <see cref="Context"/>.
	/// </summary>
	private Timer _lazyActionTimer;

	private static TimeSpan s_ActionDelay => TimeSpan.FromSeconds(2.0);

	/// <summary>
	/// Flags signaling a file within <see cref="FullPath"/> has been changed
	/// and the folder needs to be rebuilt.
	/// </summary>
	private bool _filesDirty;

	/// <summary>
	/// Gets an identifier signaling the currently loaded compilation "version".
	/// </summary>
	public string VersionLoaded { get; private set; } = string.Empty;

	/// <summary>
	/// Gets the last compilation diagnostics.
	/// </summary>
	public ImmutableArray<Diagnostic> LastDiagnostics { get; private set; } = ImmutableArray<Diagnostic>.Empty;

	/// <summary>
	/// Directories excluded from the compilation.
	/// </summary>
	private static readonly string[] s_excludeDirectories =
	[
		// sometimes plugin zip contains the repository files, ignore it
		".svn",
		".git",
		// sometimes plugin zip contains tests, ignore it
		"tests",
		"test",
		// known directories containing files that should not be included
		// compilation may fail, or it's not desirable
		"cli",
		"composer-php52",
		$"jetpack-autoloader{Path.DirectorySeparatorChar}src",
		$"composer{Path.DirectorySeparatorChar}installers",
	];

	#endregion

	public FolderCompiler(CompilerProvider compiler, string subPath, string outputAssemblyName, IWpPluginLogger logger)
	{
		Compiler = compiler ?? throw new ArgumentNullException(nameof(compiler));
		SubPath  = subPath ?? string.Empty;
		Logger   = logger;

		AssemblyNamePrefix = outputAssemblyName ?? throw new ArgumentNullException(nameof(outputAssemblyName));
	}

	private void LogMessage(string message)
	{
		Logger?.Log(IWpPluginLogger.Severity.Message, message);
	}

	private string DiagnosticToString(Diagnostic d)
	{
		Debug.Assert(d != null);
		return $"{d.Id}: {d.GetMessage()} in {d.Location.SourceTree.FilePath}:{d.Location.GetLineSpan().StartLinePosition.Line + 1}";
	}

	private void LogDiagnostics(ImmutableArray<Diagnostic> diagnostics)
	{
		LastDiagnostics = diagnostics;

		//
		if (Logger == null)
		{
			return;
		}

		//
		var visible = diagnostics.Where(d => d.Severity != DiagnosticSeverity.Hidden);

		// log the diagnostics at once,
		// grouped by the severity
		foreach (var g in visible
			         .GroupBy(d => d.Severity switch
			         {
				         DiagnosticSeverity.Error   => IWpPluginLogger.Severity.Error,
				         DiagnosticSeverity.Warning => IWpPluginLogger.Severity.Warning,
				         _                          => IWpPluginLogger.Severity.Message
			         }))
		{
			Logger.Log(g.Key, string.Join(Environment.NewLine, g.Select(d => DiagnosticToString(d))));
		}
	}

	/// <summary>
	/// Synchronously build and load the scripts within <see cref="FullPath"/>.
	/// </summary>
	/// <param name="watch"
	/// >Whether to start watching the <see cref="FullPath"/> directory for changes.
	/// In such case, any change will result in compilation on a thread pool
	/// and eventual load into <see cref="Context"/> which effectively overrides previous compilation.
	/// </param>
	public void Build(bool watch)
	{
		DisposeWatcher();

		var fullpath = FullPath;

		if (!Directory.Exists(fullpath))
		{
			// folder does not exist
			// no compilation, no watch
			return;
		}

		if (_ignored == null)
		{
			// A package can contain optional integrations in directories with no
			// compiled scripts. Leave the entire package to the build that owns it.
			_ignored = Directory.EnumerateDirectories(fullpath)
				.Where(dir => Context.TryGetScriptsInDirectory(RootPath, dir, out _) ||
					Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
						.Any(child => Context.TryGetScriptsInDirectory(RootPath, child, out _)))
				.ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
		}

		if (TryBuild(debug: true, out var assembly))
		{
			assembly.Load();
		}

		if (watch)
		{
			// watch the directory for changes
			// recompile the directory if necessary and
			// inject the newly compiled scripts once the compilation is successfull

			_fsWatcher = new(fullpath, "*.php")
			{
				IncludeSubdirectories = true,
				NotifyFilter          = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.DirectoryName,
				EnableRaisingEvents   = true,
			};

			_fsWatcher.Created += (sender, e) => OnModified(e.FullPath, false);
			_fsWatcher.Deleted += (sender, e) => OnModified(e.FullPath, true);
			_fsWatcher.Changed += (sender, e) => OnModified(e.FullPath, false);
			_fsWatcher.Renamed += (sender, e) =>
			{
				OnModified(e.OldFullPath, true);
				OnModified(e.FullPath, false);
			};
		}
	}

	/// <summary>
	/// Schedules <see cref="LazyAction"/>.
	/// </summary>
	private void ScheduleNextAction(bool markdirty, TimeSpan delay)
	{
		if (_lazyActionTimer == null)
		{
			_lazyActionTimer = new(state => LazyAction(state), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		}

		// Context.DeclareScript(Path.Relative(RootPath, fname), () => ... )

		_filesDirty |= markdirty;

		_lazyActionTimer.Change(delay, Timeout.InfiniteTimeSpan);
	}

	private void LazyAction(object sender)
	{
		// nothing happened for a few seconds,
		// do the dirty work now
		if (_filesDirty)
		{
			_filesDirty = false;

			// TODO: needs some versioning (critical section)

			if (TryBuild(true, out _pendingBuild))
			{
				ScheduleNextAction(false, s_ActionDelay);
			}
		}
		else
		{
			var pending = Interlocked.Exchange(ref _pendingBuild, null);
			if (pending != null)
			{
				pending.Load();

				VersionLoaded = pending.AssemblyName;

				ScheduleNextAction(false, TimeSpan.FromSeconds(60.0));
			}
			else
			{
				// nothing happened for some time,
				// free the cache of syntax trees
				_compilation.InvalidateFiles();
			}
		}
	}

	private void OnModified(string fname, bool removed)
	{
		var end = fname.IndexOf(Path.DirectorySeparatorChar, FullPath.Length + 1);
		if (end < 0 || _ignored.Contains(fname[..end])) return;

		if (IsAllowedFile(fname) && IsAllowedDirectory(Path.GetDirectoryName(fname)))
		{
			_compilation.InvalidateFile(fname);

			ScheduleNextAction(true, s_ActionDelay);

			if (removed)
			{
				//Context.TryRemoveScript(...)
			}
		}
	}

	/// <summary>
	/// Postpone any pending operation a moment,
	/// the website has been just used.
	/// </summary>
	public void PostponeBuild()
	{
		if (_filesDirty || _pendingBuild != null)
		{
			ScheduleNextAction(false, s_ActionDelay);
		}
	}

	private bool TryBuild(bool debug, out CompilationResult assembly)
	{
		Debug.Assert(_ignored != null);

		var timeStart = DateTime.UtcNow;

		LogMessage($"Rebuilding '{FullPath}' ...");

		assembly = null;

		var sources = CollectSourceFiles();
		if (sources.Count == 0)
		{
			LogMessage("No files.");
			return false;
		}

		var assname = $"{AssemblyNamePrefix}+{Interlocked.Increment(ref _assemblyNameCounter)}";

		if (_compilation.Compile(Compiler, assname, debug, sources, out var diagnostics, out var rawassembly, out var rawsymbols))
		{
			// Assembly.Load()
			assembly = new()
			{
				AssemblyName = assname,
				RawAssembly  = rawassembly,
				RawSymbols   = rawsymbols,
			};
		}

		// log

		LogDiagnostics(diagnostics);

		LogMessage($"Build finished ({(assembly != null ? "Success" : "Fail")}) in {(DateTime.UtcNow - timeStart).ToString()}");

		return assembly != null;
	}

	private IReadOnlyCollection<string> CollectSourceFiles()
	{
		return
		[
			.. Directory.EnumerateDirectories(FullPath)
			            .Where(dir => !_ignored.Contains(dir))
			            .SelectMany(dir => Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).Prepend(dir))
			            .Where(IsAllowedDirectory)
			            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.php"))
			            .Where(IsAllowedFile), // exclude ignored files

		];
	}

	private void DisposeWatcher()
	{
		if (_fsWatcher != null)
		{
			_fsWatcher.Dispose();
			_fsWatcher = null;
		}
	}

	#region IDisposable

	public void Dispose()
	{
		DisposeWatcher();
	}

	#endregion
}
