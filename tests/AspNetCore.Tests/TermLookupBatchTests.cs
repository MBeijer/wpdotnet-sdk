using System;
using System.Runtime.CompilerServices;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore.Internal;
using Xunit;
using Lookup = PeachPied.WordPress.AspNetCore.Internal.WpTermLookupBatch.Lookup;

namespace AspNetCore.Tests;

public class TermLookupBatchTests
{
	private const string Query = """
		SELECT  t.term_id
			FROM site_terms AS t  INNER JOIN site_term_taxonomy AS tt ON t.term_id = tt.term_id
			WHERE tt.taxonomy IN ('topic') AND t.slug IN ('example')
			LIMIT 1
		""";

	[Theory]
	[InlineData("slug IN ('example')", "slug", "example")]
	[InlineData("name IN ('Example Title')", "name", "Example Title")]
	[InlineData("term_id IN ( 123 )", "term_id", "123")]
	public void MatchesOnlySinglePredicatesOnCurrentTables(string condition, string field, string value)
	{
		var sql = Query.Replace("slug IN ('example')", condition);
		Assert.True(Parse(sql, out var lookup));
		Assert.Equal(new Lookup("topic", field, value), lookup);
		Assert.True(Parse(sql.Replace("LIMIT 1", ""), out var unlimited));
		Assert.Equal(lookup, unlimited);
	}

	[Theory]
	[InlineData("site_terms", "other_terms")]
	[InlineData("site_term_taxonomy", "other_term_taxonomy")]
	[InlineData("WHERE", "WHERE 1=1 OR")]
	[InlineData("'topic'", "'topic', 'tag'")]
	[InlineData("'example'", "'one','two'")]
	[InlineData("slug IN ('example')", "term_id IN ( 9999999999999999999 )")]
	[InlineData("LIMIT 1", "ORDER BY t.name LIMIT 1")]
	[InlineData("LIMIT 1", "LIMIT 2")]
	[InlineData("LIMIT 1", "LIMIT 1 FOR UPDATE")]
	public void LeavesModifiedQueriesToCore(string before, string after) =>
		Assert.False(Parse(Query.Replace(before, after), out _));

	private static bool Parse(string sql, out Lookup lookup) =>
		WpTermLookupBatch.TryParse(sql, "site_terms", "site_term_taxonomy", out lookup);

	private const string ListQuery = "SELECT t.term_id FROM site_terms AS t INNER JOIN site_term_taxonomy AS tt " +
		"ON t.term_id = tt.term_id WHERE tt.taxonomy IN ('topic') ORDER BY t.name ASC";

	[Fact]
	public void ListsRequireACompleteUnpaginatedTaxonomyAndPlainSort()
	{
		Assert.True(Parse(ListQuery, out var lookup));
		Assert.Equal(new Lookup("topic", "name", "", "ASC"), lookup);
		Assert.True(Parse(ListQuery.Replace("name ASC", "slug DESC"), out var descending));
		Assert.Equal(new Lookup("topic", "slug", "", "DESC"), descending);
		Assert.False(Parse(ListQuery + " LIMIT 1", out _));
		Assert.False(Parse(ListQuery + ", t.term_id", out _));
		Assert.False(Parse(ListQuery.Replace("ORDER BY", "AND tt.count > 0 ORDER BY"), out _));
		Assert.False(Parse(ListQuery.Replace("'topic'", "'topic', 'tag'"), out _));
		Assert.False(Parse(ListQuery.Replace("site_terms", "other_terms"), out _));
		var args = new PhpArray { ["fields"] = "all", ["cache_results"] = true, ["update_term_meta_cache"] = true };
		Assert.True(WpTermLookupBatch.Eligible(args, list: true));
		foreach (var flag in new[] { "hide_empty", "hierarchical", "child_of", "childless", "pad_counts", "number", "offset" })
		{
			args[flag] = 1;
			Assert.False(WpTermLookupBatch.Eligible(args, list: true));
			args[flag] = 0;
		}
		args["hierarchical"] = args["hide_empty"] = true;
		Assert.True(WpTermLookupBatch.Eligible(args, list: true));
		args["number"] = 1;
		Assert.False(WpTermLookupBatch.Eligible(args, list: true));
	}

	[Theory]
	[InlineData("-")]
	[InlineData("2:101,2")]
	[InlineData("2:101,")]
	[InlineData("1:101,2,")]
	[InlineData("1:0,")]
	[InlineData("1:9223372036854775808,")]
	[InlineData("33:")]
	public void AmbiguousOrTruncatedListsCannotSupplyPartialResults(string text)
	{
		var result = WpTermLookupBatch.ParseList(text);
		Assert.Null(result.List);
		Assert.Equal(-1, result.Id);
	}

	private static (WP_User User, wpdb Db, WP_Term_Query Query) SetUpList(Context context)
	{
		foreach (var script in new[] { "class-wp-term", "user", "pluggable", "class-wp-metadata-lazyloader" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.terms = "site_terms";
		db.term_taxonomy = "site_term_taxonomy";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		var query = (WP_Term_Query)RuntimeHelpers.GetUninitializedObject(typeof(WP_Term_Query));
		query.query_vars = new PhpArray { ["fields"] = "all", ["cache_results"] = true, ["update_term_meta_cache"] = true };
		query.request = ListQuery;
		return (user, db, query);
	}

	[Fact]
	public void HiddenBranchesUseFilteredDescendantCountsAndPreserveMetadataKeys()
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		var (_, db, query) = SetUpList(context);
		var args = query.query_vars.AsArray();
		args["hierarchical"] = args["hide_empty"] = true;
		context.Globals["wp_taxonomies"] = new PhpArray
		{
			["topic"] = PhpValue.FromClass(new PhpArray { ["hierarchical"] = true }.ToObject())
		};
		var children = new PhpArray { [41] = new PhpArray { 12 }, [12] = new PhpArray { 10 } };
		context.Call("wp_cache_set", "alloptions", new PhpArray { ["topic_children"] = children }, "options");
		foreach (var id in new[] { 41, 9, 12, 10 })
		{
			var item = new PhpArray { ["term_id"] = id, ["taxonomy"] = "topic", ["filter"] = "raw", ["count"] = 0 }.ToObject();
			context.Call("wp_cache_set", id, PhpValue.FromClass(item), "terms");
		}
		Assert.True(Parse(ListQuery, out var lookup));
		var batch = new WpTermLookupBatch(context, [], [lookup]);
		batch.Register(app);
		var salt = batch.PrepareJoin(db);
		var posts = new WpEmptyPostTypes(context, [], ["article", "page"], terms: batch);
		Assert.True(posts.IsAbsent("article", "p1", () => new PhpArray { 0, 1, "4:41,9,12,10," }, termSalt: salt));
		var populated = true;
		app.AddFilter("get_term", new Func<WP_Term, WP_Term>(term =>
		{
			if (term.term_id.ToLong() == 10) term.count = populated ? 1 : 0;
			return term;
		}));
		PhpArray queued = null;
		app.AddFilter("metadata_lazyloader_queued_objects", new Action<PhpArray, string>((ids, type) =>
		{
			if (type == "term") queued = ids;
		}), 10, 2);
		PhpArray Read() => context.Call("apply_filters", "terms_pre_query", PhpValue.Null, PhpValue.FromClass(query)).AsArray();
		var list = Read();
		Assert.Equal(3, list.Count);
		Assert.False(list.ContainsKey(1));
		Assert.False(queued.ContainsKey(1));
		foreach (var (key, id) in new[] { (0, 41), (2, 12), (3, 10) })
		{
			Assert.Equal(id, Assert.IsType<WP_Term>(list[key].AsObject()).term_id.ToLong());
			Assert.Equal(id, queued[key].ToLong());
		}
		populated = false;
		Assert.Empty(Read().Values);
	}

	[Theory]
	[InlineData("2:41,9,", true)]
	[InlineData("-", false)]
	[InlineData("2:41,9", false)]
	public void JoinedListsPreserveOrderAndUseLiveTermFilters(string column, bool complete)
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		var (user, db, query) = SetUpList(context);
		foreach (var id in new[] { 9, 41 })
		{
			var item = new PhpArray { ["term_id"] = id, ["taxonomy"] = "topic", ["filter"] = "raw" }.ToObject();
			context.Call("wp_cache_set", id, PhpValue.FromClass(item), "terms");
		}
		Assert.True(Parse(ListQuery, out var lookup));
		var requested = new System.Collections.Generic.HashSet<Lookup>();
		var batch = new WpTermLookupBatch(context, requested, [lookup]);
		batch.Register(app);
		var salt = batch.PrepareJoin(db);
		var posts = new WpEmptyPostTypes(context, [], ["article", "page"], terms: batch);
		Assert.True(posts.IsAbsent("article", "p1", () => new PhpArray { 0, 1, column }, termSalt: salt));
		int calls = 0;
		app.AddFilter("get_term", new Func<WP_Term, WP_Term>(term =>
		{
			term.name = "filtered" + ++calls;
			return term;
		}));
		PhpArray queued = null;
		app.AddFilter("metadata_lazyloader_queued_objects", new Action<PhpArray, string>((ids, type) =>
		{
			if (type == "term") queued = ids;
		}), 10, 2);
		PhpValue Read() => context.Call("apply_filters", "terms_pre_query", PhpValue.Null, PhpValue.FromClass(query));
		if (!complete)
		{
			Assert.True(Read().IsNull);
			Assert.Empty(requested);
			Assert.Equal(0, calls);
			return;
		}
		var list = Read().AsArray();
		Assert.Contains(lookup, requested);
		Assert.Equal(41, Assert.IsType<WP_Term>(list[0].AsObject()).term_id.ToLong());
		Assert.Equal(9, Assert.IsType<WP_Term>(list[1].AsObject()).term_id.ToLong());
		Assert.Equal(41, queued[0].ToLong());
		Assert.Equal(9, queued[1].ToLong());
		Assert.Equal("filtered3", Assert.IsType<WP_Term>(Read().AsArray()[0].AsObject()).name.ToString());
		user.ID = 1;
		Assert.True(Read().IsNull);
		user.ID = 0;
		context.Call("wp_cache_set", "last_changed", "new", "terms");
		Assert.True(Read().IsNull);
		Assert.Empty(WpTermLookupBatch.ParseList("0:").List);
	}

	[Fact]
	public void BatchesOnlyFullObjectsWithoutHierarchyOrMetadataProcessing()
	{
		var args = Arguments();
		Assert.True(WpTermLookupBatch.Eligible(args));
		foreach (var flag in new[] { "hide_empty", "hierarchical", "child_of", "childless", "pad_counts", "update_term_meta_cache" })
		{
			args[flag] = true;
			Assert.False(WpTermLookupBatch.Eligible(args));
			args[flag] = false;
		}
		args["cache_results"] = false;
		Assert.False(WpTermLookupBatch.Eligible(args));
		args["cache_results"] = true;
		args["fields"] = "ids";
		Assert.False(WpTermLookupBatch.Eligible(args));
	}

	private static PhpArray Arguments() => new() { ["get"] = "all", ["fields"] = "all", ["cache_results"] = true };

	[Fact]
	public void FreshnessAndAmbiguityAreDecidedPerRequestAndTermGeneration()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("topic", "slug", "example");
		var second = new Lookup("topic", "name", "Other");
		var last = new Lookup("other", "term_id", "9");
		var batch = new WpTermLookupBatch(context, [], [first, second, last]);
		var reads = 0;
		PhpArray Load() => ++reads == 1 ? new PhpArray { "41", "-1", "0" } : new PhpArray { 42, 43, 9 };
		Assert.Equal(-1, batch.Resolve(first with { Taxonomy = "unknown" }, "v1", Load).Id);
		Assert.Equal(-1, batch.Resolve(first, "", Load).Id);
		Assert.Equal(0, reads);
		Assert.Equal(41, batch.Resolve(first, "v1", Load).Id);
		Assert.Equal(-1, batch.Resolve(second, "v1", Load).Id);
		Assert.Equal(0, batch.Resolve(last, "v1", Load).Id);
		Assert.Equal(1, reads);
		Assert.Equal(9, batch.Resolve(last, "v2", Load).Id);
		Assert.Equal(42, batch.Resolve(first, "v2", Load).Id);
		Assert.Equal(43, batch.Resolve(second, "v2", Load).Id);
		Assert.Equal(2, reads);
	}

	[Fact]
	public void CombinedProbeUsesIndependentPostAndTermGenerations()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("topic", "slug", "example");
		var missing = first with { Value = "missing" };
		var ambiguous = new Lookup("tag", "name", "Repeated");
		var terms = new WpTermLookupBatch(context, [], [first, missing, ambiguous]);
		var slug = new WpPostSlugBatch.Lookup("page", "one", "site_posts.ID ASC");
		var slugs = new WpPostSlugBatch(context, [], [slug]);
		var posts = new WpEmptyPostTypes(context, [], ["article", "page"], slugs, terms);
		Assert.True(posts.IsAbsent("article", "p1", () => new PhpArray { 0, 1, "41", 0, -1, 55 }, slugs, "t1"));
		PhpArray Unexpected() => throw new InvalidOperationException();
		Assert.Equal(55, slugs.Resolve(slug, "p1", _ => Unexpected()).AsArray()[0].ToLong());
		Assert.Equal(41, terms.Resolve(first, "t1", Unexpected).Id);
		Assert.Equal(0, terms.Resolve(missing, "t1", Unexpected).Id);
		Assert.Equal(-1, terms.Resolve(ambiguous, "t1", Unexpected).Id);
		Assert.False(posts.IsAbsent("article", "p2", () => new PhpArray { 1, 1 }));
		Assert.Equal(41, terms.Resolve(first, "t1", Unexpected).Id);
		Assert.Equal(42, terms.Resolve(missing, "t2", () => new PhpArray { 0, 42, 43 }).Id);
		Assert.Equal(0, terms.Resolve(first, "t2", Unexpected).Id);
		Assert.False(posts.IsAbsent("article", "p2", Unexpected));
	}

	[Fact]
	public void InvalidJoinedColumnsDiscardAllThreeGroups()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("topic", "slug", "example");
		var slug = new WpPostSlugBatch.Lookup("page", "one", "site_posts.ID ASC");
		foreach (var row in new PhpArray[] { new() { 0, 1, 41 }, new() { 0, 1, 41, 55, 56 },
			         new() { 0, "bad", 41, 55 }, new() { 0, 1, -2, 55 }, new() { 0, 1, 41, "bad" } })
		{
			var terms = new WpTermLookupBatch(context, [], [first]);
			var slugs = new WpPostSlugBatch(context, [], [slug]);
			var posts = new WpEmptyPostTypes(context, [], ["article", "page"], slugs, terms);
			Assert.False(posts.IsAbsent("article", "p1", () => row, slugs, "t1"));
			Assert.Equal(-1, terms.Resolve(first, "t1", () => throw new InvalidOperationException()).Id);
			Assert.True(slugs.Resolve(slug, "p1", _ => throw new InvalidOperationException()).IsNull);
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CoreStillFiltersEachTermAndKeepsControlWhenTheRequestChanges(bool joined)
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		foreach (var script in new[] { "class-wp-term", "user", "pluggable" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);

		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.terms = "site_terms";
		db.term_taxonomy = "site_term_taxonomy";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		var query = (WP_Term_Query)RuntimeHelpers.GetUninitializedObject(typeof(WP_Term_Query));
		query.query_vars = Arguments();
		query.request = Query;
		var item = new PhpArray { ["term_id"] = 41, ["taxonomy"] = "topic", ["filter"] = "raw" }.ToObject();
		context.Call("wp_cache_set", 41, PhpValue.FromClass(item), "terms");
		var first = new Lookup("topic", "slug", "example");
		var batch = new WpTermLookupBatch(context, [], joined ? [first] : [first, first with { Value = "another" }]);
		batch.Register(app);
		var salt = context.Call("wp_cache_get_last_changed", "terms").ToString(context);
		if (joined)
		{
			var posts = new WpEmptyPostTypes(context, [], ["article", "page"], terms: batch);
			Assert.Equal(salt, batch.PrepareJoin(db));
			Assert.True(posts.IsAbsent("article", "p1", () => new PhpArray { 0, 1, 41 }, termSalt: salt));
			Assert.Null(batch.PrepareJoin(db));
		}
		else
			Assert.Equal(41, batch.Resolve(first, salt, () => new PhpArray { 41, 0 }).Id);
		int calls = 0;
		app.AddFilter("get_term", new Func<WP_Term, WP_Term>(term =>
		{
			term.name = "result" + ++calls;
			return term;
		}), 10, 1);
		PhpValue Read(PhpValue prior = default) =>
			context.Call("apply_filters", "terms_pre_query", prior, PhpValue.FromClass(query));

		Assert.Equal("result1", Assert.IsType<WP_Term>(Read().AsArray()[0].AsObject()).name.ToString());
		Assert.Equal("result2", Assert.IsType<WP_Term>(Read().AsArray()[0].AsObject()).name.ToString());
		Assert.Equal(99, Read(new PhpArray { 99 }).AsArray()[0].ToLong());
		user.ID = 1;
		Assert.True(Read().IsNull);
		user.ID = 0;
		context.Call("wp_using_ext_object_cache", true);
		Assert.True(Read().IsNull);
		context.Call("wp_using_ext_object_cache", false);
		if (joined)
		{
			db.terms = "other_terms";
			query.request = Query.Replace("site_terms", "other_terms");
			Assert.True(Read().IsNull);
			db.terms = "site_terms";
			query.request = Query;
			context.Call("wp_cache_set", "last_changed", "changed", "terms");
			Assert.True(Read().IsNull);
		}
		app.AddFilter("query", new Func<PhpValue, PhpValue>(value => value));
		Assert.True(Read().IsNull);
		Assert.Equal(2, calls);
	}

	[Fact]
	public void IncompleteOrMalformedResultsNeverSupplyAnId()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("topic", "slug", "example");
		var second = first with { Value = "another" };
		var batch = new WpTermLookupBatch(context, [], [first, second]);
		Assert.Equal(-1, batch.Resolve(first, "v1", () => null).Id);
		Assert.Equal(-1, batch.Resolve(second, "v1", () => throw new Exception("Retried failed batch")).Id);
		Assert.Equal(-1, batch.Resolve(first, "v2", () => new PhpArray { 42 }).Id);
		Assert.Equal(-1, batch.Resolve(first, "v3", () => new PhpArray { 42, "bad" }).Id);
		Assert.Equal(-1, batch.Resolve(first, "v4", () => new PhpArray { 42, -2 }).Id);
		Assert.Equal(-1, batch.Resolve(first, "v5", () => new PhpArray { 42, PhpValue.Null }).Id);
	}
}
