using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore.Internal;
using Xunit;

namespace AspNetCore.Tests;

public class EmptyPostTypeTests
{
	private const string Sql = """
		SELECT demo_posts.* FROM demo_posts
		WHERE 1=1 AND demo_posts.post_type = 'catalog-item'
		AND ((demo_posts.post_status = 'publish' OR demo_posts.post_status = 'draft'))
		ORDER BY demo_posts.post_date DESC, demo_posts.ID ASC
		""";

	[Fact]
	public void RequiresOneTypeOnTheCurrentPostsTable()
	{
		Assert.Equal("catalog-item", WpEmptyPostTypes.GetTypeName(Sql, "demo_posts"));
		Assert.Null(WpEmptyPostTypes.GetTypeName(Sql, "other_posts"));
		Assert.Null(WpEmptyPostTypes.GetTypeName(Sql + " LIMIT 1", "demo_posts"));
		Assert.Null(WpEmptyPostTypes.GetTypeName(Sql.Replace("demo_posts.*", "COUNT(*)"), "demo_posts"));
		Assert.Null(WpEmptyPostTypes.GetTypeName(Sql.Replace("AND ((", "OR (("), "demo_posts"));
		Assert.Null(WpEmptyPostTypes.GetTypeName(Sql.Replace("demo_posts.ID", "other_table.ID"), "demo_posts"));
	}

	[Fact]
	public void ProbesOnceUntilPostInvalidationAndNeverSharesResultsBetweenRequests()
	{
		using var context = Context.CreateEmpty();
		string[] hints = ["page", "post"];
		var batch = new WpEmptyPostTypes(context, [], hints);
		var calls = 0;
		PhpArray Probe() => ++calls == 1 ? new PhpArray { "0", "1" } : new PhpArray { 1, 0 };
		Assert.False(batch.IsAbsent("other", "a", Probe));
		Assert.False(batch.IsAbsent("page", "", Probe));
		Assert.Equal(0, calls);
		Assert.True(batch.IsAbsent("page", "a", Probe));
		Assert.False(batch.IsAbsent("post", "a", Probe));
		Assert.Equal(1, calls);
		Assert.False(batch.IsAbsent("page", "b", Probe));
		Assert.True(batch.IsAbsent("post", "b", Probe));
		Assert.Equal(2, calls);
		var next = new WpEmptyPostTypes(context, [], hints);
		Assert.False(next.IsAbsent("post", "b", () => new PhpArray { 1, 1 }));
	}

	[Fact]
	public void MalformedResultsAndFailuresFallBackForEveryType()
	{
		using var context = Context.CreateEmpty();
		foreach (var invalid in new PhpArray[] { null, new() { 0 }, new() { 0, "bad" }, new() { 0, PhpValue.Null } })
		{
			var batch = new WpEmptyPostTypes(context, [], ["page", "post"]);
			Assert.False(batch.IsAbsent("page", "a", () => invalid));
			Assert.False(batch.IsAbsent("post", "a", () => throw new InvalidOperationException()));
		}
	}

	[Fact]
	public void CompiledWordPressHonoursEarlierResultsAndStopsBatchingForCustomFilters()
	{
		using var context = Context.CreateConsole(string.Empty);
		var app = SharedObjectCacheTests.CreateBridge(context);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.posts = "demo_posts";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		var query = new WP_Query(context);
		query.request = Sql;
		query.set("cache_results", true);
		query.set("no_found_rows", true);
		query.set("posts_per_page", -1);
		var requested = new HashSet<string>();
		var batch = new WpEmptyPostTypes(context, requested, ["catalog-item", "page"]);
		batch.Register(app);
		context.Call("wp_cache_set", "last_changed", "v1", "posts");
		Assert.True(batch.IsAbsent("catalog-item", "v1", () => new PhpArray { 0, 1 }));
		PhpValue Filter(string hook, PhpValue value) =>
			context.Call("apply_filters", hook, value, PhpValue.FromClass(query));

		Assert.Equal(7, Filter("posts_pre_query", new PhpArray { 7 }).AsArray()[0].ToLong());
		var empty = Filter("posts_pre_query", PhpValue.Null);
		Assert.Empty(empty.AsArray().Values);
		Filter("posts_results", empty);
		Assert.Contains("catalog-item", requested);
		user.ID = 4;
		Assert.True(Filter("posts_pre_query", PhpValue.Null).IsNull);
		user.ID = 0;
		app.AddFilter("query", new Func<PhpValue, PhpValue>(value => value));
		Assert.True(Filter("posts_pre_query", PhpValue.Null).IsNull);
	}
}
