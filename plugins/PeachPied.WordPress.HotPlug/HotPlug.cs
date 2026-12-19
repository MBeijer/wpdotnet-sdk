using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.CodeAnalysis;
using Pchp.Core;
using PeachPied.WordPress.Standard;
using Convert = System.Convert;
using Location = Microsoft.CodeAnalysis.Location;

namespace PeachPied.WordPress.HotPlug;

sealed class HotPlug : IWpPlugin
{
	public string RootPath { get; }

	private static bool WatchForChanges => true;

	private readonly FolderCompiler[] _folders;

	private bool _wasbuilt;

	public HotPlug(string wpRootPath, IWpPluginLogger logger)
	{
		RootPath = wpRootPath;

		var compiler = new CompilerProvider(RootPath);

		_folders =
		[
			new(compiler, "wp-content/plugins", "wp-plugins", logger),
			new(compiler, "wp-content/themes", "wp-themes", logger),
		];
	}

	private void FoldersAction(Action<FolderCompiler> action)
	{
		for (var i = 0; i < _folders.Length; i++)
		{
			action(_folders[i]);
		}
	}

	private IEnumerable<Diagnostic> FoldersDiagnostic
	{
		get
		{
			var result = Enumerable.Empty<Diagnostic>();
			FoldersAction(f => result = result.Concat(f.LastDiagnostics));
			return result;
		}
	}

	/// <summary>
	/// In case of the first request,
	/// this invokes the compiler to build user's plugins and themes for the first time
	/// and initializes the file sytem watchers.
	/// </summary>
	private void FirstRequest()
	{
		if (_wasbuilt)
		{
			return;
		}

		//

		lock (this)
		{
			if (!_wasbuilt)
			{
				// compile plugins and themes on first use
				FoldersAction(f => f.Build(WatchForChanges));

				//
				_wasbuilt = true;
			}
		}
	}

	private PhpValue/*object|array|WP_Error*/EmptyApi(PhpValue/*false|object|array*/@override, string action, object args)
	{
		switch (action)
		{
			case "query_plugins":
			case "query_themes":
				return new PhpArray { PhpValue.Null };
			default:
				return false;
		}
	}

	ValueTask IWpPlugin.ConfigureAsync(WpApp app, CancellationToken token)
	{
		if (app.Context.TryGetConstant("WPDOTNET_HOTPLUG_ENABLE", out var evalue) && !(bool)evalue)
		{
			// docs/configuration/WPDOTNET_HOTPLUG_ENABLE

			// disable listing online plugins from dashboard
			app.OnAdminInit(() =>
			{
				// plugins_api
				app.AddFilter("plugins_api", new Func<PhpValue, string, object, PhpValue>(EmptyApi), accepted_args: 3);
				app.AddFilter("themes_api", new Func<PhpValue, string, object, PhpValue>(EmptyApi), accepted_args: 3);
			});

			//
			return ValueTask.CompletedTask;
		}

		FirstRequest();

		// delay the build action,
		// website is being just requested
		FoldersAction(f => f.PostponeBuild());

		// wp hooks:

		app.OnAdminInit(() =>
		{
			// render notices if there are compile time errors
			app.AdminNotices(() => CollectAdminNotices(app));
		});

		app.AdminMenu(() =>
		{
			var hook = app.AddManagementPage("Code Problems", "Code Problems", "install_plugins", "list-problems", output =>
			{
				var diagnostics = FoldersDiagnostic;
				var hasany      = diagnostics.Any();
				var maxseverity = hasany ? diagnostics.Max(d => d.Severity) : DiagnosticSeverity.Hidden;
				var overallicon = hasany ? IconHtml(maxseverity) : IconHtmlSuccess();

				output.Write($@"
<div style='margin:16px;'>
	<div><h1>Code Problems</h1></div>
	<div class='hide-if-no-js orange'>
		<div>{overallicon} {(maxseverity != 0 ? "Should be checked." : "No problems.")}</div>
	</div>
</div>");
				if (hasany)
				{
					output.Write("<div style='margin:24px;padding:8px;background:white;border:solid 1px #aaa;'>");

					output.Write(CreateDiagnosticsTable(diagnostics, true));

					output.Write("</div>");
				}

			}, 4);
			//app.AddFilter($"load-{hook}", new Action(() =>
			//{
			//    //
			//}));
		});

		//// ajax hook to get the currently loaded assemblies version:
		//app.AddAjaxAction(
		//    "hotplug_version",
		//    () => (_pluginsCompiler.VersionLoaded.GetHashCode() ^ _themesCompiler.VersionLoaded.GetHashCode()).ToString("X"));

		//// TODO: add script to the footer that periodically checks ajax_hotplug_version for changes,
		//// in such case it refreshes the page

		// ...

		return ValueTask.CompletedTask;
	}

	private static string IconHtml(Diagnostic d) => IconHtml(d.Severity);

	private static string IconHtml(DiagnosticSeverity severity) => severity switch
	{
		DiagnosticSeverity.Warning => IconHtml(Resources.notification_warn),
		DiagnosticSeverity.Error   => IconHtml(Resources.notification_error),
		_                          => IconHtml(Resources.notification_info),
	};

	private static string IconHtmlSuccess() => IconHtml(Resources.notification_success);

	private static string IconHtml(byte[] pngbytes)
	{
		if (pngbytes == null)
		{
			return null;
		}

		return $"<img style='width:1rem;height:1rem;user-select:none;' src='data:image/png;base64,{HttpUtility.HtmlAttributeEncode(Convert.ToBase64String(pngbytes))}' />";
	}

	private string LocationHtml(Location location)
	{
		const string pluginsprefix = "/wp-content/plugins/";

		if (location.SourceTree != null)
		{
			var pos = location.GetLineSpan().StartLinePosition;
			var path = location.SourceTree.FilePath
			                   .Replace(RootPath, "", StringComparison.InvariantCultureIgnoreCase)
			                   .Replace('\\', '/'); // plugin-editor expects forward slashes always

			var pathhtml = path;

			if (path.StartsWith(pluginsprefix))
			{
				var file = HttpUtility.UrlEncode(path.Substring(pluginsprefix.Length));
				pathhtml = $"<a href='/wp-admin/plugin-editor.php?file={file}'>{path}</a>";
			}

			return $"{pathhtml} ({pos.Line + 1},{pos.Character + 1})";
		}

		return null;
	}

	private string CreateDiagnosticsTable(IEnumerable<Diagnostic> diagnostics, bool showhidden = false)
	{
		if (diagnostics == null)
		{
			return string.Empty;
		}

		var rows = new List<string>();

		foreach (var d in diagnostics)
		{
			if (d.Severity == DiagnosticSeverity.Hidden && !showhidden)
			{
				continue;
			}

			var trstyle = (rows.Count % 2) == 1
				? "background-color:#eee;"
				: "";

			rows.Add($@"
<tr style='padding-left:8px;{trstyle}'>
    <td>{IconHtml(d)}</td>
    <td style='font-weight:500;'><a href='https://docs.peachpie.io/php/diagnostics/' target='_blank'>{d.Id}</a></td>
    <td>{LocationHtml(d.Location)}:</td>
    <td>{d.GetMessage()}</td>
</tr>
");

			var noticeclass = d.Severity == DiagnosticSeverity.Error ? "notice-error" : "notice-warning";

			//result.Append(@$"<div class=""notice {noticeclass} is-dismissible""><p>");
			//result.Append(d.ToString().Replace(RootPath, "", StringComparison.InvariantCultureIgnoreCase));
			//result.Append(@$"</p></div>");
		}

		return @"<table style='padding:8px;width:100%;'>" + string.Join("", rows) + "</table>";
	}

	private string CollectAdminNotices(ImmutableArray<Diagnostic> diagnostics)
	{
		var tablehtml = CreateDiagnosticsTable(diagnostics);
		if (string.IsNullOrEmpty(tablehtml))
		{
			return null;
		}

		return @"<div class='notice notice-warning is-dismissible' style='max-height:10.5rem;overflow-y:scroll;'>"
		       + tablehtml
		       + "</div>";
	}

	private string CollectAdminNotices(WpApp app)
	{
		var pagenow = app.Context.Globals["pagenow"].ToString();
		return pagenow switch
		{
			"plugins.php" => CollectAdminNotices(_folders.Single(f => f.AssemblyNamePrefix == "wp-plugins").LastDiagnostics),
			"themes.php"  => CollectAdminNotices(_folders.Single(f => f.AssemblyNamePrefix == "wp-themes").LastDiagnostics),
			_             => null,
		};
	}
}