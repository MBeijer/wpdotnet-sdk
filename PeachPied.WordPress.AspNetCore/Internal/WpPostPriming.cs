using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pchp.Core;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Batch recurring public post, metadata and term reads into WordPress's request-local object cache.</summary>
internal sealed class WpPostPriming : IWpPlugin
{
	private const int MaxIds = 64;
	private readonly WpLookupHistory<long> _posts = new();
	private readonly WpLookupHistory<long> _metadata = new();
	private readonly WpLookupHistory<long> _terms = new();

	public ValueTask ConfigureAsync(WpApp app, CancellationToken token)
	{
		var context = app.Context;
		if (!context.IsWebApplication || Enabled("WP_ADMIN") || Enabled("MULTISITE") ||
		    Enabled("WP_INSTALLING") || Enabled("WP_SETUP_CONFIG"))
			return ValueTask.CompletedTask;

		var http = context.GetHttpContext();
		var metadata = new HashSet<long>();
		var commonMetadata = _metadata.Observe(context, http, metadata);
		if (context.Globals["wp_object_cache"].AsObject() is WpObjectCache cache)
		{
			var posts = new HashSet<long>();
			var terms = new HashSet<long>();
			var commonPosts = _posts.Observe(context, http, posts);
			var commonTerms = _terms.Observe(context, http, terms);
			if (commonMetadata == null && commonPosts == null && commonTerms == null)
				return ValueTask.CompletedTask;

			// Run after routing and authentication, before the main query, thumbnails
			// and template each prime their own overlapping sets of objects.
			app.AddFilter("parse_request", new Action(() =>
			{
				if (cache.ObserveObjectRead != null || !CanPrime() ||
				    !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject())) return;

				// Keep the groups independent. Reading a post need not fetch its metadata
				// or relationships, and reading a term need not queue its metadata.
				if (commonPosts is { Length: > 1 })
					context.GetDeclaredFunction("_prime_post_caches")?.Invoke(context, null, Ids(commonPosts), false, false);
				if (commonMetadata is { Length: > 1 })
					context.GetDeclaredFunction("update_postmeta_cache")?.Invoke(context, null, Ids(commonMetadata));
				if (commonTerms is { Length: > 1 })
					context.GetDeclaredFunction("_prime_term_caches")?.Invoke(context, null, Ids(commonTerms), false);

				cache.ObserveObjectRead = (group, id) =>
				{
					var requested = group switch
					{
						"posts" => posts,
						"post_meta" => metadata,
						"terms" => terms,
						_ => null
					};
					if (requested is { Count: < MaxIds }) requested.Add(id);
				};
			}), int.MaxValue, 0);
		}
		else if (commonMetadata != null)
		{
			// Without the object-cache decorator only metadata reads are observable.
			app.AddFilter("template_redirect", new Action(() =>
			{
				if (!CanPrime() || context.GetDeclaredFunction("_prime_post_caches") is not { } prime) return;
				if (commonMetadata.Length > 1)
					prime.Invoke(context, null, Ids(commonMetadata), false, true);

				app.AddFilter("get_post_metadata", new Func<PhpValue, long, PhpValue>((value, id) =>
				{
					if (value.IsNull && id > 0 && metadata.Count < MaxIds)
						metadata.Add(id);
					return value;
				}), int.MaxValue, 2);
			}), 0, 0);
		}
		return ValueTask.CompletedTask;

		bool CanPrime() =>
			context.GetDeclaredFunction("is_user_logged_in") is { } loggedIn && !loggedIn.Invoke(context, null).ToBoolean() &&
			context.GetDeclaredFunction("wp_using_ext_object_cache") is { } external && !external.Invoke(context, null).ToBoolean();

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();
	}

	private static PhpArray Ids(long[] values)
	{
		var ids = new PhpArray(values.Length);
		foreach (var value in values) ids.Add((PhpValue)value);
		return ids;
	}
}
