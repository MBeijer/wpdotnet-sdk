using System.Text;
using NSubstitute;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public class PostBatchTests
{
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
		Assert.True(WpPostBatch.Split(rows, 6, 3, out var checks, out var posts));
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
	public void DeletedPostsLeaveOneProbeAndNoCacheEntries()
	{
		var rows = new PhpArray { Row(PhpValue.Null, PhpValue.Null) };
		Assert.True(WpPostBatch.Split(rows, 6, 3, out var checks, out var posts));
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
			Assert.False(WpPostBatch.Split(rows, 6, 3, out var checks, out var posts));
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
