using System;
using System.Runtime.CompilerServices;
using NSubstitute;
using Pchp.Core;
using Pchp.Core.Utilities;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public class MetadataBatchTests
{
	private static PhpValue Row(string metaId, PhpValue post, PhpValue term, string key, PhpValue value) =>
		PhpValue.FromClass(new PhpArray
		{
			["meta_id"] = metaId, ["post_id"] = post, ["term_id"] = term,
			["meta_key"] = post.IsNull ? PhpValue.Null : key,
			["meta_value"] = post.IsNull ? PhpValue.Null : value,
			["term_key"] = term.IsNull ? PhpValue.Null : key,
			["term_value"] = term.IsNull ? PhpValue.Null : value
		}.AsStdClass());

	[Fact]
	public void SharedIdsStaySeparateAndRepeatedValuesFollowMetadataIdOrder()
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		Assert.True(bridge.UseSharedObjectCache(Substitute.For<IWpAppCache>()));
		var posts = WpMetadataBatch.Missing(context, [7, 9], "post_meta");
		var terms = WpMetadataBatch.Missing(context, [7, 8], "term_meta");
		var rows = new PhpArray
		{
			Row("18446744073709551615", "7", PhpValue.Null, "colour", "blue"),
			Row("10", PhpValue.Null, "7", "colour", "green"),
			Row("10", "7", PhpValue.Null, "colour", "red"),
			Row("2", "7", PhpValue.Null, "colour", "0"),
			Row("12", PhpValue.Null, "7", "1", PhpValue.Null)
		};
		Assert.True(WpMetadataBatch.Collect(rows, posts, terms));
		context.Call("wp_cache_add_multiple", posts, "post_meta");
		context.Call("wp_cache_add_multiple", terms, "term_meta");
		var colours = context.Call("get_metadata_raw", "post", 7, "colour", false).AsArray();
		Assert.Equal("0", colours[0].String);
		Assert.Equal("red", colours[1].String);
		Assert.Equal("blue", colours[2].String);
		Assert.Equal("green", context.Call("get_term_meta", 7, "colour", true).String);
		Assert.True(terms[7].AsArray()[1].AsArray()[0].IsNull);
		Assert.Empty(WpMetadataBatch.Missing(context, [7, 9], "post_meta"));
		Assert.Empty(WpMetadataBatch.Missing(context, [7, 8], "term_meta"));
		context.Call("wp_cache_delete", 7, "term_meta");
		Assert.True(WpMetadataBatch.Missing(context, [7, 8], "term_meta").ContainsKey(7));
		Assert.Empty(WpMetadataBatch.Missing(context, [7], "post_meta"));
	}

	[Fact]
	public void CoreRepairsUnusableEntriesAndIncompleteRowsNeverReachTheCache()
	{
		using var context = Context.CreateConsole(string.Empty);
		SharedObjectCacheTests.CreateBridge(context);
		context.Call("wp_cache_set", 7, "invalid", "post_meta");
		Assert.Null(WpMetadataBatch.Missing(context, [7, 8], "post_meta"));
		var posts = WpMetadataBatch.Missing(context, [8], "post_meta");
		var terms = WpMetadataBatch.Missing(context, [8], "term_meta");
		var row = Row("2", "8", PhpValue.Null, "colour", "red");
		Assert.False(WpMetadataBatch.Collect(null, posts, terms));
		Assert.False(WpMetadataBatch.Collect(new PhpArray { row, Row("3", "7", PhpValue.Null, "x", "y") }, posts, terms));
		Assert.False(WpMetadataBatch.Collect(new PhpArray { Row("4", "8", "8", "x", "y") }, posts, terms));
		Assert.False(WpMetadataBatch.Collect(new PhpArray { Row("bad", "8", PhpValue.Null, "x", "y") }, posts, terms));
		Assert.True(context.Call("wp_cache_get", 8, "post_meta").IsFalse);
		Assert.True(context.Call("wp_cache_get", 8, "term_meta").IsFalse);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	[InlineData(null)]
	public void TermCacheFiltersCanPreventPriming(bool? result)
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		Assert.True(bridge.UseSharedObjectCache(Substitute.For<IWpAppCache>()));
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.postmeta = "site_postmeta";
		db.termmeta = "site_termmeta";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		foreach (var script in new[] { "user", "pluggable" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		var calls = 0;
		bridge.AddFilter("update_term_metadata_cache", new Func<PhpValue, PhpArray, PhpValue>((value, ids) =>
		{
			calls++;
			Assert.True(value.IsNull);
			Assert.Equal(9, ids[0].ToLong());
			if (result.HasValue) return result.Value;
			// A callback may install a query filter while letting the read proceed.
			bridge.AddFilter("query", new Func<PhpValue, PhpValue>(sql => sql));
			return PhpValue.Null;
		}), 10, 2);
		Assert.False(WpMetadataBatch.TryPrime(context, [7, 8], [9]));
		Assert.Equal(1, calls);
		context.Call("wp_suspend_cache_addition", true);
		Assert.False(WpMetadataBatch.TryPrime(context, [7, 8], [9]));
		Assert.Equal(1, calls);
	}
}
