using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Resolve recurring term lookups together, using the database's own collation.</summary>
internal sealed partial class WpTermLookupBatch(Context context, HashSet<WpTermLookupBatch.Lookup> requested, WpTermLookupBatch.Lookup[] hints)
{
	internal readonly record struct Lookup(string Taxonomy, string Field, string Value, string Order = null);
	internal readonly record struct Result(long Id, long[] List = null);
	private const int MaxLookups = 16;
	private const int MaxTerms = 32;
	private string _lastChanged;
	private Result[] _ids;
	private bool _loading;
	private wpdb _database;
	private string _termsTable, _taxonomyTable;
	internal int Count => hints.Length;

	internal string PrepareJoin(wpdb db)
	{
		if (_loading || _lastChanged != null || hints.Length is < 1 or > MaxLookups ||
		    !db.terms.IsString(out var terms) || string.IsNullOrEmpty(terms) ||
		    !db.term_taxonomy.IsString(out var taxonomy) || string.IsNullOrEmpty(taxonomy)) return null;
		// Posts and terms have independent invalidation keys, even when read in one statement.
		var salt = context.Call("wp_cache_get_last_changed", "terms").ToString(context);
		if (string.IsNullOrEmpty(salt)) return null;
		RememberTables(db);
		return salt;
	}

	private void RememberTables(wpdb db)
	{
		_database = db;
		_termsTable = db.terms.ToString(context);
		_taxonomyTable = db.term_taxonomy.ToString(context);
	}

	// An optional LIMIT 1 is equivalent only for zero or one matching rows.
	// Retain the lookup keys, never SQL or results from a previous request.
	[GeneratedRegex(@"\ASELECT\s+t\.term_id\s+FROM\s+(?<terms>[a-zA-Z0-9_]+) AS t\s+INNER JOIN (?<tax>[a-zA-Z0-9_]+) AS tt ON t\.term_id = tt\.term_id" +
		@"\s+WHERE tt\.taxonomy IN \('(?<taxonomy>[a-zA-Z0-9_-]{1,32})'\)(?: AND t\." +
		@"(?:(?<field>slug|name) IN \('(?<value>[a-zA-Z0-9_ -]{1,200})'\)|(?<field>term_id) IN \( (?<value>[1-9][0-9]{0,18}) \))" +
		@"(?:\s+LIMIT 1)?|\s+ORDER BY t\.(?<field>name|slug|term_id) (?<order>ASC|DESC))\s*\z")]
	private static partial Regex TermQuery();

	internal static bool TryParse(string sql, string terms, string termTaxonomy, out Lookup lookup)
	{
		lookup = default;
		if (sql is not { Length: > 0 and <= 1024 }) return false;
		var match = TermQuery().Match(sql);
		if (!match.Success || match.Groups["terms"].Value != terms || match.Groups["tax"].Value != termTaxonomy)
			return false;
		lookup = new(match.Groups["taxonomy"].Value, match.Groups["field"].Value, match.Groups["value"].Value,
			match.Groups["order"].Success ? match.Groups["order"].Value : null);
		return lookup.Order != null || lookup.Field != "term_id" ||
		       long.TryParse(lookup.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _);
	}

	public void Register(WpApp app) =>
		app.AddFilter("terms_pre_query", new Func<PhpValue, WP_Term_Query, PhpValue>(Read), int.MaxValue, 2);

	private PhpValue Read(PhpValue terms, WP_Term_Query query)
	{
		if (!terms.IsNull || _loading || query.GetType() != typeof(WP_Term_Query) ||
		    query.query_vars.AsArray() is not { } args ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !TryParse(query.request.ToString(context), db.terms.ToString(context), db.term_taxonomy.ToString(context), out var lookup) ||
		    !Eligible(args, lookup.Order != null) ||
		    !WpPostPriming.AllowsBatch(context, db) || context.Call("is_user_logged_in").ToBoolean() ||
		    context.Call("wp_using_ext_object_cache").ToBoolean())
			return terms;

		if (requested.Count < MaxLookups) requested.Add(lookup);
		if (hints.Length < 2 && _ids == null) return terms;
		if (_database != null && (!ReferenceEquals(db, _database) || _termsTable != db.terms.ToString(context) ||
		    _taxonomyTable != db.term_taxonomy.ToString(context))) return terms;
		var changed = context.Call("wp_cache_get_last_changed", "terms").ToString(context);
		var (id, list) = Resolve(lookup, changed, () => Load(db));
		if (list != null) return ReadTerms(list, args["update_term_meta_cache"].ToBoolean(), args["hide_empty"].ToBoolean());
		if (id < 0)
		{
			// A tied or oversized list still needs its own query. Do not keep
			// priming it on every request when the last probe could not serve it.
			if (lookup.Order != null && _ids != null && Array.IndexOf(hints, lookup) >= 0)
				requested.Remove(lookup);
			return terms;
		}
		if (id == 0) return new PhpArray();

		// Run core's normal object lookup and term filters for each use.
		var term = context.Call("get_term", id);
		return term.AsObject() is WP_Term ? new PhpArray { term } : new PhpArray();
	}

	private PhpArray ReadTerms(long[] ids, bool metadata, bool hideEmpty)
	{
		var result = new PhpArray(ids.Length);
		if (ids.Length == 0) return result;
		context.Call("_prime_term_caches", WpPostPriming.Ids(ids), false);
		var filteredIds = metadata ? new PhpArray(ids.Length) : null;
		for (var i = 0; i < ids.Length; i++)
		{
			var value = context.Call("get_term", ids[i]);
			if (value.AsObject() is not WP_Term term) continue;
			result[i] = value;
			if (metadata && !hideEmpty) filteredIds[i] = term.term_id;
		}
		if (hideEmpty)
		{
			// Core filters the whole list before inspecting descendants. Removing
			// an empty branch leaves the original keys intact, including for metadata.
			for (var i = 0; i < ids.Length; i++)
			{
				if (result[i].AsObject() is not WP_Term term) continue;
				if (!term.count.ToBoolean() && !HasPopulatedDescendant(term)) result.RemoveKey(new IntStringKey(i));
				else if (metadata) filteredIds[i] = term.term_id;
			}
		}
		if (metadata) context.Call("wp_lazyload_term_meta", filteredIds);
		return result;
	}

	private bool HasPopulatedDescendant(WP_Term term)
	{
		if (context.Call("get_term_children", term.term_id, term.taxonomy).AsArray() is not { } children) return false;
		foreach (var child in children)
			if (context.Call("get_term", child.Value, term.taxonomy).AsObject() is WP_Term descendant && descendant.count.ToBoolean())
				return true;
		return false;
	}

	internal static bool Eligible(PhpArray args, bool list = false) =>
		(list ? !args["number"].ToBoolean() && !args["offset"].ToBoolean() :
			args["get"].ToString() == "all" && !args["update_term_meta_cache"].ToBoolean()) &&
		args["fields"].ToString() == "all" && args["cache_results"].ToBoolean() &&
		!args["pad_counts"].ToBoolean() && !args["child_of"].ToBoolean() && !args["childless"].ToBoolean() &&
		(args["hierarchical"].ToBoolean() ? list && args["hide_empty"].ToBoolean() : !args["hide_empty"].ToBoolean());

	// Without a list, -1 delegates to core, 0 is a verified miss and positive values are term IDs.
	internal Result Resolve(Lookup lookup, string changed, Func<PhpArray> load)
	{
		if (hints.Length is < 1 or > MaxLookups || string.IsNullOrEmpty(changed)) return new(-1);
		var index = Array.IndexOf(hints, lookup);
		if (index < 0) return new(-1);
		if (changed != _lastChanged)
		{
			_ids = null;
			_lastChanged = changed;
			// A lone lookup only saves a round trip when included in the posts probe.
			if (hints.Length == 1) return new(-1);
			_loading = true;
			PhpArray row;
			try { row = load(); }
			finally { _loading = false; }
			if (row == null || row.Count != hints.Length) return new(-1);
			_ids = ReadIds(row, 0);
		}
		return _ids == null ? new(-1) : _ids[index];
	}

	internal Result[] ReadIds(PhpArray row, int offset)
	{
		var ids = new Result[hints.Length];
		for (var i = 0; i < ids.Length; i++)
		{
			if (!row.ContainsKey(offset + i)) return null;
			var text = row[offset + i].ToString(context);
			if (hints[i].Order != null)
				ids[i] = ParseList(text);
			else if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id) && id >= -1)
				ids[i] = new(id);
			else return null;
		}
		return ids;
	}

	// Each ID includes its terminator inside GROUP_CONCAT. Even a result cut
	// halfway through the last ID by group_concat_max_len must fall back to core.
	internal static Result ParseList(ReadOnlySpan<char> text)
	{
		var colon = text.IndexOf(':');
		if (colon < 1 || !int.TryParse(text[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var count) ||
		    count > MaxTerms) return new(-1);
		text = text[(colon + 1)..];
		var ids = new long[count];
		for (var i = 0; i < count; i++)
		{
			var end = text.IndexOf(',');
			if (end < 1 || !long.TryParse(text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out ids[i]) ||
			    ids[i] <= 0) return new(-1);
			text = text[(end + 1)..];
		}
		return text.IsEmpty ? new(0, ids) : new(-1);
	}

	internal void Seed(Result[] ids, string changed)
	{
		_lastChanged = changed;
		_ids = ids;
	}

	internal void AppendColumns(StringBuilder sql, PhpArray args, wpdb db)
	{
		for (var i = 0; i < hints.Length; i++)
		{
			if (args.Count != 0) sql.Append(", ");
			var key = hints[i];
			if (key.Order != null)
			{
				// Bound the sort and reject ties under the database collation.
				sql.Append("(SELECT CASE WHEN COUNT(*) <= ").Append(MaxTerms)
					.Append(" AND COUNT(DISTINCT sort_key) = COUNT(*) THEN CONCAT(COUNT(*), ':', ")
					.Append("COALESCE(GROUP_CONCAT(CONCAT(term_id, ',') ORDER BY sort_key ")
					.Append(key.Order == "DESC" ? "DESC" : "ASC").Append(" SEPARATOR ''), '')) ELSE '-' END ")
					.Append("FROM (SELECT t.term_id, t.%i AS sort_key FROM %i AS t INNER JOIN %i AS tt ")
					.Append("ON t.term_id = tt.term_id WHERE tt.taxonomy = %s LIMIT ").Append(MaxTerms + 1)
					.Append(") AS candidates) AS t").Append(i);
				args.Add(key.Field);
				args.Add(db.terms);
				args.Add(db.term_taxonomy);
				args.Add(key.Taxonomy);
				continue;
			}
			sql.Append("(SELECT CASE WHEN COUNT(*) > 1 THEN -1 ELSE COALESCE(MIN(t.term_id), 0) END ")
				.Append("FROM %i AS t INNER JOIN %i AS tt ON t.term_id = tt.term_id ")
				.Append("WHERE tt.taxonomy = %s AND t.%i = ")
				.Append(key.Field == "term_id" ? "%d" : "%s").Append(") AS t").Append(i);
			args.Add(db.terms);
			args.Add(db.term_taxonomy);
			args.Add(key.Taxonomy);
			args.Add(key.Field);
			args.Add(key.Value);
		}
	}

	private PhpArray Load(wpdb db)
	{
		RememberTables(db);
		var sql = new StringBuilder("SELECT ");
		var args = new PhpArray();
		AppendColumns(sql, args, db);
		var prepared = db.prepare(sql.ToString(), args);
		return prepared.IsFalse ? null : db.get_row(prepared, "ARRAY_N", 0).AsArray();
	}
}
