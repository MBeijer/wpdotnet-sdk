using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Combine independent public single-post lookups with the same type and ordering.</summary>
internal sealed partial class WpPostSlugBatch(Context context, HashSet<WpPostSlugBatch.Lookup> requested, WpPostSlugBatch.Lookup[] hints)
{
	internal readonly record struct Lookup(string Type, string Slug, string Order);
	private const int MaxLookups = 32;
	private readonly Dictionary<Lookup, long> _ids = new();
	private string _lastChanged;
	private bool _loading;

	// Match the complete projection, three equality predicates in any order
	// and an explicit ordering by core columns. Never replay a previous query.
	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.\*\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		@"(?:\s+AND\s+(?:\k<table>\.post_name = '(?<slug>[A-Za-z0-9_-]{1,200})'|" +
		@"\k<table>\.post_type = '(?<type>[a-z0-9_-]{1,20})'|\(\(\k<table>\.post_status = 'publish'\)\))){3}" +
		@"\s+ORDER BY (?<order>\k<table>\.(?:ID|menu_order|post_title|post_date|post_name|post_modified) (?:ASC|DESC)" +
		@"(?:, \k<table>\.(?:ID|menu_order|post_title|post_date|post_name|post_modified) (?:ASC|DESC)){0,3})" +
		@"\s+LIMIT 0, 1\s*\z")]
	private static partial Regex SinglePost();

	internal static bool TryParse(string sql, string table, out Lookup lookup)
	{
		lookup = default;
		if (sql is not { Length: > 0 and <= 1024 } || !sql.Contains(".post_name =", StringComparison.Ordinal)) return false;
		var match = SinglePost().Match(sql);
		if (!match.Success || match.Groups["table"].Value != table ||
		    match.Groups["type"].Captures.Count != 1 || match.Groups["slug"].Captures.Count != 1) return false;
		lookup = new(match.Groups["type"].Value, match.Groups["slug"].Value, match.Groups["order"].Value);
		return true;
	}

	public void Register(WpApp app) =>
		app.AddFilter("posts_pre_query", new Func<PhpValue, WP_Query, PhpValue>(Read), int.MaxValue, 2);

	private PhpValue Read(PhpValue posts, WP_Query query)
	{
		if (!posts.IsNull || _loading || !query.get("no_found_rows").ToBoolean() ||
		    !query.get("cache_results").ToBoolean() || query.get("fields").ToString() is not ("" or "all") ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !TryParse(query.request.ToString(context), db.posts.ToString(context), out var lookup) ||
		    !AllowsBatch(db) || context.Call("is_user_logged_in").ToBoolean())
			return posts;

		if (requested.Count < MaxLookups) requested.Add(lookup);
		if (hints.Length < 2) return posts;

		var changed = context.Call("wp_cache_get_last_changed", "posts").ToString(context);
		return Resolve(lookup, changed, batch => Load(db, lookup, batch));
	}

	internal PhpValue Resolve(Lookup lookup, string changed, Func<Lookup[], PhpArray> load)
	{
		// Respect the same invalidation boundary as WordPress's post query cache.
		if (string.IsNullOrEmpty(changed)) return PhpValue.Null;
		if (changed != _lastChanged)
		{
			_ids.Clear();
			_lastChanged = changed;
		}

		if (!_ids.TryGetValue(lookup, out var id))
		{
			if (Array.IndexOf(hints, lookup) < 0) return PhpValue.Null;
			var batch = Array.FindAll(hints, item => item.Type == lookup.Type && item.Order == lookup.Order);
			if (batch.Length is < 2 or > MaxLookups) return PhpValue.Null;
			PhpArray row;
			_loading = true;
			try { row = load(batch); }
			finally { _loading = false; }
			if (row == null || row.Count != batch.Length) return PhpValue.Null;

			// A SQL NULL is a legitimate miss. Unexpected results must leave the
			// original WP_Query in charge of the entire batch.
			Span<long> ids = stackalloc long[MaxLookups];
			for (var i = 0; i < batch.Length; i++)
			{
				if (!row.ContainsKey(i)) return PhpValue.Null;
				if (row[i].IsNull) ids[i] = 0;
				else if (!long.TryParse(row[i].ToString(context), NumberStyles.None, CultureInfo.InvariantCulture, out ids[i]) ||
				         ids[i] <= 0) return PhpValue.Null;
			}
			for (var i = 0; i < batch.Length; i++)
				_ids[batch[i]] = ids[i];
			id = _ids[lookup];
		}

		return id == 0 ? new PhpArray() : new PhpArray { (PhpValue)id };
	}

	internal bool AllowsBatch(wpdb db)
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

	private static PhpArray Load(wpdb db, Lookup current, Lookup[] batch)
	{
		// One scalar subquery per slug preserves collation, duplicates, tie
		// breaking and null results without loading entire rows or guessing IDs.
		var sql = new StringBuilder("SELECT ");
		var args = new PhpArray();
		for (var i = 0; i < batch.Length; i++)
		{
			if (i != 0) sql.Append(", ");
			sql.Append("(SELECT ID FROM %i WHERE post_type = %s AND post_status = 'publish' AND post_name = %s ORDER BY ")
				.Append(current.Order).Append(" LIMIT 1) AS p").Append(i);
			args.Add(db.posts);
			args.Add(current.Type);
			args.Add(batch[i].Slug);
		}
		var prepared = db.prepare(sql.ToString(), args);
		return prepared.IsFalse ? null : db.get_row(prepared, "ARRAY_N", 0).AsArray();
	}
}
