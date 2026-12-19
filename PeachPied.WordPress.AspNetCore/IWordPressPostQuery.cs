using System;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore;

/// <summary>A request-scoped interceptor for WordPress post queries.</summary>
public interface IWordPressPostQuery
{
	/// <summary>
	/// Return posts immediately, or null to let WordPress run the query. A decorator can
	/// observe the raw results of a native query via <paramref name="onLoaded"/>.
	/// </summary>
	PhpValue Execute(WpApp app, WP_Query query, Action<PhpArray> onLoaded = null);
}
