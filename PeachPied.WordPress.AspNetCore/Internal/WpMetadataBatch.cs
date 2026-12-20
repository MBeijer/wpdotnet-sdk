using System;
using System.Globalization;
using System.Text;
using Pchp.Core;
using Pchp.Core.Reflection;
using Pchp.Core.Utilities;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Fetch recurring post, term and user metadata together for this request only.</summary>
internal static class WpMetadataBatch
{
	internal static bool TryPrime(Context context, long[] postIds, long[] termIds, long[] userIds = null)
	{
		if ((termIds is not { Length: > 0 } && userIds is not { Length: > 0 }) ||
		    context.Globals["wp_object_cache"].AsObject() is not WpObjectCache cache ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !AllowsRead(context, db))
			return false;

		// WordPress itself filters term cache updates on installations without
		// term metadata support. Both true and false short-circuit core's read.
		// A callback can change the active cache, user or registered filters.
		var includeTerms = termIds is { Length: > 0 } &&
			context.Call("apply_filters", "update_term_metadata_cache", PhpValue.Null, WpPostPriming.Ids(termIds)).IsNull;
		if (!ReferenceEquals(db, context.Globals["wpdb"].AsObject()) ||
		    !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()) ||
		    !AllowsRead(context, db) || !WpPostPriming.CanPrime(context) ||
		    !db.postmeta.IsString(out var posts) || string.IsNullOrEmpty(posts))
			return false;

		// Leave filtered user cache updates to WordPress at the actual point of use.
		var includeUsers = userIds is { Length: > 0 } && db.usermeta.IsString(out var users) &&
			!string.IsNullOrEmpty(users) && !context.Globals["wp_filter"].AsArray().ContainsKey("update_user_metadata_cache");
		var termData = includeTerms && db.termmeta.IsString(out var terms) && !string.IsNullOrEmpty(terms)
			? Pending(context, termIds, "term_meta") : null;
		var userData = includeUsers ? Pending(context, userIds, "user_meta") : null;
		if (termData == null && userData == null) return false;
		var postData = Pending(context, postIds, "post_meta");
		if (postData == null) return false;

		// Keep text from different tables in separate columns, so UNION cannot
		// coerce either table's charset or collation to the other.
		var sql = new StringBuilder("SELECT meta_id, post_id, meta_key, meta_value");
		if (termData != null) sql.Append(", NULL AS term_id, NULL AS term_key, NULL AS term_value");
		if (userData != null) sql.Append(", NULL AS user_id, NULL AS user_key, NULL AS user_value");
		sql.Append(" FROM %i WHERE post_id IN (");
		var args = new PhpArray { db.postmeta };
		AppendIds(sql, args, postData);
		if (termData != null)
		{
			sql.Append(") UNION ALL SELECT meta_id, NULL, NULL, NULL, term_id, meta_key, meta_value");
			if (userData != null) sql.Append(", NULL, NULL, NULL");
			sql.Append(" FROM %i WHERE term_id IN (");
			args.Add(db.termmeta);
			AppendIds(sql, args, termData);
		}
		if (userData != null)
		{
			sql.Append(") UNION ALL SELECT umeta_id, NULL, NULL, NULL");
			if (termData != null) sql.Append(", NULL, NULL, NULL");
			sql.Append(", user_id, meta_key, meta_value FROM %i WHERE user_id IN (");
			args.Add(db.usermeta);
			AppendIds(sql, args, userData);
		}
		var prepared = db.prepare(sql.Append(')').ToString(), args);
		if (prepared.IsFalse) return false;

		var rows = db.get_results(prepared, "OBJECT").AsArray();
		if (db.last_error.ToBoolean() || !Collect(rows, postData, termData, userData)) return false;

		// Publish only complete groups through core, including arrays for empty IDs.
		context.Call("wp_cache_add_multiple", postData, "post_meta");
		if (termData != null) context.Call("wp_cache_add_multiple", termData, "term_meta");
		if (userData != null) context.Call("wp_cache_add_multiple", userData, "user_meta");
		return true;
	}

	private static bool AllowsRead(Context context, wpdb db) =>
		WpPostPriming.AllowsBatch(context, db) && context.Globals["wp_filter"].AsArray() is { } hooks &&
		!hooks.ContainsKey("update_post_metadata_cache") && !hooks.ContainsKey("sanitize_key") &&
		!context.Call("wp_suspend_cache_addition").ToBoolean();

	private static void AppendIds(StringBuilder sql, PhpArray args, PhpArray data)
	{
		var first = true;
		foreach (var pair in data)
		{
			if (!first) sql.Append(',');
			sql.Append("%d");
			args.Add(pair.Key.Integer);
			first = false;
		}
	}

	private static PhpArray Pending(Context context, long[] ids, string group) =>
		Missing(context, ids, group) is { Count: > 0 } missing ? missing : null;

	internal static PhpArray Missing(Context context, long[] ids, string group)
	{
		var cached = context.Call("wp_cache_get_multiple", WpPostPriming.Ids(ids), group).AsArray();
		if (cached == null) return null;
		var data = new PhpArray(ids.Length);
		foreach (var id in ids)
		{
			var value = cached[id];
			if (value.IsFalse) data[id] = new PhpArray();
			else if (!value.IsArray) return null; // Core repairs unusable cache entries.
		}
		return data;
	}

	internal static bool Collect(PhpArray rows, PhpArray posts, PhpArray terms, PhpArray users = null)
	{
		if (rows == null) return false;
		// Core orders by meta_id (umeta_id for users). Sort row references locally so MySQL
		// can stream UNION ALL without materializing and sorting longtext values.
		var ordered = new (ulong Id, PhpArray Fields)[rows.Count];
		var columns = 4 + (terms == null ? 0 : 3) + (users == null ? 0 : 3);
		var index = 0;
		foreach (var row in rows)
		{
			if (row.Value.AsObject() is not stdClass record || record.GetRuntimeFields() is not { } fields || fields.Count != columns)
				return false;
			if (!ulong.TryParse(fields["meta_id"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var metaId))
				return false;
			ordered[index++] = (metaId, fields);
		}
		Array.Sort(ordered, static (a, b) => a.Id.CompareTo(b.Id));
		foreach (var (_, fields) in ordered)
		{
			var post = !fields["post_id"].IsNull;
			var term = terms != null && !fields["term_id"].IsNull;
			var user = users != null && !fields["user_id"].IsNull;
			var (group, idColumn, keyColumn, valueColumn) = (post, term, user) switch
			{
				(true, false, false) => (posts, "post_id", "meta_key", "meta_value"),
				(false, true, false) => (terms, "term_id", "term_key", "term_value"),
				(false, false, true) => (users, "user_id", "user_key", "user_value"),
				_ => default
			};
			if (group == null || group[fields[idColumn].ToLong()].AsArray() is not { } data ||
			    !fields.TryGetValue(keyColumn, out var rawKey) || !fields.TryGetValue(valueColumn, out var value)) return false;
			var key = rawKey.ToIntStringKey();
			var values = data[key].AsArray();
			if (values == null) data[key] = values = new PhpArray();
			values.Add(value);
		}
		return true;
	}
}
