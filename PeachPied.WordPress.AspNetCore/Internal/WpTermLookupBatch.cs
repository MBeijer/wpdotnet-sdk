using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Resolve recurring single-term predicates together, using the database's own collation.</summary>
internal sealed partial class WpTermLookupBatch(Context context, HashSet<WpTermLookupBatch.Lookup> requested, WpTermLookupBatch.Lookup[] hints)
{
	internal readonly record struct Lookup(string Taxonomy, string Field, string Value);
	private const int MaxLookups = 16;
	private string _lastChanged;
	private long[] _ids;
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
		_database = db;
		_termsTable = terms;
		_taxonomyTable = taxonomy;
		return salt;
	}

	// An optional LIMIT 1 is equivalent only for zero or one matching rows.
	// Retain the lookup keys, never SQL or results from a previous request.
	[GeneratedRegex(@"\ASELECT\s+t\.term_id\s+FROM\s+(?<terms>[a-zA-Z0-9_]+) AS t\s+INNER JOIN (?<tax>[a-zA-Z0-9_]+) AS tt ON t\.term_id = tt\.term_id" +
		@"\s+WHERE tt\.taxonomy IN \('(?<taxonomy>[a-zA-Z0-9_-]{1,32})'\) AND t\." +
		@"(?:(?<field>slug|name) IN \('(?<value>[a-zA-Z0-9_ -]{1,200})'\)|(?<field>term_id) IN \( (?<value>[1-9][0-9]{0,18}) \))" +
		@"(?:\s+LIMIT 1)?\s*\z")]
	private static partial Regex SingleTerm();

	internal static bool TryParse(string sql, string terms, string termTaxonomy, out Lookup lookup)
	{
		lookup = default;
		if (sql is not { Length: > 0 and <= 1024 }) return false;
		var match = SingleTerm().Match(sql);
		if (!match.Success || match.Groups["terms"].Value != terms || match.Groups["tax"].Value != termTaxonomy)
			return false;
		lookup = new(match.Groups["taxonomy"].Value, match.Groups["field"].Value, match.Groups["value"].Value);
		return lookup.Field != "term_id" || long.TryParse(lookup.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _);
	}

	public void Register(WpApp app) =>
		app.AddFilter("terms_pre_query", new Func<PhpValue, WP_Term_Query, PhpValue>(Read), int.MaxValue, 2);

	private PhpValue Read(PhpValue terms, WP_Term_Query query)
	{
		if (!terms.IsNull || _loading || query.GetType() != typeof(WP_Term_Query) ||
		    query.query_vars.AsArray() is not { } args || !Eligible(args) ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !TryParse(query.request.ToString(context), db.terms.ToString(context), db.term_taxonomy.ToString(context), out var lookup) ||
		    !WpPostPriming.AllowsBatch(context, db) || context.Call("is_user_logged_in").ToBoolean() ||
		    context.Call("wp_using_ext_object_cache").ToBoolean())
			return terms;

		if (requested.Count < MaxLookups) requested.Add(lookup);
		if (hints.Length < 2 && _ids == null) return terms;
		if (_database != null && (!ReferenceEquals(db, _database) || _termsTable != db.terms.ToString(context) ||
		    _taxonomyTable != db.term_taxonomy.ToString(context))) return terms;
		var changed = context.Call("wp_cache_get_last_changed", "terms").ToString(context);
		var id = Resolve(lookup, changed, () => Load(db));
		if (id < 0) return terms;
		if (id == 0) return new PhpArray();

		// Run core's normal object lookup and term filters for each use.
		var term = context.Call("get_term", id);
		return term.AsObject() is WP_Term ? new PhpArray { term } : new PhpArray();
	}

	internal static bool Eligible(PhpArray args) =>
		args["get"].ToString() == "all" && args["fields"].ToString() == "all" &&
		args["cache_results"].ToBoolean() && !args["update_term_meta_cache"].ToBoolean() &&
		!args["hierarchical"].ToBoolean() && !args["pad_counts"].ToBoolean() &&
		!args["child_of"].ToBoolean() && !args["childless"].ToBoolean() && !args["hide_empty"].ToBoolean();

	// -1 delegates to core, 0 is a verified miss, and positive values are term IDs.
	internal long Resolve(Lookup lookup, string changed, Func<PhpArray> load)
	{
		if (hints.Length is < 1 or > MaxLookups || string.IsNullOrEmpty(changed)) return -1;
		var index = Array.IndexOf(hints, lookup);
		if (index < 0) return -1;
		if (changed != _lastChanged)
		{
			_ids = null;
			_lastChanged = changed;
			// A lone lookup only saves a round trip when included in the posts probe.
			if (hints.Length == 1) return -1;
			_loading = true;
			PhpArray row;
			try { row = load(); }
			finally { _loading = false; }
			if (row == null || row.Count != hints.Length) return -1;
			_ids = ReadIds(row, 0);
		}
		return _ids == null ? -1 : _ids[index];
	}

	internal long[] ReadIds(PhpArray row, int offset)
	{
		var ids = new long[hints.Length];
		for (var i = 0; i < ids.Length; i++)
		{
			if (!row.ContainsKey(offset + i) || !long.TryParse(row[offset + i].ToString(context),
			    NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ids[i]) || ids[i] < -1)
				return null;
		}
		return ids;
	}

	internal void Seed(long[] ids, string changed)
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
		var sql = new StringBuilder("SELECT ");
		var args = new PhpArray();
		AppendColumns(sql, args, db);
		var prepared = db.prepare(sql.ToString(), args);
		return prepared.IsFalse ? null : db.get_row(prepared, "ARRAY_N", 0).AsArray();
	}
}
