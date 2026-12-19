using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Newtonsoft.Json;
using NuGet.Frameworks;
using NuGet.Packaging.Core;
using Pchp.Core;
using Pchp.Core.Utilities;
using Peachpied.WordPress.NuGetPlugins.Scheme;
using PeachPied.WordPress.Standard;

namespace Peachpied.WordPress.NuGetPlugins;

sealed class PackagesHelper
{
	/*
	 * Plugins are installed into a bin folder of our choice
	 * Since we frequently change runtime and API itself, plugins for older version are not compatible with newer version and so on:
	 * !! folder with plugins changes with every update !!
	 */

	public static readonly string InformationalVersion = typeof(WP).GetTypeInfo().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

	// NuGet resolves library and content assets independently for the running host.
	internal static string GetAssetDirectory(string root)
	{
		var target = NuGetFramework.Parse(AppContext.TargetFrameworkName);
		var folders = Directory.GetDirectories(root)
			.Select(path => (Path: path, Framework: NuGetFramework.ParseFolder(Path.GetFileName(path))))
			.Where(folder => !folder.Framework.IsUnsupported)
			.ToArray();
		var nearest = new FrameworkReducer().GetNearest(target, folders.Select(folder => folder.Framework));
		if (nearest == null)
		{
			throw new InvalidDataException($"No assets compatible with {target} in {root}.");
		}

		return folders.First(folder => folder.Framework.Equals(nearest)).Path;
	}

	private static string PackagesPath
	{
		get
		{
			var appass    = Assembly.GetEntryAssembly();
			var wpversion = InformationalVersion;

			// TODO: configurable "packages"

			return Path.Combine(Path.GetDirectoryName(appass.Location), "packages", wpversion);
		}
	}

	private static string PackagesJsonPath => Path.Combine(PackagesPath, "packages.json");

	public static string PluginFileToPluginId(string plugin_file)
	{
		// plugin_file is relative to the plugins directory, one of following:
		// - slug/pluginfile.php
		// - slug.php

		var dirname = Path.GetDirectoryName(plugin_file);
		var slug    = string.IsNullOrEmpty(dirname) ? Path.GetFileName(plugin_file) : dirname;

		return slug;
	}

	private static Packages GetPackagesJson()
	{
		var path = PackagesJsonPath;
		var json = File.Exists(path)
			? JsonConvert.DeserializeObject<Packages>(File.ReadAllText(PackagesJsonPath))
			: new();

		if (json.installed == null)
		{
			json.installed = Array.Empty<InstalledPackage>();
		}

		return json;
	}

	private static void SavePackagesJson(Packages json)
	{
		Directory.CreateDirectory(PackagesPath);
		File.WriteAllText(PackagesJsonPath, JsonConvert.SerializeObject(json));
	}

	private static Packages UpdatePackagesJson(Action<Packages> action)
	{
		var json = GetPackagesJson();
		action(json);
		SavePackagesJson(json);

		return json;
	}

	public void LoadPackages()
	{
		var packages = GetPackagesJson();
		foreach (var p in packages.installed)
		{
			var packageroot = Path.Combine(PackagesPath, p.pluginId);

			if (!Directory.Exists(packageroot)) continue;

			// load plugin:
			if (p.active)
			{
				LoadPackage(p);
			}

			// delete old versions:
			foreach (var d in Directory.GetDirectories(packageroot))
			{
				if (Path.GetFileName(d) != p.version)
				{
					try { Directory.Delete(d, true); } catch { }
				}
			}
		}
	}

	internal bool LoadPackage(string packageId)
	{
		var package = GetPackagesJson().installed.FirstOrDefault(p => p.pluginId == packageId);

		return LoadPackage(package);
	}

	internal bool LoadPackage(InstalledPackage package)
	{
		var loaded = false;

		if (package != null)
		{
			var packagepath = Path.Combine(PackagesPath, package.pluginId, package.version);

			if (Directory.Exists(packagepath))
			{
				foreach (var fname in Directory.GetFiles(packagepath, "*.dll"))
				{
					try
					{
						var ass = Assembly.LoadFrom(fname);
						foreach (var refass in ass.GetReferencedAssemblies())
						{
							if (refass.Name == "PeachPied.WordPress.Standard" && refass.Version != typeof(WpApp).Assembly.GetName().Version)
							{
								throw new FileLoadException($"The plugin '{package.pluginId}' is built for a different WpDotNet SDK version and won't be loaded.");
							}
						}

						Context.AddScriptReference(ass);
						loaded = true;
					}
					catch
					{
						// TOOD: log
					}
				}
			}
		}

		return loaded;
	}

	public void ActivatePackage(string packageId)
	{
		var json    = UpdatePackagesJson(_json => _json.SetActivate(packageId, true));
		var package = json.installed.FirstOrDefault(p => p.pluginId == packageId);

		LoadPackage(package);
	}

	public void DeactivatePackage(string packageId)
	{
		UpdatePackagesJson(json => json.SetActivate(packageId, false));

		// deactivate loaded scripts
		if (Context.TryGetScriptsInDirectory("", CurrentPlatform.NormalizeSlashes("wp-content/plugins/" + packageId), out var scripts))
		{
			foreach (var s in scripts)
			{
				Context.DeclareScript(s.Path, (_ctx, _locals, _this, _self) => PhpValue.False); // TODO: throw?
			}
		}
	}

	/// <summary>
	/// Installs the (unzipped) nuget package into <see cref="PackagesPath"/> directory.
	/// </summary>
	/// <param name="nugetContentPath">Content of the unzipped nuget.</param>
	/// <param name="nuspecreader">Outputs nuspec file.</param>
	/// <returns>Whether the installation was successful.</returns>
	public InstalledPackage InstallPackage(string nugetContentPath, out INuspecCoreReader nuspecreader)
	{
		var nuspecs = Directory.GetFiles(nugetContentPath, "*.nuspec");
		if (nuspecs.Length == 1)
		{
			var nuspec = new NuspecCoreReader(XDocument.Load(nuspecs[0]));

			// TODO: restore dependencies

			// copy lib to packages
			var dllsource = GetAssetDirectory(Path.Combine(nugetContentPath, "lib"));
			var dlltarget = Path.GetFullPath(Path.Combine(PackagesPath, nuspec.GetId(), nuspec.GetVersion().ToNormalizedString()));

			Directory.CreateDirectory(dlltarget);

			foreach (var fpath in Directory.GetFiles(dllsource))
			{
				var filetarget = Path.Combine(dlltarget, Path.GetFileName(fpath));
				if (!File.Exists(filetarget))
				{
					File.Move(fpath, filetarget);
				}
			}

			// TODO: try to delete old versions of the package

			//
			var package = new InstalledPackage
			{
				pluginId = nuspec.GetId(),
				version  = nuspec.GetVersion().ToNormalizedString(),
				active   = false
			};

			// add packageId to packages.json
			UpdatePackagesJson(json =>
			{
				json.Add(package);
			});

			//
			nuspecreader = nuspec;
			return package;
		}

		nuspecreader = null;
		return null;
	}

	public void UninstallPackage(string packageId)
	{
		UpdatePackagesJson(json => json.Remove(packageId));

		// remove packageId from packages.json
		DeactivatePackage(packageId);

		// delete versions:
		var packagePath = Path.Combine(PackagesPath, packageId);
		if (Directory.Exists(packagePath))
		{
			// delete dir packages/slug/
			foreach (var vdir in Directory.GetDirectories(packagePath))
			{
				try { Directory.Delete(vdir, true); } catch { }
			}

			try { Directory.Delete(packagePath, true); } catch { }
		}
	}
}