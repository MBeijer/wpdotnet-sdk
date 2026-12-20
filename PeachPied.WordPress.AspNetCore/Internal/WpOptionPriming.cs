using System;
using System.Collections.Generic;
using System.Linq;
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
	private readonly record struct OptionHint(string Name, bool Autoloaded);
	private readonly WpLookupHistory<OptionHint> _routes = new(sampleInterval: TimeSpan.FromSeconds(30));
	private readonly WpLookupHistory<string> _site = new(siteWide: true);

	public void BeforeRequest(Context context)
	{
		if (context.IsWebApplication && _routes.Peek(context.GetHttpContext()) is { Length: > 1 } route)
			WpOptionBatch.Register(context, Pending(route));
	}

	// A previously autoloaded name is only a hint to omit it from the second
	// lookup. If it moved, get_option will read it normally on demand.
	private static string[] Pending(OptionHint[] route) =>
		route.Where(hint => !hint.Autoloaded).Select(hint => hint.Name).ToArray();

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
		var routeNames = new HashSet<OptionHint>();
		var route = _routes.Observe(context, http, routeNames, out var learning);
		// Once the path has a stable batch, keep reading fresh values but skip
		// the PHP callback on every get_option until the next sample.
		if (!learning && route is { Length: > 1 })
		{
			if (Pending(route) is { Length: > 0 } pending)
				prime.Invoke(context, null, new PhpArray(pending));
			return ValueTask.CompletedTask;
		}

		var names = new HashSet<string>(StringComparer.Ordinal);
		var common = _site.Observe(context, http, names);
		var keys = route is { Length: > 1 } ? Pending(route) : common;
		if (keys is { Length: > 1 })
			prime.Invoke(context, null, new PhpArray(keys));
		if (route == null) return ValueTask.CompletedTask;

		// Only learn from demand after our own prime. Keep bulk hints out of the
		// site-wide fallback, since they can include route-specific option names.
		var all = context.Call("wp_cache_get", "alloptions", "options").AsArray();
		if (context.Globals["wp_object_cache"].AsObject() is WpObjectCache cache)
			cache.ObserveBulkOption = Record;

		app.AddFilter("pre_option", new Func<PhpValue, string, PhpValue>((value, name) =>
		{
			if (value.IsFalse)
			{
				if (names.Count < MaxNames && name is { Length: > 0 and <= 191 })
					names.Add(name);
				Record(name);
			}

			return value;
		}), int.MaxValue, 2);

		return ValueTask.CompletedTask;

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();

		void Record(string name)
		{
			if (routeNames.Count < MaxNames && name is { Length: > 0 and <= 191 })
				routeNames.Add(new OptionHint(name, all?.ContainsKey(((PhpValue)name).ToIntStringKey()) == true));
		}
	}
}
