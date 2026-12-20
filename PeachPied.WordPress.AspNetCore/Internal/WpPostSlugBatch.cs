using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Combine independent public single-post lookups, preserving each lookup's ordering.</summary>
internal sealed partial class WpPostSlugBatch(Context context, HashSet<WpPostSlugBatch.Lookup> requested, WpPostSlugBatch.Lookup[] hints)
{
	internal readonly record struct Lookup(string Type, string Slug, string Order, long? Parent = null);
	private const int MaxLookups = 32;
	private readonly Dictionary<Lookup, long> _ids = new();
	private string _lastChanged;
	private bool _loading;
	internal int Count => hints.Length;
	private const string OrderColumn = @"\k<table>\.(?:ID|menu_order|post_title|post_date|post_name|post_modified) (?:ASC|DESC)";
	private const string Ordering = OrderColumn + "(?:, " + OrderColumn + "){0,3}";

	// Match the complete projection, three equality predicates in any order
	// and an explicit ordering by core columns. Never replay a previous query.
	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.\*\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		@"(?:\s+AND\s+(?:\k<table>\.post_name = '(?<slug>[A-Za-z0-9_-]{1,200})'|" +
		@"\k<table>\.post_type = '(?<type>[a-z0-9_-]{1,20})'|\(\(\k<table>\.post_status = 'publish'\)\))){3}" +
		@"\s+ORDER BY (?<order>" + Ordering + ")" +
		@"\s+LIMIT 0, 1\s*\z")]
	private static partial Regex SinglePost();

	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.\*\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		@"\s+AND \k<table>\.post_parent = (?<parent>[1-9][0-9]{0,18})" +
		@"\s+AND \k<table>\.post_type = '(?<type>[a-z0-9_-]{1,20})'" +
		@"\s+AND \(\(\k<table>\.post_status = 'publish'\)\)" +
		@"\s+ORDER BY (?<order>" + Ordering + @")\s+LIMIT 0, 1\s*\z")]
	private static partial Regex FirstChild();

	[GeneratedRegex(@"\A(?=(?<table>[A-Za-z0-9_]+)\.)" + Ordering + @"\z")]
	private static partial Regex KnownOrder();

	internal bool CanJoin(string table)
	{
		if (_loading || _lastChanged != null || hints.Length is < 1 or > MaxLookups) return false;
		foreach (var hint in hints)
		{
			var match = KnownOrder().Match(hint.Order);
			if (!match.Success || match.Groups["table"].Value != table) return false;
		}
		return true;
	}

	internal static bool TryParse(string sql, string table, out Lookup lookup)
	{
		lookup = default;
		if (sql is not { Length: > 0 and <= 1024 }) return false;
		if (sql.Contains(".post_parent =", StringComparison.Ordinal))
		{
			var child = FirstChild().Match(sql);
			if (!child.Success || child.Groups["table"].Value != table ||
			    !long.TryParse(child.Groups["parent"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parent))
				return false;
			lookup = new(child.Groups["type"].Value, null, child.Groups["order"].Value, parent);
			return true;
		}
		if (!sql.Contains(".post_name =", StringComparison.Ordinal)) return false;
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
		    !WpPostPriming.AllowsBatch(context, db) || context.Call("is_user_logged_in").ToBoolean() ||
		    context.Call("wp_using_ext_object_cache").ToBoolean())
			return posts;

		if (requested.Count < MaxLookups) requested.Add(lookup);
		if (hints.Length < 2 && _ids.Count == 0) return posts;

		var changed = context.Call("wp_cache_get_last_changed", "posts").ToString(context);
		return Resolve(lookup, changed, batch => Load(db, batch));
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
			if (!Store(batch, row, 0)) return PhpValue.Null;
			id = _ids[lookup];
		}

		if (id < 0)
		{
			requested.Remove(lookup);
			return PhpValue.Null;
		}
		return id == 0 ? new PhpArray() : new PhpArray { (PhpValue)id };
	}

	internal bool Seed(PhpArray row, int offset, string changed)
	{
		if (_lastChanged != null || string.IsNullOrEmpty(changed) || !Store(hints, row, offset)) return false;
		_lastChanged = changed;
		return true;
	}

	private bool Store(Lookup[] batch, PhpArray row, int offset)
	{
		// A SQL NULL is a legitimate miss. Validate the entire row before storing any IDs.
		if (row == null || batch.Length is < 1 or > MaxLookups || row.Count != offset + batch.Length) return false;
		Span<long> ids = stackalloc long[MaxLookups];
		for (var i = 0; i < batch.Length; i++)
		{
			if (!row.ContainsKey(offset + i)) return false;
			var value = row[offset + i];
			if (value.IsNull) ids[i] = 0;
			else if (batch[i].Parent.HasValue && value.ToString(context) == "-1") ids[i] = -1;
			else if (!long.TryParse(value.ToString(context), NumberStyles.None, CultureInfo.InvariantCulture, out ids[i]) ||
			         ids[i] <= 0) return false;
		}
		for (var i = 0; i < batch.Length; i++)
			_ids[batch[i]] = ids[i];
		return true;
	}

	internal void AppendColumns(StringBuilder sql, PhpArray args, PhpValue table) =>
		AppendColumns(sql, args, table, hints);

	private static void AppendColumns(StringBuilder sql, PhpArray args, PhpValue table, Lookup[] batch)
	{
		// One scalar subquery per slug preserves collation, duplicates, tie
		// breaking and null results without loading entire rows or guessing IDs.
		for (var i = 0; i < batch.Length; i++)
		{
			if (args.Count != 0) sql.Append(", ");
			if (batch[i].Parent is long parent)
			{
				// Stop after two matches. Only an empty or single-child result
				// is independent of sorting, collation and ties in the title.
				sql.Append("(SELECT CASE WHEN COUNT(*) > 1 THEN -1 ELSE MAX(ID) END FROM ")
					.Append("(SELECT ID FROM %i WHERE post_parent = %d AND post_type = %s ")
					.Append("AND post_status = 'publish' LIMIT 2) AS children) AS child").Append(i);
				args.Add(table);
				args.Add(parent);
				args.Add(batch[i].Type);
				continue;
			}
			sql.Append("(SELECT ID FROM %i WHERE post_type = %s AND post_status = 'publish' AND post_name = %s ORDER BY ")
				.Append(batch[i].Order).Append(" LIMIT 1) AS slug").Append(i);
			args.Add(table);
			args.Add(batch[i].Type);
			args.Add(batch[i].Slug);
		}
	}

	private static PhpArray Load(wpdb db, Lookup[] batch)
	{
		var sql = new StringBuilder("SELECT ");
		var args = new PhpArray();
		AppendColumns(sql, args, db.posts, batch);
		var prepared = db.prepare(sql.ToString(), args);
		return prepared.IsFalse ? null : db.get_row(prepared, "ARRAY_N", 0).AsArray();
	}
}
