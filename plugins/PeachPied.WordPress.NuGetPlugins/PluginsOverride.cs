using System;
using System.Collections.Generic;
using System.Composition;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Packaging.Core;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using Pchp.Core;
using Pchp.Library.DateTime;
using Peachpied.WordPress.NuGetPlugins.Protocol;
using PeachPied.WordPress.Standard;
using DateTime = System.DateTime;

namespace Peachpied.WordPress.NuGetPlugins;

[Export(typeof(IWpPluginProvider))]
sealed class Provider : IWpPluginProvider
{
	IEnumerable<IWpPlugin>/*!!*/IWpPluginProvider.GetPlugins(IServiceProvider provider, string wpRootPath)
	{
		yield return new PluginsOverride();
	}
}

/// <summary>
/// Plugin information object.
/// </summary>
[DebuggerDisplay("Plugin: {slug,nq} {version,nq}")]
sealed class PluginResult
{
	private static string                     DefaultIconFormat => "https://ps.w.org/{0}/assets/icon-256x256.png";
	private static Dictionary<string, string> _slugToIdentity = new(); // not needed anymore, just for sure

	private static string IdToSlug(PackageIdentity identity)
	{
		var slug = identity.Id.ToLowerInvariant().Replace('.', '-').Replace("--", "-");
		_slugToIdentity[slug] = identity.Id;
		return slug;
	}

	public static string SlugToId(string slug)
	{
		return _slugToIdentity.TryGetValue(slug, out var id) ? id : slug;
	}

	public PluginResult(RawPackageSearchMetadata p)
	{
		name       = p.Title;
		slug       = IdToSlug(p.Identity); //$"{p.Identity.Id},{p.Identity.}";
		downloaded = p.DownloadCount ?? 0;

		icons = new() { { "2x", p.IconUrl?.AbsoluteUri ?? string.Format(DefaultIconFormat, slug) } };

		short_description = p.Summary;
		sections          = new() { { "description", p.Description }, };

		if (p.Published.HasValue)
		{
			added = p.Published.Value.ToString("R");
		}

		if (p.RawVersions != null && p.RawVersions.Length != 0)
		{
			var lastupdate = p.RawVersions
			                  .Select(x => x.Published.HasValue ? x.Published.Value : DateTime.MinValue)
			                  .Max();
			last_updated = lastupdate.ToString("R");
		}
		//this.active_installs = -1;
		//this.rating = ...

		tags     = new((p.Tags ?? string.Empty).Split(new[] { ',' }));
		version  = p.Identity.Version.ToNormalizedString();
		author   = p.Authors;
		homepage = p.ProjectUrl?.AbsoluteUri;

		if (p.Identity is SourcePackageDependencyInfo srcpkg)
		{
			download_link = srcpkg.DownloadUri.AbsoluteUri;
		}
	}

	public string name;
	public string slug;
	public string version;
	public string author; // HTML: <a href.../>
	public string author_profile = null; // URL
	public string requires       = null;
	public string tested         = null;
	public string requires_php   = null;

	public int      rating      = 100; // 0 - 100
	public PhpArray ratings     = new(5);
	public int      num_ratings = 0;

	public int  active_installs = 1_000_000;
	public long downloaded;

	public string last_updated; // date
	public string added; // date
	public string homepage; // URL
	public string group = null;

	public PhpArray sections; // [description, installation, faq, changelog, screenshots]
	public PhpArray banners      = new(2); // [low => URL, high => URL]
	public PhpArray contributors = new(); // [username => profile_URL]

	public string   short_description; // text
	public string   download_link; // URL
	public PhpArray screenshots = null; // ??
	public PhpArray tags;
	public PhpArray versions    = null;  // [version => download_link] // ??
	public string   donate_link = string.Empty; // URL or ""
	public PhpArray icons; // [1x => URL, 2x => URL]

	public bool external = true;
}

sealed class QueryPluginsResult
{
	public PhpArray info; // [page, pages, results]
	public PhpArray plugins; // list of PluginResult
	public bool     external = true;
}

sealed class QueryThemesResult
{
	public PhpArray info; // [page : int, pages : int, results : int]
	public PhpArray themes; // ThemeResult[]
}

sealed class PluginsOverride : IWpPlugin
{
	private static   string         NuGetFeed => "https://feed.peachpie.io/wpdotnet/v3/index.json";
	private readonly PackagesHelper _packages = new();

	// package type version must match with the runtime!
	// Since PeachPie runtime changes a lot until <= 1.0.0, we need the exact version
	// so even plugins have to be compiled using the same runtime version as wpdotnet

	private static string WpPluginPackageType => $"wpdotnet-plugins-{PackagesHelper.InformationalVersion}"; // matches the value in PachPied.WordPress.Build.Plugin.targets
	private static string WpThemePackageType  => $"wpdotnet-themes-{PackagesHelper.InformationalVersion}";   // matches the value in PachPied.WordPress.Build.Plugin.targets

	private SourceRepository SourceRepository
	{
		get
		{
			// TODO: Cache

			List<Lazy<INuGetResourceProvider>> providers =
			[
				.. Repository.Provider.GetCoreV3(), //providers.AddRange(Repository.Provider.GetCoreV2());
			];
			//providers.AddRange(Repository.Provider.GetCoreV2());

			var packageSource    = new PackageSource(NuGetFeed);
			var sourceRepository = new SourceRepository(packageSource, providers);

			return sourceRepository;
		}
	}

	private PackageSearchResource  PackageSearchResource  => SourceRepository.GetResource<PackageSearchResource>();
	private RegistrationResourceV3 RegistrationResourceV3 => SourceRepository.GetResource<RegistrationResourceV3>();
	private RawSearchResourceV3    RawSearchResourceV3    => SourceRepository.GetResource<RawSearchResourceV3>();
	private ServiceIndexResourceV3 ServiceIndexResourceV3 => SourceRepository.GetResource<ServiceIndexResourceV3>();

	public PluginsOverride()
	{
		_packages.LoadPackages();
	}

	private static RawPackageSearchMetadata PackageSearchMetadataFromJObject(JObject metadata)
	{
		var p = metadata.FromJToken<RawPackageSearchMetadata>();

		if (p.RawVersions == null)
		{
			var versions = metadata[JsonProperties.Versions];
			if (versions != null)
			{
				p.RawVersions = versions.FromJToken<RawVersionInfo[]>();
			}
		}

		//
		return p;
	}

	private IEnumerable<RawPackageSearchMetadata> SearchFeed(PhpArray wp_args, string packageTypeTag, out int page, out int per_page, out int total_count)
	{
		var log = NullLogger.Instance;

		page     = (int)wp_args["page"] - 1;
		per_page = (int)wp_args["per_page"];

		// arr[browse|search|author|tag]
		var browse     = wp_args["browse"].AsString();
		var searchTerm = $"{wp_args["search"].AsString()} tags:{packageTypeTag}";

		var author                     = wp_args["author"].AsString();
		if (author != null) searchTerm += " author:" + author;  // todo: quotes

		var tag                     = wp_args["tag"].AsString();
		if (tag != null) searchTerm += " tags:" + tag; // todo: quotes

		if (browse != null)
		{
			switch (browse)
			{
				case "featured":
				case "popular":
				case "new":         // theme
				case "favorites":   // theme, wp_args["user"]
				case "beta":
				case "recommended": // = premium
				default:
					break;
			}
		}

		var searchFilter = new SearchFilter(includePrerelease: browse == "beta" || true/*always beta*/)
		{
			//PackageTypes = packageTypes,
		};

		//var results = PackageSearchResource.SearchAsync(
		//    "", new SearchFilter(true),
		//    skip: page * per_page, take: per_page, log: null, cancellationToken: CancellationToken.None).Result.ToList();

		var raw   = RawSearchResourceV3.SearchPage(searchTerm, searchFilter, page * per_page, per_page, log, CancellationToken.None).Result;
		var items = Enumerable.Empty<RawPackageSearchMetadata>();

		if (raw[JsonProperties.Data] is JArray jarr)
		{
			items = jarr.OfType<JObject>().Select(PackageSearchMetadataFromJObject);
		}

		total_count = raw["totalHits"].ToObject<int>();

		return items;
	}

	private PhpValue/*object|array|WP_Error*/PluginsApi(PhpValue result, string action, object args)
	{
		var arr = (PhpArray)PhpValue.FromClass(args);
		var log = NullLogger.Instance;

		switch (action)
		{
			case "query_plugins":

				var results = SearchFeed(arr, WpPluginPackageType, out var page, out var per_page, out var totalHits).ToList();

				return PhpValue.FromClass(new QueryPluginsResult
				{
					info = new()
					{
						{"page", page},
						{"pages", (totalHits / per_page) + ((totalHits % per_page) == 0 ? 0 : 1)},
						{"results", results.Count},
					},
					plugins = new(results.Select(_ => new PluginResult(_))),
				});

			case "plugin_information":

				var versions = RegistrationResourceV3.GetPackageMetadata(PluginResult.SlugToId(arr["slug"].ToString()), true, true, log, CancellationToken.None)
				                                     .Result
				                                     .Select(PackageSearchMetadataFromJObject);
				var p = versions.LastOrDefault();

				//var p = PackageMetadataResource.GetMetadataAsync(new PackageIdentity(arr["slug"].ToString(), new NuGet.Versioning.NuGetVersion("")), log, CancellationToken.None).Result;
				if (p != null)
				{
					var packageBaseAddress = ServiceIndexResourceV3.GetServiceEntryUri(ServiceTypes.PackageBaseAddress)?.AbsoluteUri;
					var id                 = p.Identity.Id.ToLowerInvariant();
					var version            = p.Identity.Version.ToNormalizedString().ToLowerInvariant();
					var url                = $"{packageBaseAddress}/{id}/{version}/{id}.{version}.nupkg";

					return PhpValue.FromClass(new PluginResult(p)
					{
						download_link = url
					});
				}

				return PhpValue.Null;

			case "hot_tags":
			case "hot_categories":
				// // stdClass { "name" => array("name", "slug", "count") }
				// return PhpValue.FromClass(
				//     new PhpArray()
				//     {

				//     }.AsStdClass()
				// );
				return false; // -> use regular WP API

			default:
				throw new ArgumentException(nameof(action));
		}
	}

	/// <summary>
	///
	/// </summary>
	/// <param name="override"></param>
	/// <param name="action"></param>
	/// <param name="args"></param>
	/// <returns></returns>
	private PhpValue/*object|array|WP_Error*/ThemesApi(PhpValue/*false|object|array*/@override, string action, object args)
	{
		var arr = (PhpArray)PhpValue.FromClass(args);
		var log = NullLogger.Instance;

		if (action == "query_themes")
		{
			var results = SearchFeed(arr, WpThemePackageType, out var page, out var per_page, out var totalHits).ToList();

			// return new QueryThemesResult;
			return PhpValue.FromClass(new QueryThemesResult
			{
				info = new()
				{
					{"page", page},
					{"pages", (totalHits / per_page) + ((totalHits % per_page) == 0 ? 0 : 1)},
					{"results", results.Count},
				},
				themes = new(results.Select(_ => new ThemeResult(_))),
			});
		}

		if (action == "theme_information")
		{
			var p = RegistrationResourceV3.GetPackageMetadata(PluginResult.SlugToId(arr["slug"].ToString()), true, true, log, CancellationToken.None)
			                              .Result
			                              .Select(PackageSearchMetadataFromJObject)
			                              .FirstOrDefault();

			if (p != null)
			{
				var packageBaseAddress = ServiceIndexResourceV3.GetServiceEntryUri(ServiceTypes.PackageBaseAddress)?.AbsoluteUri;
				var id                 = p.Identity.Id.ToLowerInvariant();
				var version            = p.Identity.Version.ToNormalizedString().ToLowerInvariant();
				var url                = $"{packageBaseAddress}/{id}/{version}/{id}.{version}.nupkg";

				return PhpValue.FromClass(new ThemeResult(p)
				{
					download_link = url
				});
			}

			return PhpValue.Null;
		}

		// default, fallback to WP API:

		return PhpValue.False;
	}

	private PhpValue InstallSourceSelection(string source)
	{
		var package = _packages.InstallPackage(source, out var nuspec);
		if (package != null)
		{
			// get content of the plugin to be copied to wp-content/[plugins|themes]/
			var assets = PackagesHelper.GetAssetDirectory(Path.Combine(source, "contentFiles", "any"));
			var contentsource = Path.Combine(assets, "wordpress", "wp-content");
			Debug.Assert(Directory.Exists(contentsource));

			foreach (var type in new[] { "plugins", "themes" })
			{
				var fullcontentsource = Path.Combine(contentsource, type, nuspec.GetId());
				if (Directory.Exists(fullcontentsource))
				{
					return fullcontentsource + "/";    // ends with / because wp expects so
				}
			}
		}

		// fallback to regular WP plugin, results in error
		return source; // PhpValue.FromClass( new WP_Error(...) );
	}

	private PhpValue PostInstall(bool response, PhpArray hook_extra, PhpArray result)
	{
		if (hook_extra != null && result != null && hook_extra["type"] == "plugin" && hook_extra["action"] == "install")
		{
			_packages.LoadPackage(result["destination_name"].AsString());
		}

		return result;
	}

	private void DeletePlugin(string plugin_file)
	{
		_packages.UninstallPackage(PackagesHelper.PluginFileToPluginId(plugin_file));
	}

	private void SwitchTheme(string new_name, WP_Theme new_theme, WP_Theme old_theme = null)
	{
		Trace.WriteLine($"Switching theme from {old_theme.stylesheet} to {new_theme.stylesheet} ...");

		_packages.DeactivatePackage(old_theme.stylesheet.ToString());
		_packages.ActivatePackage(new_theme.stylesheet.ToString());
	}

	ValueTask IWpPlugin.ConfigureAsync(WpApp app, CancellationToken token)
	{
		// postpone admin actions
		app.OnAdminInit(() =>
		{
			// plugins_api
			app.AddFilter("plugins_api", new Func<PhpValue, string, object, PhpValue>(PluginsApi), accepted_args: 3);
			app.AddFilter("themes_api", new Func<PhpValue, string, object, PhpValue>(ThemesApi), accepted_args: 3);
			app.AddFilter("delete_plugin", new Action<string>(DeletePlugin));
			app.AddFilter("upgrader_source_selection", new Func<string, PhpValue>(InstallSourceSelection), priority: 0);
			app.AddFilter("upgrader_post_install", new Func<bool, PhpArray, PhpArray, PhpValue>(PostInstall), priority: 0, accepted_args: 3);
			app.AddFilter("activate_plugin", new Action<string>(plugin_file => _packages.ActivatePackage(PackagesHelper.PluginFileToPluginId(plugin_file))));
			app.AddFilter("deactivate_plugin", new Action<string>(plugin_file => _packages.DeactivatePackage(PackagesHelper.PluginFileToPluginId(plugin_file))));
			app.AddFilter("switch_theme", new Action<string, WP_Theme, WP_Theme>(SwitchTheme), accepted_args: 3);
			app.AddFilter("install_plugins_tabs", new Func<PhpArray, PhpArray>(tabs => // remove unsupported tabs
			{
				//tabs.Remove(new IntStringKey("upload"));
				tabs.Remove(new IntStringKey("popular"));
				tabs.Remove(new IntStringKey("recommended"));
				tabs.Remove(new IntStringKey("favorites"));
				tabs["recommended"] = "Premium";
				return tabs;
			}));
			app.AddFilter("site_transient_update_themes", new Func<PhpValue, stdClass>(current =>
			{
				// TODO: wpdotnet check for version update
				return new PhpArray
				{
					{ "last_checked", DateTimeFunctions.time() },
					//{ "checked", [name => version] },
					//{ "response", [name => [package, url, new_version]] },
					//{ "no_update", [name => [package, url, new_version]] },
					//{ "translations", [] },
				}.ToObject();

			}), accepted_args: 1);
			app.AddFilter("site_transient_update_plugins", new Func<PhpValue, stdClass>(current =>
			{
				// TODO: wpdotnet check for version update
				return new PhpArray
				{
					{ "last_checked", DateTimeFunctions.time() },
					//{ "checked", [name => version] },
					//{ "response", [name => [package, url, new_version]] },
					//{ "no_update", [name => [package, url, new_version]] },
					//{ "translations", [] },
				}.ToObject();

			}), accepted_args: 1);

			// do not allow editing of .php files:
			app.AddFilter("editable_extensions", new Func<PhpArray, PhpArray>(editable_extensions =>
			{
				editable_extensions.Remove("php");
				return editable_extensions;
			}));


			// defined in PeachPied.WordPress.Standard: // app.Context.DefineConstant("FS_METHOD", "direct"); // overwrite how installing plugins is handled, skips the fs check

			//// ensure "themes" directory exists (always exists)
			//var themedir = app.Context.Call("get_theme_root");
			//try { Directory.CreateDirectory(themedir.ToString(app.Context)); }
			//catch { }
		});

		//
		return ValueTask.CompletedTask;
	}
}