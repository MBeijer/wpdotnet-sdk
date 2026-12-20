using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Pchp.Core;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Batch recurring option reads through WordPress's request-local cache.</summary>
internal sealed class WpOptionPriming : IWpPlugin
{
	// The site-wide fallback requires consecutive reads. A route can prime its first reload.
	// Never retain values, request contexts or an unbounded list of dynamic keys.
	private const int MaxNames = 512;
	private readonly WpLookupHistory<string> _routes = new(sampleInterval: TimeSpan.FromSeconds(30));
	private readonly WpLookupHistory<string> _site = new(siteWide: true);

	public ValueTask ConfigureAsync(WpApp app, CancellationToken token)
	{
		var context = app.Context;
		if (!context.IsWebApplication || Enabled("WP_INSTALLING") || Enabled("WP_SETUP_CONFIG") ||
		    Enabled("WP_ADMIN") || Enabled("MULTISITE"))
			return ValueTask.CompletedTask;

		var http = context.GetHttpContext();
		if (!HttpMethods.IsGet(http.Request.Method) ||
		    context.GetDeclaredFunction("wp_prime_option_caches") is not { } prime)
			return ValueTask.CompletedTask;

		// WordPress skips options already autoloaded and handles both hits and
		// misses. Its ordinary option filters and write invalidation still apply.
		var routeNames = new HashSet<string>(StringComparer.Ordinal);
		var route = _routes.Observe(context, http, routeNames, out var learning);
		// Once the path has a stable batch, keep reading fresh values but skip
		// the PHP callback on every get_option until the next sample.
		if (!learning && route is { Length: > 1 })
		{
			prime.Invoke(context, null, new PhpArray(route));
			return ValueTask.CompletedTask;
		}

		var names = new HashSet<string>(StringComparer.Ordinal);
		var common = _site.Observe(context, http, names);
		var keys = route is { Length: > 1 } ? route : common;
		if (keys is { Length: > 1 })
			prime.Invoke(context, null, new PhpArray(keys));
		if (route == null) return ValueTask.CompletedTask;

		// Only learn from demand after our own prime. Keep bulk hints out of the
		// site-wide fallback, since they can include route-specific option names.
		if (context.Globals["wp_object_cache"].AsObject() is WpObjectCache cache)
			cache.ObserveBulkOption = name => Record(routeNames, name);

		app.AddFilter("pre_option", new Func<PhpValue, string, PhpValue>((value, name) =>
		{
			if (value.IsFalse)
			{
				Record(names, name);
				Record(routeNames, name);
			}

			return value;
		}), int.MaxValue, 2);

		return ValueTask.CompletedTask;

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();

		static void Record(HashSet<string> target, string name)
		{
			if (target.Count < MaxNames && name is { Length: > 0 and <= 191 })
				target.Add(name);
		}
	}
}
