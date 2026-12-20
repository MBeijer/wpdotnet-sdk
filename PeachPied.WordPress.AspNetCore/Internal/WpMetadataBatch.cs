using System;
using System.Globalization;
using System.Text;
using Pchp.Core;
using Pchp.Core.Reflection;
using Pchp.Core.Utilities;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Fetch recurring post and term metadata together for this request only.</summary>
internal static class WpMetadataBatch
{
	internal static bool TryPrime(Context context, long[] postIds, long[] termIds)
	{
		if (termIds is not { Length: > 0 } ||
		    context.Globals["wp_object_cache"].AsObject() is not WpObjectCache cache ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !AllowsRead(context, db))
			return false;

		// WordPress itself filters term cache updates on installations without
		// term metadata support. Both true and false short-circuit core's read.
		// A callback can change the active cache, user or registered filters.
		if (!context.Call("apply_filters", "update_term_metadata_cache", PhpValue.Null, WpPostPriming.Ids(termIds)).IsNull ||
		    !ReferenceEquals(db, context.Globals["wpdb"].AsObject()) ||
		    !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()) ||
		    !AllowsRead(context, db) || !WpPostPriming.CanPrime(context) ||
		    !db.postmeta.IsString(out var posts) || string.IsNullOrEmpty(posts) ||
		    !db.termmeta.IsString(out var terms) || string.IsNullOrEmpty(terms))
			return false;

		var postData = Missing(context, postIds, "post_meta");
		if (postData is not { Count: > 0 }) return false;
		var termData = Missing(context, termIds, "term_meta");
		if (termData is not { Count: > 0 }) return false;

		// Keep text from different tables in separate columns, so UNION cannot
		// coerce either table's charset or collation to the other.
		var sql = new StringBuilder("SELECT meta_id, post_id, meta_key, meta_value, NULL AS term_id, " +
			"NULL AS term_key, NULL AS term_value FROM %i WHERE post_id IN (");
		var args = new PhpArray { db.postmeta };
		AppendIds(sql, args, postData);
		sql.Append(") UNION ALL SELECT meta_id, NULL, NULL, NULL, term_id, meta_key, meta_value FROM %i WHERE term_id IN (");
		args.Add(db.termmeta);
		AppendIds(sql, args, termData);
		var prepared = db.prepare(sql.Append(')').ToString(), args);
		if (prepared.IsFalse) return false;

		var rows = db.get_results(prepared, "OBJECT").AsArray();
		if (db.last_error.ToBoolean() || !Collect(rows, postData, termData)) return false;

		// Publish only complete groups through core, including arrays for empty IDs.
		context.Call("wp_cache_add_multiple", postData, "post_meta");
		context.Call("wp_cache_add_multiple", termData, "term_meta");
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

	internal static bool Collect(PhpArray rows, PhpArray posts, PhpArray terms)
	{
		if (rows == null) return false;
		// Core orders metadata by meta_id. Sort row references locally so MySQL
		// can stream UNION ALL without materializing and sorting longtext values.
		var ordered = new (ulong Id, PhpArray Fields)[rows.Count];
		var index = 0;
		foreach (var row in rows)
		{
			if (row.Value.AsObject() is not stdClass record || record.GetRuntimeFields() is not { Count: 7 } fields)
				return false;
			if (!ulong.TryParse(fields["meta_id"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var metaId))
				return false;
			ordered[index++] = (metaId, fields);
		}
		Array.Sort(ordered, static (a, b) => a.Id.CompareTo(b.Id));
		foreach (var (_, fields) in ordered)
		{
			var term = fields["post_id"].IsNull;
			if (term == fields["term_id"].IsNull) return false;
			var id = fields[term ? "term_id" : "post_id"].ToLong();
			var data = (term ? terms : posts)[id].AsArray();
			if (data == null) return false;
			var key = fields[term ? "term_key" : "meta_key"].ToIntStringKey();
			var values = data[key].AsArray();
			if (values == null) data[key] = values = new PhpArray();
			values.Add(fields[term ? "term_value" : "meta_value"]);
		}
		return true;
	}
}
