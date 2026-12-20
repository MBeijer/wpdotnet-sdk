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
	private readonly WpLookupHistory<string> _routes = new();
	private sealed record Observations(string[] Last, string[] Common);
	private Observations _observations = new([], []);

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
		var route = _routes.Observe(context, http, routeNames);
		var keys = route is { Length: > 1 } ? route : Volatile.Read(ref _observations).Common;
		if (keys.Length > 1)
			prime.Invoke(context, null, new PhpArray(keys));

		// Only learn from demand after our own prime. Keep bulk hints out of the
		// site-wide fallback, since they can include route-specific option names.
		var names = routeNames;
		if (route != null && context.Globals["wp_object_cache"].AsObject() is WpObjectCache cache)
		{
			names = new HashSet<string>(StringComparer.Ordinal);
			cache.ObserveBulkOption = name => Record(routeNames, name);
		}

		app.AddFilter("pre_option", new Func<PhpValue, string, PhpValue>((value, name) =>
		{
			if (value.IsFalse)
			{
				Record(names, name);
				if (names != routeNames) Record(routeNames, name);
			}

			return value;
		}), int.MaxValue, 2);

		context.RegisterShutdownCallback(_ =>
		{
			if (http.Response.StatusCode != StatusCodes.Status200OK || http.RequestAborted.IsCancellationRequested)
				return;

			var last = Volatile.Read(ref _observations)?.Last;
			Volatile.Write(ref _observations, new Observations([.. names], [.. last.Where(names.Contains)]));
		});

		return ValueTask.CompletedTask;

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();

		static void Record(HashSet<string> target, string name)
		{
			if (target.Count < MaxNames && name is { Length: > 0 and <= 191 })
				target.Add(name);
		}
	}
}
