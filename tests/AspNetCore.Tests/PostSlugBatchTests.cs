using System;
using System.Runtime.CompilerServices;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore.Internal;
using Xunit;
using Lookup = PeachPied.WordPress.AspNetCore.Internal.WpPostSlugBatch.Lookup;

namespace AspNetCore.Tests;

public class PostSlugBatchTests
{
	private const string Query = """
		SELECT site_posts.* FROM site_posts
		WHERE 1=1 AND site_posts.post_type = 'page' AND ((site_posts.post_status = 'publish'))
		AND site_posts.post_name = 'blue-one'
		ORDER BY site_posts.post_date DESC, site_posts.ID ASC LIMIT 0, 1
		""";

	[Fact]
	public void RecognizesOnlyTheCurrentTableAndPublicSingleSlugLookups()
	{
		Assert.True(WpPostSlugBatch.TryParse(Query, "site_posts", out var lookup));
		Assert.Equal(new Lookup("page", "blue-one", "site_posts.post_date DESC, site_posts.ID ASC"), lookup);
		Assert.False(WpPostSlugBatch.TryParse(Query, "other_posts", out _));
		Assert.False(WpPostSlugBatch.TryParse(Query + " FOR UPDATE", "site_posts", out _));
	}

	[Theory]
	[InlineData("publish", "draft")]
	[InlineData("site_posts.*", "site_posts.ID")]
	[InlineData("site_posts.post_date DESC", "RAND()")]
	[InlineData("site_posts.ID ASC", "site_posts.ID ASC, custom_column ASC")]
	[InlineData("LIMIT 0, 1", "LIMIT 1, 1")]
	[InlineData("blue-one", "two words")]
	[InlineData("ORDER BY", "AND site_posts.post_parent = 3 ORDER BY")]
	[InlineData("((site_posts.post_status = 'publish'))", "site_posts.post_name = 'other'")]
	public void LeavesModifiedQueriesToWordPress(string original, string replacement) =>
		Assert.False(WpPostSlugBatch.TryParse(Query.Replace(original, replacement), "site_posts", out _));

	private const string ChildQuery = """
		SELECT site_posts.* FROM site_posts WHERE 1=1 AND site_posts.post_parent = 123
		AND site_posts.post_type = 'page' AND ((site_posts.post_status = 'publish'))
		ORDER BY site_posts.post_title ASC LIMIT 0, 1
		""";

	[Theory]
	[InlineData("123", "0")]
	[InlineData("123", "9223372036854775808")]
	[InlineData("publish", "private")]
	[InlineData("site_posts.*", "site_posts.ID")]
	[InlineData("site_posts.post_title ASC", "RAND()")]
	[InlineData("LIMIT 0, 1", "LIMIT 0, 2")]
	[InlineData("ORDER BY", "AND site_posts.menu_order = 0 ORDER BY")]
	public void RejectsUnsupportedChildLookups(string original, string replacement) =>
		Assert.False(WpPostSlugBatch.TryParse(ChildQuery.Replace(original, replacement), "site_posts", out _));

	[Fact]
	public void ChildProbeDelegatesMultipleMatchesAndKeepsIndependentSlugResults()
	{
		using var context = Context.CreateEmpty();
		Assert.True(WpPostSlugBatch.TryParse(ChildQuery, "site_posts", out var child));
		Assert.False(WpPostSlugBatch.TryParse(ChildQuery, "other_posts", out _));
		Assert.Equal(new Lookup("page", null, "site_posts.post_title ASC", 123), child);
		var slug = new Lookup("page", "one", "site_posts.ID ASC");
		var empty = child with { Parent = 124 };
		var many = child with { Parent = 125 };
		var requested = new System.Collections.Generic.HashSet<Lookup> { child, many };
		var batch = new WpPostSlugBatch(context, requested, [slug, child, empty, many]);
		Assert.False(batch.Seed(new PhpArray { -1, 41, PhpValue.Null, "-1" }, 0, "v1"));
		Assert.True(batch.Seed(new PhpArray { 17, "41", PhpValue.Null, "-1" }, 0, "v1"));
		PhpValue Read(Lookup key) => batch.Resolve(key, "v1", _ => throw new InvalidOperationException());
		Assert.True(Read(many).IsNull);
		Assert.DoesNotContain(many, requested);
		Assert.Contains(child, requested);
		Assert.Equal(41, Read(child).AsArray()[0].ToLong());
		Assert.Empty(Read(empty).AsArray().Values);
		Assert.Equal(17, Read(slug).AsArray()[0].ToLong());
		Assert.Equal(52, batch.Resolve(empty, "v2", _ => new PhpArray { 41, 52, -1 }).AsArray()[0].ToLong());
	}

	[Fact]
	public void MatchesTypeAndOrderingAndInvalidatesBothHitsAndMisses()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("page", "one", "site_posts.ID ASC");
		var second = first with { Slug = "two" };
		var other = first with { Type = "post" };
		var reverse = first with { Order = "site_posts.ID DESC" };
		var batch = new WpPostSlugBatch(context, [], [first, other, second, reverse]);
		var calls = 0;
		PhpArray Load(Lookup[] keys)
		{
			Assert.Equal(new[] { first, second }, keys);
			return ++calls == 1 ? new PhpArray { "41", PhpValue.Null } : new PhpArray { 42, 43 };
		}

		Assert.True(batch.Resolve(other, "v1", Load).IsNull);
		Assert.True(batch.Resolve(reverse, "v1", Load).IsNull);
		Assert.True(batch.Resolve(first with { Slug = "new" }, "v1", Load).IsNull);
		Assert.Equal(41, batch.Resolve(first, "v1", Load).AsArray()[0].ToLong());
		Assert.Empty(batch.Resolve(second, "v1", Load).AsArray().Values);
		Assert.Equal(1, calls);
		Assert.Equal(43, batch.Resolve(second, "v2", Load).AsArray()[0].ToLong());
		Assert.Equal(42, batch.Resolve(first, "v2", Load).AsArray()[0].ToLong());
		Assert.Equal(2, calls);
	}

	[Fact]
	public void FailedOrPartialReadsCannotSupplyEvenTheFirstId()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("page", "one", "site_posts.ID ASC");
		var batch = new WpPostSlugBatch(context, [], [first, first with { Slug = "two" }]);
		Assert.True(batch.Resolve(first, "v1", _ => null).IsNull);
		Assert.True(batch.Resolve(first, "v1", _ => new PhpArray { 41 }).IsNull);
		Assert.True(batch.Resolve(first, "v1", _ => new PhpArray { 41, "invalid" }).IsNull);
		Assert.True(batch.Resolve(first, "v1", _ => null).IsNull);
	}

	[Fact]
	public void CombinedProbeRespectsEachOrderingAndInvalidatesHitsAndMissesTogether()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("page", "one", "site_posts.ID ASC");
		var second = new Lookup("post", "two", "site_posts.post_date DESC, site_posts.ID ASC");
		var batch = new WpPostSlugBatch(context, [], [first, second]);
		var types = new WpEmptyPostTypes(context, [], ["article", "page"], batch);
		Assert.True(batch.CanJoin("site_posts"));
		Assert.False(batch.CanJoin("other_posts"));
		Assert.True(types.IsAbsent("article", "v1", () => new PhpArray { 0, 1, "41", PhpValue.Null }, batch));
		Assert.False(batch.CanJoin("site_posts"));
		PhpValue Read(Lookup key, string salt) => batch.Resolve(key, salt, _ => throw new InvalidOperationException());
		Assert.Equal(41, Read(first, "v1").AsArray()[0].ToLong());
		Assert.Empty(Read(second, "v1").AsArray().Values);
		Assert.True(Read(first with { Order = second.Order }, "v1").IsNull);
		Assert.True(Read(first, "v2").IsNull);
		Assert.True(Read(second, "v2").IsNull);
		Assert.False(types.IsAbsent("article", "v2", () => new PhpArray { 1, 1 }));
	}

	[Theory]
	[InlineData("site_posts.ID ASC, other_posts.ID ASC")]
	[InlineData("site_posts.ID DESC LIMIT 10")]
	[InlineData("site_posts.ID ASC, RAND()")]
	public void RejectsUnrecognizedOrderingBeforeJoining(string order)
	{
		using var context = Context.CreateEmpty();
		var batch = new WpPostSlugBatch(context, [], [new Lookup("page", "one", order)]);
		Assert.False(batch.CanJoin("site_posts"));
	}

	[Fact]
	public void MalformedCombinedRowsCannotSupplyPartialResults()
	{
		using var context = Context.CreateEmpty();
		var first = new Lookup("page", "one", "site_posts.ID ASC");
		var second = first with { Type = "post" };
		foreach (var row in new PhpArray[] { null, new() { 0, 1, 41 }, new() { 0, 1, 41, "bad" },
			         new() { 0, "bad", 41, 42 }, new() { 0, 1, 41, 42, 43 } })
		{
			var batch = new WpPostSlugBatch(context, [], [first, second]);
			var types = new WpEmptyPostTypes(context, [], ["article", "page"], batch);
			Assert.False(types.IsAbsent("article", "v1", () => row, batch));
			Assert.True(batch.Resolve(first, "v1", _ => throw new InvalidOperationException()).IsNull);
		}
	}

	[Theory]
	[InlineData(Query)]
	[InlineData(ChildQuery)]
	public void CompiledWordPressRechecksEligibilityAndSaltBeforeUsingASingleSeededLookup(string sql)
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		foreach (var script in new[] { "user", "pluggable" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.posts = "site_posts";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		var query = new WP_Query(context);
		query.request = sql;
		query.set("no_found_rows", true);
		query.set("cache_results", true);
		Assert.True(WpPostSlugBatch.TryParse(sql, "site_posts", out var lookup));
		var batch = new WpPostSlugBatch(context, [], [lookup]);
		var types = new WpEmptyPostTypes(context, [], ["article", "page"], batch);
		context.Call("wp_cache_set", "last_changed", "v1", "posts");
		Assert.True(types.IsAbsent("article", "v1", () => new PhpArray { 0, 1, 41 }, batch));
		batch.Register(app);
		PhpValue Read(PhpValue prior = default) =>
			context.Call("apply_filters", "posts_pre_query", prior, PhpValue.FromClass(query));

		Assert.Equal(7, Read(new PhpArray { 7 }).AsArray()[0].ToLong());
		Assert.Equal(41, Read().AsArray()[0].ToLong());
		user.ID = 1;
		Assert.True(Read().IsNull);
		user.ID = 0;
		context.Call("wp_using_ext_object_cache", true);
		Assert.True(Read().IsNull);
		context.Call("wp_using_ext_object_cache", false);
		Assert.Equal(41, Read().AsArray()[0].ToLong());
		context.Call("wp_cache_set", "last_changed", "v2", "posts");
		Assert.True(Read().IsNull);
	}

	[Theory]
	[InlineData("all")]
	[InlineData("posts_request_ids")]
	[InlineData("split_the_query")]
	[InlineData("query")]
	public void RespectsFiltersAddedMidRequest(string hook)
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		Assert.True(WpPostPriming.AllowsBatch(context, db));
		app.AddFilter(hook, new Func<PhpValue, PhpValue>(value => value));
		Assert.False(WpPostPriming.AllowsBatch(context, db));
	}
}
