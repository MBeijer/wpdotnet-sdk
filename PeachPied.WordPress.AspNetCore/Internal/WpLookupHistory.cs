using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;
using Pchp.Core;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Remember recurring lookup keys per public route, never the values returned by WordPress.</summary>
internal sealed class WpLookupHistory<T>
{
	// Bound both the number of paths and the aggregate number of retained keys.
	private readonly MemoryCache _routes = new(new MemoryCacheOptions { SizeLimit = 16384 });

	/// <summary>Return null for ineligible requests. Learn from completed reads even on cache hits.</summary>
	public T[] Observe(Context context, HttpContext http, HashSet<T> requested)
	{
		var request = http.Request;
		// The rewriter has already replaced Request.Path with the front controller.
		var path = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
		if (!HttpMethods.IsGet(request.Method) || request.QueryString.HasValue ||
		    path is not { Length: > 0 and <= 256 } || path[0] != '/' || path.Contains('?') ||
		    request.Headers.ContainsKey("Cookie") || request.Headers.ContainsKey("Authorization") ||
		    request.Headers.ContainsKey("Cache-Control") || request.Headers.ContainsKey("Pragma") ||
		    http.User.Identities.Any(identity => identity.IsAuthenticated))
			return null;

		var key = (request.Host, path);
		_routes.TryGetValue(key, out (T[] Last, T[] Common) history);
		context.RegisterShutdownCallback(_ =>
		{
			if (http.Response.StatusCode != StatusCodes.Status200OK || http.RequestAborted.IsCancellationRequested)
				return;

			if (requested.Count == 0)
			{
				_routes.Remove(key);
				return;
			}

			T[] common = history.Last?.Where(requested.Contains).ToArray() ?? [];
			_routes.Set(key, (requested.ToArray(), common), new MemoryCacheEntryOptions()
				.SetSize(Math.Max(128, requested.Count + common.Length))
				.SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
		});
		return history.Common ?? [];
	}
}
