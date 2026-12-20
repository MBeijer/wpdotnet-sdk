using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Recognize unsatisfiable post queries and batch fresh checks for recurring empty post types.</summary>
internal sealed partial class WpEmptyPostTypes(Context context, HashSet<string> requested, string[] hints,
	WpPostSlugBatch slugs = null, WpTermLookupBatch terms = null, WpPostBatch postBatch = null)
{
	private const int MaxTypes = 16;
	private const string TypeFilter = @"\s+AND \k<table>\.post_type = '(?<type>[a-z0-9_-]{1,20})'";
	private const string StatusFilter = @"\s+AND \(\(\k<table>\.post_status = '[a-z0-9_-]{1,20}'(?: OR \k<table>\.post_status = '[a-z0-9_-]{1,20}'){0,15}\)\)";
	private const string OrderColumn = @"\k<table>\.(?:ID|post_date|post_name|post_title|post_author|post_modified|post_parent|menu_order|comment_count) (?:ASC|DESC)";
	private const string Ordering = @"(?:\s+ORDER BY " + OrderColumn + "(?:, " + OrderColumn + @"){0,7})?";
	private readonly HashSet<string> _absent = new(StringComparer.Ordinal);
	private string _lastChanged;

	// Only plain list queries constrained to one type. Never replay a query or
	// a status from a previous visitor. The probe checks every status instead.
	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.\*\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		TypeFilter + StatusFilter + Ordering + @"\s*\z")]
	private static partial Regex PostList();

	// WP_Tax_Query emits a false predicate when no term can match. Require
	// the entire core SELECT so an OR, UNION or aggregate cannot change that result.
	[GeneratedRegex(@"\ASELECT\s+(?<table>[A-Za-z0-9_]+)\.(?:\*|ID)\s+FROM\s+\k<table>\s+WHERE\s+1=1" +
		@"\s+AND\s+\(\s*0 = 1\s*\)" + TypeFilter + StatusFilter +
		@"(?:\s+GROUP BY \k<table>\.ID)?" + Ordering + @"(?:\s+LIMIT [0-9]+, [0-9]+)?\s*\z")]
	private static partial Regex EmptySelection();

	internal static bool CannotMatch(string sql, string table)
	{
		if (sql is not { Length: > 0 and <= 2048 }) return false;
		var match = EmptySelection().Match(sql);
		return match.Success && match.Groups["table"].Value == table;
	}

	internal static string GetTypeName(string sql, string table)
	{
		if (sql is not { Length: > 0 and <= 2048 }) return null;
		var match = PostList().Match(sql);
		return match.Success && match.Groups["table"].Value == table ? match.Groups["type"].Value : null;
	}

	public void Register(WpApp app)
	{
		app.AddFilter("posts_results", new Func<PhpValue, WP_Query, PhpValue>(Learn), int.MinValue, 2);
		app.AddFilter("posts_pre_query", new Func<PhpValue, WP_Query, PhpValue>(Read), int.MaxValue, 2);
	}

	private bool CanBypassDatabase(wpdb db) =>
		context.Globals["current_user"].AsObject() is WP_User user && user.ID.ToLong() == 0 &&
		WpPostPriming.AllowsBatch(context, db) && !context.Call("wp_using_ext_object_cache").ToBoolean();

	private bool Eligible(WP_Query query, out wpdb db, out string type)
	{
		type = null;
		db = context.Globals["wpdb"].AsObject() as wpdb;
		if (db?.GetType() != typeof(wpdb) || !query.get("no_found_rows").ToBoolean() ||
		    !query.get("cache_results").ToBoolean() || query.get("suppress_filters").ToBoolean() ||
		    query.get("fields").ToString() is not ("" or "all") || query.get("posts_per_page").ToLong() != -1)
			return false;
		type = GetTypeName(query.request.ToString(context), db.posts.ToString(context));
		return type != null && CanBypassDatabase(db);
	}

	private PhpValue Learn(PhpValue posts, WP_Query query)
	{
		// If another status has rows, a type-wide probe won't help this list.
		if (posts.AsArray() is { Count: 0 } && requested.Count < MaxTypes && Eligible(query, out _, out var type) &&
		    (_lastChanged == null || _absent.Contains(type) || Array.IndexOf(hints, type) < 0))
			requested.Add(type);
		return posts;
	}

	private PhpValue Read(PhpValue posts, WP_Query query)
	{
		if (!posts.IsNull) return posts;

		// This is a property of the current query, independent of previous
		// requests and of whether the post type contains any rows.
		if (query.request.IsString(out var sql) && sql.Contains("0 = 1", StringComparison.Ordinal) &&
		    context.Globals["wpdb"].AsObject() is wpdb current && current.GetType() == typeof(wpdb) &&
		    CannotMatch(sql, current.posts.ToString(context)) && query.get("no_found_rows").ToBoolean() &&
		    CanBypassDatabase(current))
			return new PhpArray();

		if (hints.Length is < 2 or > MaxTypes || !Eligible(query, out var db, out var type) ||
		    Array.IndexOf(hints, type) < 0)
			return posts;

		var changed = context.Call("wp_cache_get_last_changed", "posts").ToString(context);
		// Share the first posts probe only. After a write each group reloads on demand.
		var joined = _lastChanged == null && slugs != null && slugs.CanJoin(db.posts.ToString(context)) ? slugs : null;
		var termSalt = _lastChanged == null ? terms?.PrepareJoin(db) : null;
		return IsAbsent(type, changed, () => Probe(db, joined, termSalt != null), joined, termSalt) ? new PhpArray() : posts;
	}

	internal bool IsAbsent(string type, string changed, Func<PhpArray> probe, WpPostSlugBatch joined = null,
		string termSalt = null)
	{
		if (string.IsNullOrEmpty(changed) || hints.Length is < 2 or > MaxTypes || Array.IndexOf(hints, type) < 0)
			return false;

		// Invalidate the whole result on a write. If the read fails, let WordPress
		// handle the original queries without retrying the probe for every type.
		if (changed != _lastChanged)
		{
			_absent.Clear();
			_lastChanged = changed;
			var row = probe();
			var slugOffset = hints.Length + (termSalt == null ? 0 : terms.Count);
			if (row == null || row.Count != slugOffset + (joined?.Count ?? 0)) return false;
			var termIds = termSalt == null ? null : terms.ReadIds(row, hints.Length);
			if (termSalt != null && termIds == null) return false;
			for (var i = 0; i < hints.Length; i++)
			{
				var flag = row[i].ToString(context);
				if (flag is not ("0" or "1"))
				{
					_absent.Clear();
					return false;
				}
				if (flag == "0") _absent.Add(hints[i]);
			}
			if (joined != null && !joined.Seed(row, slugOffset, changed))
				_absent.Clear();
			else if (termIds != null)
				terms.Seed(termIds, termSalt);
		}
		return _absent.Contains(type);
	}

	private PhpArray Probe(wpdb db, WpPostSlugBatch joined, bool includeTerms)
	{
		var sql = new StringBuilder("SELECT ");
		var args = new PhpArray();
		for (var i = 0; i < hints.Length; i++)
		{
			if (i != 0) sql.Append(", ");
			sql.Append("EXISTS (SELECT 1 FROM %i WHERE post_type = %s) AS p").Append(i);
			args.Add(db.posts);
			args.Add(hints[i]);
		}
		if (includeTerms) terms.AppendColumns(sql, args, db);
		joined?.AppendColumns(sql, args, db.posts);
		if (postBatch != null)
		{
			var count = hints.Length + (includeTerms ? terms.Count : 0) + (joined?.Count ?? 0);
			if (postBatch.TryJoin(db, sql, args, count, out var row)) return row;
		}
		var prepared = db.prepare(sql.ToString(), args);
		return prepared.IsFalse ? null : db.get_row(prepared, "ARRAY_N", 0).AsArray();
	}
}
