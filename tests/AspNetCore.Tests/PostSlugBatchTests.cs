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
		var batch = new WpPostSlugBatch(context, [], []);
		Assert.True(batch.AllowsBatch(db));
		app.AddFilter(hook, new Func<PhpValue, PhpValue>(value => value));
		Assert.False(batch.AllowsBatch(db));
	}
}
