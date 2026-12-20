using System;
using System.Runtime.CompilerServices;
using System.Text;
using NSubstitute;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public class PostBatchTests
{
	[Fact]
	public void OnlyUnchangedPublicRowsSatisfyAnExactIdQuery()
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		foreach (var script in new[] { "post", "user", "pluggable" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.posts = "site_posts";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		Assert.True(bridge.UseSharedObjectCache(Substitute.For<IWpAppCache>()));
		var cache = Assert.IsType<WpObjectCache>(context.Globals["wp_object_cache"].AsObject());
		var batch = new WpPostBatch(context, cache, [7, 8, 9]);
		static PhpValue Post(long id, string status = "publish", string password = "", string title = "title") =>
			PhpValue.FromClass(new PhpArray
			{
				["ID"] = id, ["post_status"] = status, ["post_password"] = password,
				["post_type"] = "article", ["post_title"] = title
			}.ToObject());
		var posts = new PhpArray { Post(7), Post(8, "draft"), Post(9, password: "protected") };
		context.Call("wp_cache_set", "last_changed", "v1", "posts");
		context.Call("update_post_cache", PhpValue.Create(PhpAlias.Create(posts)));
		batch.Seed("site_posts", posts);
		batch.Register(bridge);
		const string sql = "SELECT site_posts.* FROM site_posts WHERE 1=1 AND site_posts.ID = 7 " +
			"AND site_posts.post_type = 'article' ORDER BY site_posts.post_date DESC";
		var query = new WP_Query(context);
		query.set("cache_results", true);
		PhpValue Read(string request = sql, PhpValue prior = default)
		{
			query.request = request;
			query.found_posts = 23;
			return context.Call("apply_filters", "posts_pre_query", prior, PhpValue.FromClass(query));
		}

		Assert.Equal(7, Read().AsArray()[0].ToArray()["ID"].ToLong());
		Assert.Equal(1, query.found_posts.ToLong());
		Assert.Equal(42, Read(prior: new PhpArray { 42 }).AsArray()[0].ToLong());
		foreach (var modified in new[]
		{
			sql.Replace("= 7", "= 8"), sql.Replace("= 7", "= 9"), sql.Replace("= 7", "= 11"),
			sql.Replace("article", "page"), sql.Replace("site_posts", "other_posts"),
			sql.Replace(".*", ".ID"), sql.Replace("ORDER BY", "AND post_parent = 0 ORDER BY"),
			sql + " LIMIT 1", sql + " FOR UPDATE"
		})
		{
			Assert.True(Read(modified).IsNull);
			Assert.Equal(23, query.found_posts.ToLong());
		}
		user.ID = 1;
		Assert.True(Read().IsNull);
		user.ID = 0;
		context.Call("wp_using_ext_object_cache", true);
		Assert.True(Read().IsNull);
		context.Call("wp_using_ext_object_cache", false);
		bridge.AddFilter("found_posts", new Func<long, long>(n => n + 1));
		Assert.True(Read().IsNull);
		query.set("no_found_rows", true);
		Assert.Single(Read().AsArray().Values);
		Assert.Equal(23, query.found_posts.ToLong());
		context.Call("wp_cache_set", "last_changed", "v2", "posts");
		Assert.True(Read().IsNull);
		context.Call("wp_cache_set", "last_changed", "v1", "posts");
		context.Call("wp_cache_delete", 7, "posts");
		Assert.True(Read().IsNull);
		var changed = new PhpArray { Post(7, title: "changed") };
		context.Call("update_post_cache", PhpValue.Create(PhpAlias.Create(changed)));
		Assert.True(Read().IsNull);
	}

	[Fact]
	public void AlreadyCachedPostsDoNotExpandTheQueryOrTriggerAnotherPrime()
	{
		using var context = Context.CreateConsole(string.Empty);
		SharedObjectCacheTests.CreateBridge(context);
		context.Include("", "wp-includes/post.php", once: true, throwOnError: true);
		var native = (WP_Object_Cache)context.Globals["wp_object_cache"].AsObject();
		var cache = new WpObjectCache(context, native, Substitute.For<IWpAppCache>());
		context.Globals["wp_object_cache"] = PhpValue.FromClass(cache);
		context.Call("wp_cache_set", 7, "first", "posts");
		context.Call("wp_cache_set", 8, "second", "posts");
		var batch = new WpPostBatch(context, cache, [7, 8]);
		var args = new PhpArray();
		var sql = new StringBuilder("SELECT 1");
		var before = cache.cache_hits.ToLong();
		Assert.False(batch.TryJoin(null, sql, args, 1, out _));
		Assert.Equal(before, cache.cache_hits.ToLong());
		batch.Observe();
		Assert.False(batch.TryJoin(null, sql, args, 1, out _));
		Assert.Null(cache.ObserveObjectRead);
		Assert.Equal("SELECT 1", sql.ToString());
		Assert.Empty(args.Values);
		batch.Prime();
		Assert.Equal(before + 2, cache.cache_hits.ToLong());
	}

	[Fact]
	public void CoreReceivesOnlyPostFieldsAndOwnsInvalidation()
	{
		using var context = Context.CreateConsole(string.Empty);
		SharedObjectCacheTests.CreateBridge(context);
		context.Include("", "wp-includes/post.php", once: true, throwOnError: true);
		var rows = new PhpArray { Row(7, "first"), Row(8, "second") };
		Assert.True(WpPostBatch.Split(rows, 6, 3, false, out var checks, out var posts, out _));
		Assert.Equal(6, rows[0].ToArray().Count);
		Assert.Equal(3, checks.Count);
		Assert.Equal("0", checks[0].String);
		Assert.Equal("81", checks[1].String);
		Assert.True(checks[2].IsNull);
		Assert.Equal(2, posts.Count);
		context.Call("update_post_cache", PhpValue.Create(PhpAlias.Create(posts)));
		var first = context.Call("wp_cache_get", 7, "posts").ToArray();
		Assert.Equal(3, first.Count);
		Assert.Equal(7L, first["ID"].ToLong());
		Assert.Equal("first", first["post_title"].String);
		Assert.Equal("raw", first["filter"].String);
		context.Call("wp_cache_delete", 7, "posts");
		Assert.True(context.Call("wp_cache_get", 7, "posts").IsFalse);
		Assert.Equal("second", context.Call("wp_cache_get", 8, "posts").ToArray()["post_title"].String);
	}

	[Fact]
	public void CombinedRowsKeepCoreObjectsSeparateAndRespectSubsequentEviction()
	{
		using var context = Context.CreateConsole(string.Empty);
		SharedObjectCacheTests.CreateBridge(context);
		var rows = new PhpArray { Combined(true, 7), Combined(false, 7), Combined(true, 8) };
		Assert.True(WpPostBatch.Split(rows, 10, 3, true, out var checks, out var posts, out var terms));
		Assert.Equal(3, checks.Count);
		Assert.Single(posts.Values);
		Assert.Equal(2, terms.Count);
		var post = posts[0].ToArray();
		Assert.Equal(2, post.Count);
		Assert.Equal("title", post["post_title"].String);
		Assert.Equal(9, rows[0].ToArray().Count);

		context.Call("update_term_cache", terms);
		var term = context.Call("wp_cache_get", 7, "terms").ToArray();
		Assert.Equal(3, term.Count);
		Assert.Equal("name", term["name"].String);
		Assert.Equal(107L, term["term_taxonomy_id"].ToLong());
		context.Call("wp_cache_delete", 7, "terms");
		var missing = context.Call("_get_non_cached_ids", new PhpArray { (PhpValue)7, (PhpValue)8 }, "terms").AsArray();
		Assert.Single(missing.Values);
		Assert.Equal(7L, missing[0].ToLong());
	}

	[Fact]
	public void EmptySidesKeepChecksWithoutCreatingPhantomObjects()
	{
		var rows = new PhpArray { Combined(false, null), Combined(true, null) };
		Assert.True(WpPostBatch.Split(rows, 10, 3, true, out var checks, out var posts, out var terms));
		Assert.Equal("81", checks[1].String);
		Assert.Empty(posts.Values);
		Assert.Empty(terms.Values);
	}

	[Fact]
	public void IncompleteOrAmbiguousBatchesLeaveBothCachesToCore()
	{
		var mixed = Combined(true, 7).ToArray();
		mixed["ID"] = 42;
		var collision = Combined(false, 7).ToArray();
		collision.Remove("post_title");
		foreach (var rows in new PhpArray[]
		{
			new() { Combined(false, 7) },
			new() { Combined(true, 7) },
			new() { Combined(false, 7), Combined(true, 9), Combined(true, 9) },
			new() { Combined(false, 7), PhpValue.FromClass(mixed.ToObject()) },
			new() { Combined(true, 7), PhpValue.FromClass(collision.ToObject()) }
		})
		{
			Assert.False(WpPostBatch.Split(rows, 10, 3, true, out var checks, out var posts, out var terms));
			Assert.Null(checks);
			Assert.Null(posts);
			Assert.Null(terms);
		}
	}

	private static PhpValue Combined(bool term, long? id) => PhpValue.FromClass(new PhpArray
	{
		["p0"] = "0", ["t0"] = "81", ["slug0"] = PhpValue.Null,
		["ID"] = !term && id.HasValue ? id.Value : PhpValue.Null,
		["post_title"] = !term && id.HasValue ? "title" : PhpValue.Null,
		["wp_batch_term"] = term ? "1" : "0",
		["term_id"] = term && id.HasValue ? id.Value : PhpValue.Null,
		["name"] = term && id.HasValue ? "name" : PhpValue.Null,
		["term_taxonomy_id"] = term && id.HasValue ? 100 + id.Value : PhpValue.Null
	}.ToObject());

	[Fact]
	public void DeletedPostsLeaveOneProbeAndNoCacheEntries()
	{
		var rows = new PhpArray { Row(PhpValue.Null, PhpValue.Null) };
		Assert.True(WpPostBatch.Split(rows, 6, 3, false, out var checks, out var posts, out _));
		Assert.Equal(3, checks.Count);
		Assert.Empty(posts.Values);
	}

	[Fact]
	public void FailedQueriesAndIncompleteRowsNeverReturnPartialPosts()
	{
		var collision = Row(1, "first").ToArray();
		collision.Remove("post_title");
		var missingId = Row(2, "second").ToArray();
		missingId.Remove("ID");
		missingId["another"] = "value";
		foreach (var rows in new PhpArray[]
		{
			null, new(), new() { Row(1, "first"), PhpValue.FromClass(collision.ToObject()) },
			new() { PhpValue.FromClass(missingId.ToObject()) }, new() { Row(1, "first"), Row(PhpValue.Null, PhpValue.Null) }
		})
		{
			Assert.False(WpPostBatch.Split(rows, 6, 3, false, out var checks, out var posts, out _));
			Assert.Null(posts);
			Assert.Null(checks);
		}
	}

	private static PhpValue Row(PhpValue id, PhpValue title) => PhpValue.FromClass(new PhpArray
	{
		["p0"] = "0", ["t0"] = "81", ["slug0"] = PhpValue.Null,
		["ID"] = id, ["post_title"] = title, ["filter"] = id.IsNull ? PhpValue.Null : "raw"
	}.ToObject());
}
