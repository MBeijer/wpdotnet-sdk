using System;
using System.Diagnostics;
using System.Linq;
using NuGet.Protocol.Core.Types;
using Pchp.Core;
using Peachpied.WordPress.NuGetPlugins.Protocol;

namespace Peachpied.WordPress.NuGetPlugins;

[DebuggerDisplay("Theme: {slug,nq} {version,nq}")]
sealed class ThemeResult
{
	public ThemeResult(RawPackageSearchMetadata p)
	{
		name           = p.Title;
		slug           = p.Identity.Id; //$"{p.Identity.Id},{p.Identity.}";
		downloaded     = p.DownloadCount ?? 0;
		version        = p.Identity.Version.ToNormalizedString();
		author         = p.Authors;
		homepage       = p.ProjectUrl?.AbsoluteUri;
		description    = p.Description;
		screenshot_url = p.IconUrl?.AbsoluteUri;

		if (p.RawVersions != null && p.RawVersions.Length != 0)
		{
			var lastupdate = p.RawVersions
			                  .Select(x => x.Published.HasValue ? x.Published.Value : DateTime.MinValue)
			                  .Max();
			last_updated = lastupdate.ToString("R");
		}

		if (p.Identity is SourcePackageDependencyInfo srcpkg)
		{
			download_link = srcpkg.DownloadUri.AbsoluteUri;
		}

		// ...
	}

	public string name;
	public string slug;
	public string version;
	public string preview_url;
	public string author;
	public string requires; // empty or wp version
	public bool   compatible_wp; // set by wp
	public string requires_php; // empty
	public bool   compatible_php; // set by wp
	public string screenshot_url;
	public double rating      = 100;
	public long   num_ratings = 0;
	public long   downloaded;
	public string last_updated = DateTime.UtcNow.ToString("R");
	public string homepage;
	public string description;
	public string download_link;

	public string   install_url; // set by wp
	public string   activate_url; // set by wp
	public string   customize_url; // set by wp
	public PhpValue stars = PhpValue.Null; // set by wp
}