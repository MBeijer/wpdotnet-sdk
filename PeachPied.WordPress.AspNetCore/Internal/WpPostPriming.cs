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
	private readonly WpLookupHistory<string> _emptyTypes = new();
	private readonly WpLookupHistory<WpPostSlugBatch.Lookup> _slugs = new();
	private readonly WpLookupHistory<long> _posts = new();
	private readonly WpLookupHistory<long> _metadata = new();
	private readonly WpLookupHistory<long> _terms = new();
	private readonly WpLookupHistory<WpTermLookupBatch.Lookup> _termLookups = new();
	private readonly WpLookupHistory<long> _termMeta = new();
	private readonly WpLookupHistory<long> _commentMeta = new();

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

			var slugs = new HashSet<WpPostSlugBatch.Lookup>();
			var commonSlugs = _slugs.Observe(context, http, slugs);
			var slugBatch = commonSlugs == null ? null : new WpPostSlugBatch(context, slugs, commonSlugs);
			var termLookups = new HashSet<WpTermLookupBatch.Lookup>();
			var commonLookups = _termLookups.Observe(context, http, termLookups);
			var termBatch = commonLookups == null ? null : new WpTermLookupBatch(context, termLookups, commonLookups);
			var emptyTypes = new HashSet<string>(StringComparer.Ordinal);
			if (_emptyTypes.Observe(context, http, emptyTypes) is { } hints)
				new WpEmptyPostTypes(context, emptyTypes, hints, slugBatch, termBatch).Register(app);

			var termMeta = new MetadataBatches();
			var commentMeta = new MetadataBatches();
			var commonTermMeta = _termMeta.Observe(context, http, termMeta.LaterIds);
			var commonCommentMeta = _commentMeta.Observe(context, http, commentMeta.LaterIds);

			// A plugin can read a post during init, before the main request is parsed.
			// Move the existing post batch forward only on demand for a known ID.
			Action<string, long> earlyRead = null;
			if (commonPosts is { Length: > 1 })
			{
				earlyRead = (group, id) =>
				{
					if (group != "posts" || Array.IndexOf(commonPosts, id) < 0) return;

					// The prime itself checks the object cache. Detach first so these
					// checks cannot recurse or teach the next request their own hints.
					cache.ObserveObjectRead = null;
					earlyRead = null;
					if (context.Globals["current_user"].AsObject() is WP_User user && user.ID.ToLong() == 0 &&
					    context.Globals["wpdb"].AsObject() is wpdb db && db.GetType() == typeof(wpdb) &&
					    AllowsBatch(context, db) && CanPrime() && ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()))
						PrimePosts();
				};
				app.AddFilter("init", new Action(() => cache.ObserveObjectRead ??= earlyRead), int.MinValue, 0);
			}

			void PrimePosts()
			{
				if (commonPosts is not { Length: > 1 }) return;
				context.GetDeclaredFunction("_prime_post_caches")?.Invoke(context, null, Ids(commonPosts), false, false);
				commonPosts = null;
			}

			// Keep routing as the fallback and leave metadata and terms independent.
			app.AddFilter("parse_request", new Action(() =>
			{
				if (earlyRead != null && ReferenceEquals(cache.ObserveObjectRead, earlyRead))
					cache.ObserveObjectRead = null;
				earlyRead = null;
				if (cache.ObserveObjectRead != null || !CanPrime() ||
				    !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject())) return;

				PrimePosts();
				if (commonMetadata is { Length: > 1 })
					context.GetDeclaredFunction("update_postmeta_cache")?.Invoke(context, null, Ids(commonMetadata));
				if (commonTerms is { Length: > 1 })
					context.GetDeclaredFunction("_prime_term_caches")?.Invoke(context, null, Ids(commonTerms), false);

				// WordPress queues its first batch itself. Give it the later IDs in
				// time for the first read, without forcing any metadata queries.
				if (commonTermMeta is { Length: > 0 })
					context.GetDeclaredFunction("wp_lazyload_term_meta")?.Invoke(context, null, Ids(commonTermMeta));
				if (commonCommentMeta is { Length: > 0 })
					context.GetDeclaredFunction("wp_lazyload_comment_meta")?.Invoke(context, null, Ids(commonCommentMeta));

				// Observe WordPress's own batches after ours, so a hint cannot renew itself.
				app.AddFilter("metadata_lazyloader_queued_objects", new Action<PhpArray, string>((ids, type) =>
				{
					if (type == "term") termMeta.Observe(ids);
					if (type == "comment") commentMeta.Observe(ids);
				}), int.MaxValue, 2);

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
				slugBatch?.Register(app);
				termBatch?.Register(app);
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

	internal static bool AllowsBatch(Context context, wpdb db)
	{
		if (context.Globals["wp_filter"].AsArray() is not { } hooks || hooks.ContainsKey("all") ||
		    hooks.ContainsKey("split_the_query") || hooks.ContainsKey("posts_request_ids")) return false;

		// wpdb installs its own placeholder cleanup. Any other SQL filter needs
		// to see each individual statement in its original form.
		if (!hooks.ContainsKey("query")) return true;
		if (hooks["query"].AsObject() is not WP_Hook hook || hook.callbacks.AsArray() is not { Count: 1 } groups ||
		    groups[0].AsArray() is not { Count: 1 } callbacks) return false;
		foreach (var pair in callbacks)
		{
			var callback = pair.Value.AsArray()?["function"].AsArray();
			return callback != null && ReferenceEquals(callback[0].AsObject(), db) &&
			       callback[1].ToString() == "remove_placeholder_escape";
		}
		return false;
	}

	private sealed class MetadataBatches
	{
		public HashSet<long> LaterIds { get; } = new();
		private bool _sawFirst;

		public void Observe(PhpArray ids)
		{
			if (ids is not { Count: > 0 }) return;
			if (!_sawFirst)
			{
				_sawFirst = true;
				return;
			}

			foreach (var pair in ids)
			{
				if (LaterIds.Count >= MaxIds) break;
				var id = pair.Value.ToLong();
				if (id > 0) LaterIds.Add(id);
			}
		}
	}

	private static PhpArray Ids(long[] values)
	{
		var ids = new PhpArray(values.Length);
		foreach (var value in values) ids.Add((PhpValue)value);
		return ids;
	}
}
