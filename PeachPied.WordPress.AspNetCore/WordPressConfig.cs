using System;
using System.Collections.Generic;
using System.Composition.Hosting;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore;

/// <summary>
/// WordPress configuration.
/// The configuration is loaded into WordPress before every request.
/// </summary>
public class WordPressConfig
{
	// DATABASE:

	/// <summary>MySQL database name.</summary>
	public string DbName { get; set; } = "wordpress";

	/// <summary>MySQL database user name.</summary>
	public string DbUser { get; set; } = "root";

	/// <summary>MySQL database password.</summary>
	public string DbPassword { get; set; }

	/// <summary>MySQL host.</summary>
	public string DbHost { get; set; } = "localhost";

	/// <summary>Reuse MySQL connections across requests, resetting the session on checkout.</summary>
	public bool EnableDbConnectionPooling { get; set; } = true;

	//

	/// <summary>WordPress Database Table prefix.</summary>
	/// <remarks>
	/// You can have multiple installations in one database if you give each
	/// a unique prefix. Only numbers, letters, and underscores please!
	/// </remarks>
	public string DbTablePrefix { get; set; } = "wp_";

	/// <summary>
	/// Controls the <c>WP_SITEURL</c> configuration constant.
	/// The value defined is the address where your WordPress core files reside. It should include the http:// part too. Do not put a slash “/” at the end.
	/// </summary>
	public string SiteUrl
	{
		get => _siteUrl;
		set
		{
			if (!string.IsNullOrEmpty(value))
			{
				if (!value.StartsWith("http"))
					throw new ArgumentException("SiteUrl must start with http:// or https://.");
				if (value.EndsWith('/'))
					throw new ArgumentException("SiteUrl must not have trailing slash.");
			}

			_siteUrl = value;
		}
	}

	private string _siteUrl;

	/// <summary>
	/// Controls the <c>WP_HOME</c> configuration constant.
	/// Represents the address you want people to type in their browser to reach the WordPress blog.
	/// It should include the http:// part and should not have a slash “/” at the end.
	/// Adding this in can reduce the number of database calls when loading the site.
	/// </summary>
	public string HomeUrl
	{
		get => _homeUrl;
		set
		{
			if (!string.IsNullOrEmpty(value))
			{
				if (!value.StartsWith("http"))
					throw new ArgumentException("HomeUrl must start with http:// or https://.");
				if (value.EndsWith('/'))
					throw new ArgumentException("HomeUrl must not have trailing slash.");
			}

			_homeUrl = value;
		}
	}

	private string _homeUrl;

	// SALT:

	/// <summary>
	/// Authentication Unique Keys and Salts.
	/// </summary>
	/// <remarks>
	/// Unset values are managed by WordPress as per-site options.
	/// Changing configured values invalidates existing authentication cookies.
	/// </remarks>
	public class SaltData
	{
		/// <summary></summary>
		public string AuthKey { get; set; }
		/// <summary></summary>
		public string SecureAuthKey { get; set; }
		/// <summary></summary>
		public string LoggedInKey { get; set; }
		/// <summary></summary>
		public string NonceKey { get; set; }
		/// <summary></summary>
		public string AuthSalt { get; set; }
		/// <summary></summary>
		public string SecureAuthSalt { get; set; }
		/// <summary></summary>
		public string LoggedInSalt { get; set; }
		/// <summary></summary>
		public string NonceSalt { get; set; }
	}

	/// <summary>
	/// Authentication Unique Keys and Salts.
	/// </summary>
	public SaltData Salt { get; private set; } = new();

	/// <summary>
	/// Additional PHP constants to be set before each request starts.
	/// </summary>
	public Dictionary<string, string> Constants { get; set; }

	//

	/// <summary>Lifetime for raw, published singular queries by post type. Unlisted types bypass the shared cache.</summary>
	public Dictionary<string, TimeSpan> PostCacheDurations { get; set; } = new(StringComparer.Ordinal);

	/// <summary>Opt in to batching recurring option reads on single-site front-end GET requests.</summary>
	public bool? EnableOptionPriming { get; set; }

	/// <summary>Share built-in WordPress object-cache reads with the scoped C# bridge.</summary>
	public bool EnableSharedObjectCache { get; set; } = true;

	/// <summary>Batch recurring anonymous post, post metadata and term reads within each request.</summary>
	public bool EnablePostPriming { get; set; } = true;

	/// <summary>
	/// Overrides <c>WP_DEBUG</c> constant.
	/// </summary>
	public bool Debug { get; set; } = false;

	/// <summary>
	/// Enumeration of assembly names with compiled PHP plugins, themes or other additions.
	/// These assemblies will be loaded, treated as PHP assemblies containing script files and will be loaded into the entire application context.
	/// </summary>
	public List<string> LegacyPluginAssemblies { get; set; }

	/// <summary>
	/// Collection of .NET plugins implemented as <see cref="IWpPlugin"/>.
	/// </summary>
	public WpPluginContainer PluginContainer { get; } = new();

	/// <summary>
	/// MEF composition container.
	/// Will be used to import <see cref="IWpPluginProvider"/> parts.
	/// </summary>
	public ContainerConfiguration CompositionContainers { get; } = new();

	// MULTISITE:

	/// <summary>
	/// Multisite config.
	/// </summary>
	public class MultisiteData
	{
		/// <summary>
		/// Controls the <c>WP_ALLOW_MULTISITE</c> configuration constant.
		/// </summary>
		public bool   Allow             { get; set; } = false;
		/// <summary>
		/// Controls the <c>MULTISITE</c> configuration constant.
		/// </summary>
		public bool   Enable            { get; set; } = false;
		/// <summary>
		/// Controls the <c>SUBDOMAIN_INSTALL</c> configuration constant.
		/// </summary>
		public bool   SubdomainInstall  { get; set; } = false;
		/// <summary>
		/// Controls the <c>DOMAIN_CURRENT_SITE</c> configuration constant.
		/// </summary>
		public string DomainCurrentSite { get; set; } = "localhost";
		/// <summary>
		/// Controls the <c>PATH_CURRENT_SITE</c> configuration constant.
		/// </summary>
		public string PathCurrentSite   { get; set; } = "/";
		/// <summary>
		/// Controls the <c>SITE_ID_CURRENT_SITE</c> configuration constant.
		/// </summary>
		public int    SiteIdCurrentSite { get; set; } = 1;
		/// <summary>
		/// Controls the <c>BLOG_ID_CURRENT_SITE</c> configuration constant.
		/// </summary>
		public int    BlogIdCurrentSite { get; set; } = 1;
	}

	/// <summary>
	/// Multisite config.
	/// </summary>
	public MultisiteData Multisite { get; private set; } = new();
}
