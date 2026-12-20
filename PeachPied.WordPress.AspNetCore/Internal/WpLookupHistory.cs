using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;
using Pchp.Core;

namespace PeachPied.WordPress.AspNetCore.Internal;

// Compute once for the option, post and taxonomy batches. No cookie contents
// leave the request, and the identifier is not stable across processes.
internal static class WpLookupScope
{
	private static readonly byte[] Secret = RandomNumberGenerator.GetBytes(32);
	private static readonly object ItemKey = new();

	public static string ForCookies(HttpContext http)
	{
		if (http.Items.TryGetValue(ItemKey, out var value)) return (string)value;
		var cookies = http.Request.Headers.Cookie;
		if (cookies.Count != 1 || cookies[0] is not { Length: > 0 and <= 8192 } header)
			return null;

		var id = System.Convert.ToHexString(HMACSHA256.HashData(Secret, MemoryMarshal.AsBytes(header.AsSpan())));
		http.Items[ItemKey] = id;
		return id;
	}
}

/// <summary>Remember lookup keys, never the values returned by WordPress.</summary>
internal sealed class WpLookupHistory<T>(bool siteWide = false, TimeSpan sampleInterval = default, TimeProvider clock = null)
{
	// Keep churn from visitors with changing cookies out of the public cache.
	private readonly MemoryCache _public = new(new MemoryCacheOptions { SizeLimit = 16384 });
	private readonly MemoryCache _visitors = new(new MemoryCacheOptions { SizeLimit = 8192 });
	private readonly TimeProvider _clock = clock ?? TimeProvider.System;
	private sealed record Observations(T[] Last, T[] Common, long? StableSince);

	/// <summary>Return null for ineligible requests. Learn from completed reads even on cache hits.</summary>
	public T[] Observe(Context context, HttpContext http, HashSet<T> requested)
		=> Observe(context, http, requested, out _);

	public T[] Observe(Context context, HttpContext http, HashSet<T> requested, out bool learning)
		=> Lookup(context, http, requested, out learning);

	// Bootstrap can consult the same hints before the regular observers run.
	// It must never register another shutdown callback or refresh the sample.
	public T[] Peek(HttpContext http) => Lookup(null, http, null, out _);

	private T[] Lookup(Context context, HttpContext http, HashSet<T> requested, out bool learning)
	{
		learning = false;
		var request = http.Request;
		// The rewriter has already replaced Request.Path with the front controller.
		var path = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
		if (!HttpMethods.IsGet(request.Method)) return null;
		var eligible = !request.QueryString.HasValue && path is { Length: > 0 and <= 256 } &&
		               path[0] == '/' && !path.Contains('?') && !request.Headers.ContainsKey("Authorization") &&
		               !http.User.Identities.Any(identity => identity.IsAuthenticated);
		if (!eligible && !siteWide) return null;

		// Even a forced reload can batch fresh database reads. No values are reused.
		var routes = _public;
		var key = (request.Host, Path: siteWide ? "" : path, Visitor: (string)null);
		routes.TryGetValue(key, out Observations history);
		// Ineligible GETs may consume the public option fallback but never update it.
		if (!eligible) return history?.Common;
		if (request.Headers.ContainsKey("Cookie"))
		{
			// Prefer public observations, but a page may only ever be visited
			// with cookies. Keep those observations separate even on the first hit.
			if (history != null && (!siteWide || history.Common.Length > 1)) return history.Common;
			var visitor = WpLookupScope.ForCookies(http);
			if (visitor == null) return null;
			routes = _visitors;
			key.Visitor = visitor;
			routes.TryGetValue(key, out history);
		}

		// A read-only visit must not extend the sampling window or the cache lifetime.
		if (requested == null || history?.StableSince is long since && _clock.GetElapsedTime(since) < sampleInterval)
			return history?.Common;

		learning = true;
		context.RegisterShutdownCallback(_ =>
		{
			if (http.Response.StatusCode != StatusCodes.Status200OK || http.RequestAborted.IsCancellationRequested ||
			    http.User.Identities.Any(identity => identity.IsAuthenticated))
				return;

			// Authentication happens after early option reads. Do not initialize
			// a user during shutdown just to decide whether to retain hints.
			var user = context.Globals["current_user"].AsObject() as WP_User;
			if (user == null ? routes == _visitors : user.ID.ToLong() != 0)
				return;

			if (requested.Count == 0)
			{
				routes.Remove(key);
				return;
			}

			// Prime the first reload too. Once there are two observations, drop
			// one-off reads and keep only keys used by both requests.
			var last = requested.ToArray();
			var common = history?.Last.Where(requested.Contains).ToArray() ?? (siteWide ? [] : last);
			long? stableSince = sampleInterval > TimeSpan.Zero && history != null && common.Length > 1 &&
			                    history.Last.Length == common.Length && last.Length == common.Length
				? _clock.GetTimestamp() : null;
			routes.Set(key, new Observations(last, common, stableSince), new MemoryCacheEntryOptions()
				.SetSize(Math.Max(128, requested.Count + common.Length))
				.SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
		});
		return history?.Common ?? [];
	}
}
