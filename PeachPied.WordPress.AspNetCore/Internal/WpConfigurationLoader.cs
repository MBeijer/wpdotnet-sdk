using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyModel;
using Microsoft.Extensions.Options;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>
/// Provides methods of loading <see cref="WordPressConfig"/>.
/// </summary>
internal static class WpConfigurationLoader
{
	// Load dependencies before the site registers services from the compiled PHP bridge.
	internal static void LoadSiteModules()
	{
		// Site bridges can reference module types in their assembly metadata.
		// Load only the build's manifest in dependency order. The writable
		// WordPress content directories are never scanned for .NET assemblies.
		var directory = Path.Combine(AppContext.BaseDirectory, "WordPress.Modules");
		var manifest  = Path.Combine(directory, "modules.txt");
		if (File.Exists(manifest))
		{
			foreach (var module in File.ReadLines(manifest))
			{
				if (Path.GetFileName(module) != module || !module.EndsWith(".dll", StringComparison.Ordinal))
					throw new InvalidDataException($"Invalid WordPress module name '{module}'.");

				Context.AddScriptReference(Assembly.LoadFrom(Path.Combine(directory, module)));
			}
		}
	}

	extension(WordPressConfig config)
	{
		/// <summary>
		/// Adds implicit configuration values.
		/// Loads containers from dependency context.
		/// </summary>
		public WordPressConfig LoadDefaults()
		{
			var peachPiedWordPress = typeof(WP).Assembly.GetName().Name; // "PeachPied.WordPress"
			var wordPressStandard  = typeof(WpStandard).Assembly.GetName().Name; // "PeachPied.WordPress.Standard"

			// reads dependencies from app's DependencyContext
			foreach (var lib in DependencyContext.Default?.RuntimeLibraries ?? [])
			{
				if (lib.Type != "package" && lib.Type != "project")
				{
					continue;
				}

				var hasPeachPiedWordPress = false;
				var hasWordPressStandard  = false;

				foreach (var depName in lib.Dependencies.Select(s => s.Name))
				{
					hasPeachPiedWordPress |= depName == peachPiedWordPress;
					hasWordPressStandard  |= depName == wordPressStandard;
				}

				if (hasWordPressStandard || hasPeachPiedWordPress)
				{
					var ass = Assembly.Load(new AssemblyName(lib.Name));
					if (ass.GetType(Context.ScriptInfo.ScriptTypeName) != null)
					{
						// PHP assembly
						//(config.LegacyPluginAssemblies ??= new List<string>()).Add(ass.FullName);
						Context.AddScriptReference(ass);
					}
					else
					{
						// not PHP assembly
						// add as MEF composition container
						config.CompositionContainers.WithAssembly(ass);
					}
				}
			}

			//config.CompositionContainers
			//    //.WithAssembly(Assembly.GetEntryAssembly()) // {app} itself
			//    //.WithAssembly(typeof(Provider).Assembly)
			//    .WithAssembly(Assembly.Load("PeachPied.WordPress.NuGetPlugins"))
			//    ;

			//
			return config;
		}

		/// <summary>
		/// Loads configuration from appsettings file (<see cref="IConfiguration"/>).
		/// </summary>
		/// <exception cref="ArgumentNullException"></exception>
		public WordPressConfig LoadFromSettings(IServiceProvider services)
		{
            ArgumentNullException.ThrowIfNull(config);

            if (services.TryGetService<IConfiguration>(out var appconfig))
			{
				appconfig.GetSection("WordPress").Bind(config);
			}

			return config;
		}

		/// <summary>
		/// Loads configuration from <see cref="IConfigureOptions{WordPressConfig}"/> service.
		/// </summary>
		public WordPressConfig LoadFromOptions(IServiceProvider services)
		{
			if (services.TryGetService<IConfigureOptions<WordPressConfig>>(out var configService))
			{
				configService.Configure(config);
			}

			return config;
		}

		/// <summary>
		/// Loads settings from well-known environment variables.
		/// This might override values set previously.
		/// </summary>
		public WordPressConfig LoadFromEnvironment(IServiceProvider services)
		{
			if (string.IsNullOrEmpty(config.DbHost) || config.DbHost == "localhost")
			{
				// load known environment variables
				config.TryLoadAzureEnvVar(Environment.GetEnvironmentVariable("MYSQLCONNSTR_localdb"));
			}

			return config;
		}

		private bool TryLoadAzureEnvVar(string connectionString) =>
			ParseEnvironmentVar(
				connectionString,
				(name, value) =>
				{
					if (name.Equals("Data Source", StringComparison.OrdinalIgnoreCase))
					{
						config.DbHost = value;
						return true;
					}

					if (name.Equals("User Id", StringComparison.OrdinalIgnoreCase))
					{
						config.DbUser = value;
						return true;
					}

					if (name.Equals("Password", StringComparison.OrdinalIgnoreCase))
					{
						config.DbPassword = value;
						return true;
					}

					if (name.Equals("Database", StringComparison.OrdinalIgnoreCase))
					{
						config.DbName = value;
						return true;
					}

					return false;
				});
	}

	private static bool ParseEnvironmentVar(string value, Func<string, string, bool> keyValueFunc)
	{
		// parses the environment variable separated with semicolon
		// Template: NAME=VALUE;NAME=VALUE;...
		// not expecting ';' or quotes in the value

		if (string.IsNullOrEmpty(value)) return false;

		var gotValue = false;

		foreach (var pair in value.Split(';'))
		{
			var eq = pair.IndexOf('=');
			if (eq > 0 && eq < pair.Length)
			{
				gotValue |= keyValueFunc(
					pair.AsSpan(0, eq).Trim().ToString(),
					pair.AsSpan(eq + 1).Trim().ToString());
			}
		}

		return gotValue;
	}
}