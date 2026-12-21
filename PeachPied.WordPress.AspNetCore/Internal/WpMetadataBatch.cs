using System;
using System.Globalization;
using System.Text;
using Pchp.Core;
using Pchp.Core.Reflection;
using Pchp.Core.Utilities;
using Peachpie.Library.MySql.MySqli;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Fetch recurring metadata and associated user records for this request only.</summary>
internal static class WpMetadataBatch
{
	internal static bool TryPrime(Context context, long[] postIds, long[] termIds, long[] userIds = null, long[] profileIds = null)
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

		// Only overlap observed numeric user reads with metadata already needed.
		var profiles = userData != null && profileIds is { Length: > 0 } &&
		               db.users.IsString(out var table) && !string.IsNullOrEmpty(table)
			? PendingProfiles(context, profileIds, userData) : null;

		// Keep text from different tables in separate columns, so UNION cannot
		// coerce either table's charset or collation to the other.
		var sql = new StringBuilder("SELECT m.meta_id, m.post_id, m.meta_key, m.meta_value");
		if (termData != null) sql.Append(", NULL AS term_id, NULL AS term_key, NULL AS term_value");
		if (userData != null) sql.Append(", NULL AS user_id, NULL AS user_key, NULL AS user_value");
		var args = new PhpArray();

		// Project NULL user columns on metadata branches without assuming a fixed
		// users schema or materializing metadata in a derived table.
		void AppendMetadata(PhpValue source, string owner, PhpArray data)
		{
			args.Add(source);
			if (profiles == null) sql.Append(" FROM %i AS m");
			else
			{
				sql.Append(", u.* FROM %i AS m LEFT JOIN %i AS u ON FALSE");
				args.Add(db.users);
			}
			sql.Append(" WHERE m.").Append(owner).Append(" IN (");
			AppendIds(sql, args, data);
		}

		AppendMetadata(db.postmeta, "post_id", postData);
		if (termData != null)
		{
			sql.Append(") UNION ALL SELECT m.meta_id, NULL, NULL, NULL, m.term_id, m.meta_key, m.meta_value");
			if (userData != null) sql.Append(", NULL, NULL, NULL");
			AppendMetadata(db.termmeta, "term_id", termData);
		}
		if (userData != null)
		{
			sql.Append(") UNION ALL SELECT m.umeta_id, NULL, NULL, NULL");
			if (termData != null) sql.Append(", NULL, NULL, NULL");
			sql.Append(", m.user_id, m.meta_key, m.meta_value");
			AppendMetadata(db.usermeta, "user_id", userData);
		}
		sql.Append(')');
		if (profiles != null)
		{
			// A single empty branch returns the requested users even if they have no metadata.
			sql.Append(" UNION ALL SELECT NULL, NULL, NULL, NULL, NULL, NULL, NULL");
			if (termData != null) sql.Append(", NULL, NULL, NULL");
			sql.Append(", u.* FROM (SELECT 1) AS seed LEFT JOIN %i AS u ON u.ID IN (");
			args.Add(db.users);
			AppendIds(sql, args, profiles);
			sql.Append(')');
		}
		var prepared = db.prepare(sql.ToString(), args);
		if (prepared.IsFalse) return false;

		try
		{
			var rows = db.get_results(prepared, "OBJECT").AsArray();
			if (db.last_error.ToBoolean()) return false;
			var columns = profiles != null && db.__get("result").AsObject() is mysqli_result result ? result.field_count : 0;
			if (!Collect(rows, postData, termData, userData, profiles, columns)) return false;
		}
		finally
		{
			// Never leave user records in the global metadata result.
			if (profiles != null) db.flush();
		}

		// Publish only complete groups through core, including arrays for empty IDs.
		context.Call("wp_cache_add_multiple", postData, "post_meta");
		if (termData != null) context.Call("wp_cache_add_multiple", termData, "term_meta");
		if (userData != null) context.Call("wp_cache_add_multiple", userData, "user_meta");
		if (profiles != null)
			foreach (var pair in profiles)
				if (!pair.Value.IsNull) context.Call("update_user_caches", pair.Value);
		return true;
	}

	internal static PhpArray PendingProfiles(Context context, long[] ids, PhpArray metadata)
	{
		var profiles = new PhpArray();
		foreach (var id in ids)
			if (metadata.ContainsKey(id) && context.Call("wp_cache_get", id, "users").IsFalse)
				profiles[id] = PhpValue.Null;
		return profiles.Count > 0 ? profiles : null;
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

	private static bool CollectProfile(PhpArray fields, int metadataColumns, PhpArray profiles, PhpValue id)
	{
		// Copy only u.* in database order, including custom columns. No metadata
		// fields may end up on a user object, even if a table has been extended.
		var profile = new PhpArray(fields.Count - metadataColumns);
		var offset = 0;
		foreach (var pair in fields)
		{
			if (offset++ >= metadataColumns) profile[pair.Key] = pair.Value;
			else if (!pair.Value.IsNull) return false;
		}
		if (id.IsNull) return true; // No matching users. Do not cache misses.
		if (!long.TryParse(id.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var key) ||
		    !profiles.TryGetValue(key, out var prior) || !prior.IsNull ||
		    !profile.ContainsKey("ID") || !profile.ContainsKey("user_login") ||
		    !profile.ContainsKey("user_nicename") || !profile.ContainsKey("user_email")) return false;
		profiles[key] = PhpValue.FromClass(profile.AsStdClass());
		return true;
	}

	internal static bool Collect(PhpArray rows, PhpArray posts, PhpArray terms, PhpArray users = null,
		PhpArray profiles = null, int fieldCount = 0)
	{
		if (rows == null) return false;
		// Core orders by meta_id (umeta_id for users). Sort row references locally so MySQL
		// can stream UNION ALL without materializing and sorting longtext values.
		var ordered = new (ulong Id, PhpArray Fields)[rows.Count];
		var columns = 4 + (terms == null ? 0 : 3) + (users == null ? 0 : 3);
		if (profiles == null) fieldCount = columns;
		else if (fieldCount <= columns) return false;
		var index = 0;
		var sawProfileBranch = false;
		foreach (var row in rows)
		{
			if (row.Value.AsObject() is not stdClass record || record.GetRuntimeFields() is not { } fields || fields.Count != fieldCount)
				return false;
			if (profiles != null)
			{
				if (!fields.TryGetValue("ID", out var id) || !fields.ContainsKey("meta_id")) return false;
				if (fields["meta_id"].IsNull)
				{
					sawProfileBranch = true;
					if (!CollectProfile(fields, columns, profiles, id)) return false;
					continue;
				}
				if (!id.IsNull) return false;
			}
			if (!ulong.TryParse(fields["meta_id"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var metaId))
				return false;
			ordered[index++] = (metaId, fields);
		}
		if (profiles != null && !sawProfileBranch) return false;
		var metadata = ordered.AsSpan(0, index);
		metadata.Sort(static (a, b) => a.Id.CompareTo(b.Id));
		foreach (var (_, fields) in metadata)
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
