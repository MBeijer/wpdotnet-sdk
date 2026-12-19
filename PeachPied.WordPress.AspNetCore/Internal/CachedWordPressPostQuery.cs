using System;
using System.Collections.Generic;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Pchp.Core;
using Pchp.Library;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class CachedWordPressPostQuery(IWordPressPostQuery inner, ILogger<CachedWordPressPostQuery> logger) : IWordPressPostQuery
{
	public PhpValue Execute(WpApp app, WP_Query query, Action<PhpArray> onLoaded = null)
	{
		var context = app.Context;
		var cache = context.TryGetProperty<PostQueryCache>();
		if (cache == null || !query.is_singular().ToBoolean() || query.is_preview().ToBoolean() || query.is_feed().ToBoolean() ||
		    !query.get("cache_results").ToBoolean() || query.get("suppress_filters").ToBoolean() ||
		    query.get("fields").ToString() is not ("" or "all") || context.Globals["user_ID"].ToLong() != 0)
			return inner.Execute(app, query, onLoaded);

		var sql = query.request.ToString(context);
		if (string.IsNullOrEmpty(sql) || sql.Contains("RAND(", StringComparison.OrdinalIgnoreCase))
			return inner.Execute(app, query, onLoaded);

		var key = new PostQueryKey(cache.Generation, context.GetHttpContext().Request.Host.Value, sql);
		if (cache.Entries.TryGetValue(key, out PostQuerySnapshot hit) && key.Generation == cache.Generation)
		{
			// WP_Post retains a PHP context. Always create a fresh object for this request.
			var fields = new PhpArray(hit.Fields.Length);
			foreach (var pair in hit.Fields) fields[pair.Key] = pair.Value;
			var rows = new PhpArray { PhpValue.FromClass(new WP_Post(context, PhpValue.FromClass(fields.ToObject()))) };
			query.found_posts = hit.Found;
			query.max_num_pages = hit.Pages;
			logger.LogTrace("Reused public WordPress post data.");
			onLoaded?.Invoke(rows);
			return rows;
		}

		return inner.Execute(app, query, rows =>
		{
			if (cache.Generation == key.Generation && rows.Count == 1 && rows[0].AsObject() is WP_Post post &&
			    post.post_status.ToString() == "publish" && post.post_password.ToString() == "")
			{
				var lifetime = cache.Lifetime(post.post_type.ToString());
				if (lifetime > TimeSpan.Zero)
					Store(cache, key, query, post, lifetime);
			}
			onLoaded?.Invoke(rows);
		});
	}

	private static void Store(PostQueryCache cache, PostQueryKey key, WP_Query query, WP_Post post, TimeSpan lifetime)
	{
		var fields = Objects.get_object_vars(default, post);
		if (fields["filter"].ToString() != "raw") return;
		var values = new KeyValuePair<IntStringKey, PhpValue>[fields.Count];
		var size = 2L * key.Sql.Length + 128L * fields.Count;
		var index = 0;
		foreach (var pair in fields)
		{
			// Never retain a PHP alias, object, array, or mutable string across requests.
			var value = pair.Value.GetValue();
			if (value.TypeCode == PhpTypeCode.String)
				size += 2L * value.String.Length;
			else if (value.TypeCode is not (PhpTypeCode.Long or PhpTypeCode.Boolean or PhpTypeCode.Double or PhpTypeCode.Null))
				return;
			values[index++] = new(pair.Key, value);
		}

		var snapshot = new PostQuerySnapshot(values, query.found_posts.ToLong(), query.max_num_pages.ToLong());
		cache.Entries.Set(key, snapshot, new MemoryCacheEntryOptions().SetSize(size).SetAbsoluteExpiration(lifetime));
	}
}
