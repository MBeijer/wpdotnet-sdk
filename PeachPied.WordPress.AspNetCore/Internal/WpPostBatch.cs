using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using Pchp.Core.Reflection;
using Pchp.Core.Utilities;
using Peachpie.Library.MySql.MySqli;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Prime recurring post IDs once, using only fresh rows from the current request.</summary>
internal sealed partial class WpPostBatch(Context context, WpObjectCache cache, long[] ids)
{
	private bool _completed;
	private PhpArray _joined;
	private string _table;
	private string _lastChanged;

	public void Observe() => cache.ObserveObjectRead ??= OnRead;

	public void StopObserving()
	{
		if (cache.ObserveObjectRead == OnRead) cache.ObserveObjectRead = null;
	}

	private void OnRead(string group, long id)
	{
		if (group != "posts" || Array.IndexOf(ids, id) < 0) return;

		// Core checks the cache while priming. Detach first to avoid recursion.
		StopObserving();
		if (context.Globals["current_user"].AsObject() is WP_User user && user.ID.ToLong() == 0 &&
		    context.Globals["wpdb"].AsObject() is wpdb db && db.GetType() == typeof(wpdb) &&
		    WpPostPriming.AllowsBatch(context, db) && WpPostPriming.CanPrime(context) &&
		    ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()))
			Prime();
	}

	public void Prime()
	{
		if (_completed) return;
		context.GetDeclaredFunction("_prime_post_caches")?.Invoke(context, null, WpPostPriming.Ids(ids), false, false);
		_completed = true;
	}

	// True means we attempted the combined query. A null row leaves the original
	// WordPress query in control and the ordinary routing prime available.
	public bool TryJoin(wpdb db, StringBuilder probe, PhpArray args, int columns, out PhpArray row)
	{
		row = null;
		if (_completed || cache.ObserveObjectRead != OnRead ||
		    !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()) ||
		    context.GetDeclaredFunction("_get_non_cached_ids") is not { } missing ||
		    context.GetDeclaredFunction("update_post_cache") is not { } update) return false;

		StopObserving();
		var pending = missing.Invoke(context, null, WpPostPriming.Ids(ids), "posts").AsArray();
		if (pending is not { Count: > 0 })
		{
			_completed = pending != null;
			return false;
		}

		// The scalar checks must still return one row if every hinted post was deleted.
		var sql = new StringBuilder("SELECT checks.*, p.* FROM (").Append(probe)
			.Append(") AS checks LEFT JOIN %i AS p ON p.ID IN (");
		args.Add(db.posts);
		var first = true;
		foreach (var pair in pending)
		{
			if (!first) sql.Append(',');
			sql.Append("%d");
			args.Add(pair.Value);
			first = false;
		}

		var prepared = db.prepare(sql.Append(')').ToString(), args);
		if (prepared.IsFalse) return true;
		// Read core's row objects directly. Leave wpdb's last_result untouched.
		var rows = db.get_results(prepared, "OBJECT").AsArray();
		if (db.__get("result").AsObject() is not mysqli_result result ||
		    !Split(rows, result.field_count, columns, out row, out var posts)) return true;

		if (posts.Count != 0)
		{
			update.Invoke(context, null, PhpValue.Create(PhpAlias.Create(posts)));
			Seed(db.posts.ToString(context), posts);
		}
		_completed = true;
		return true;
	}

	internal void Seed(string table, PhpArray posts)
	{
		_joined = posts;
		_table = table;
		_lastChanged = context.Call("wp_cache_get_last_changed", "posts").ToString(context);
	}

	public void Register(WpApp app)
	{
		if (!string.IsNullOrEmpty(_lastChanged))
			app.AddFilter("posts_pre_query", new Func<PhpValue, WP_Query, PhpValue>(Read), int.MaxValue, 2);
	}

	// A primary key determines the whole row. Accept only the full projection,
	// the ID and type predicates and optional ordering by a core column.
	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.\*\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		@"\s+AND \k<table>\.ID = (?<id>[1-9][0-9]{0,18}) AND \k<table>\.post_type = '(?<type>[a-z0-9_-]{1,20})'" +
		@"(?:\s+ORDER BY \k<table>\.(?:ID|post_date|post_name|post_title|menu_order|post_modified) (?:ASC|DESC))?\s*\z")]
	private static partial Regex ById();

	private PhpValue Read(PhpValue prior, WP_Query query)
	{
		if (!prior.IsNull || !query.request.IsString(out var sql) || sql.Length > 1024 ||
		    !sql.Contains(".ID = ", StringComparison.Ordinal)) return prior;

		var match = ById().Match(sql);
		if (!match.Success || match.Groups["table"].Value != _table ||
		    !long.TryParse(match.Groups["id"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
		    !query.get("cache_results").ToBoolean() || query.get("suppress_filters").ToBoolean() ||
		    query.get("fields").ToString() is not ("" or "all") || query.is_preview().ToBoolean() || query.is_feed().ToBoolean() ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    db.posts.ToString(context) != _table || !ReferenceEquals(cache, context.Globals["wp_object_cache"].AsObject()) ||
		    !WpPostPriming.AllowsBatch(context, db) || !WpPostPriming.CanPrime(context)) return prior;

		// With no LIMIT, core counts the returned rows. Let it run any count filters itself.
		var count = !query.get("no_found_rows").ToBoolean();
		if (count && context.Globals["wp_filter"].AsArray().ContainsKey("found_posts")) return prior;
		if (context.Call("wp_cache_get_last_changed", "posts").ToString(context) != _lastChanged) return prior;

		foreach (var pair in _joined)
		{
			if (pair.Value.AsObject() is not stdClass post || post.GetRuntimeFields() is not { } fields ||
			    fields["ID"].ToLong() != id) continue;

			// A deletion, replacement or cache flush after the probe invalidates this shortcut.
			if (fields["filter"].ToString() != "raw" || fields["post_type"].ToString() != match.Groups["type"].Value ||
			    fields["post_status"].ToString() != "publish" || !fields["post_password"].StrictEquals("") ||
			    context.Call("wp_cache_get", id, "posts").AsObject() is not stdClass current ||
			    current.GetRuntimeFields() is not { } actual || !PhpValue.Create(fields).StrictEquals(actual)) return prior;

			if (count) query.found_posts = 1;
			return new PhpArray { PhpValue.FromClass(current) };
		}
		return prior;
	}

	internal static bool Split(PhpArray rows, int fields, int columns, out PhpArray probe, out PhpArray posts)
	{
		probe = posts = null;
		if (rows is not { Count: > 0 } || fields <= columns) return false;
		var checks = new PhpArray(columns);
		var objects = new PhpArray(rows.Count);
		foreach (var item in rows)
		{
			// Duplicate field names (e.g. a custom posts column matching a probe
			// alias) collapse in the row object. Never cache an incomplete post.
			if (item.Value.AsObject() is not stdClass record ||
			    record.GetRuntimeFields() is not { } data || data.Count != fields)
				return false;
			var post = new PhpArray(fields - columns);
			int index = 0;
			foreach (var pair in data)
			{
				if (index++ >= columns) post[pair.Key] = pair.Value;
				else if (checks.Count < columns) checks.Add(pair.Value);
			}
			if (!post.ContainsKey("ID")) return false;
			if (post["ID"].IsNull)
			{
				if (rows.Count != 1) return false;
			}
			else objects.Add(PhpValue.FromClass(post.AsStdClass()));
		}
		probe = checks;
		posts = objects;
		return true;
	}
}
