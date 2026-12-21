using System;
using System.Runtime.CompilerServices;
using NSubstitute;
using Pchp.Core;
using Pchp.Core.Reflection;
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
	public void UserMetadataKeepsItsOwnOrderingFiltersAndInvalidation(bool withTerms)
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		Assert.True(bridge.UseSharedObjectCache(Substitute.For<IWpAppCache>()));
		var posts = WpMetadataBatch.Missing(context, [7], "post_meta");
		var terms = withTerms ? WpMetadataBatch.Missing(context, [7], "term_meta") : null;
		var users = WpMetadataBatch.Missing(context, [7, 8], "user_meta");
		PhpValue Metadata(string id, string group, PhpValue value)
		{
			var fields = new PhpArray
			{
				["meta_id"] = id,
				["post_id"] = group == "post" ? 7 : PhpValue.Null,
				["meta_key"] = group == "post" ? "colour" : PhpValue.Null,
				["meta_value"] = group == "post" ? value : PhpValue.Null,
				["user_id"] = group == "user" ? 7 : PhpValue.Null,
				["user_key"] = group == "user" ? "colour" : PhpValue.Null,
				["user_value"] = group == "user" ? value : PhpValue.Null
			};
			if (withTerms)
			{
				fields["term_id"] = group == "term" ? 7 : PhpValue.Null;
				fields["term_key"] = group == "term" ? "colour" : PhpValue.Null;
				fields["term_value"] = group == "term" ? value : PhpValue.Null;
			}
			return PhpValue.FromClass(fields.AsStdClass());
		}

		var rows = new PhpArray
		{
			Metadata("12", "user", "blue"),
			Metadata("12", "post", "red"),
			Metadata("3", "user", "green")
		};
		if (withTerms) rows.Add(Metadata("12", "term", "gold"));
		Assert.True(WpMetadataBatch.Collect(rows, posts, terms, users));
		Assert.Equal("red", posts[7].AsArray()["colour"].AsArray()[0].String);
		if (withTerms) Assert.Equal("gold", terms[7].AsArray()["colour"].AsArray()[0].String);
		context.Call("wp_cache_add_multiple", users, "user_meta");
		var colours = context.Call("get_metadata_raw", "user", 7, "colour", false).AsArray();
		Assert.Equal("green", colours[0].String);
		Assert.Equal("blue", colours[1].String);
		Assert.Empty(context.Call("wp_cache_get", 8, "user_meta").AsArray());
		bridge.AddFilter("get_user_metadata", new Func<PhpValue, PhpValue>(_ => "filtered"));
		Assert.Equal("filtered", context.Call("get_metadata_raw", "user", 7, "colour", true).String);
		context.Call("wp_cache_delete", 7, "user_meta");
		Assert.True(WpMetadataBatch.Missing(context, [7], "user_meta").ContainsKey(7));
	}

	[Theory]
	[InlineData(7, 7)]
	[InlineData(0, 9)]
	[InlineData(0, 0)]
	public void RejectsMixedUnknownOrMissingMetadataOwners(int post, int user)
	{
		var fields = new PhpArray
		{
			["meta_id"] = "1", ["post_id"] = post == 0 ? PhpValue.Null : post,
			["meta_key"] = PhpValue.Null, ["meta_value"] = PhpValue.Null,
			["user_id"] = user == 0 ? PhpValue.Null : user, ["user_key"] = "colour", ["user_value"] = "red"
		};
		var rows = new PhpArray { PhpValue.FromClass(fields.AsStdClass()) };
		var posts = new PhpArray { [7] = new PhpArray() };
		var users = new PhpArray { [7] = new PhpArray() };
		Assert.False(WpMetadataBatch.Collect(rows, posts, null, users));
		Assert.Empty(posts[7].AsArray());
		Assert.Empty(users[7].AsArray());
	}

	private static PhpValue JoinedRow(PhpValue id, bool post = false)
	{
		return PhpValue.FromClass(new PhpArray
		{
			["meta_id"] = post ? "3" : PhpValue.Null,
			["post_id"] = post ? "7" : PhpValue.Null,
			["meta_key"] = post ? "colour" : PhpValue.Null,
			["meta_value"] = post ? "red" : PhpValue.Null,
			["user_id"] = PhpValue.Null, ["user_key"] = PhpValue.Null, ["user_value"] = PhpValue.Null,
			["ID"] = id,
			["user_login"] = id.IsNull ? PhpValue.Null : "sample",
			["user_nicename"] = id.IsNull ? PhpValue.Null : "sample-slug",
			["user_email"] = id.IsNull ? PhpValue.Null : "sample@example.test",
			["custom_field"] = id.IsNull ? PhpValue.Null : "extra"
		}.AsStdClass());
	}

	[Fact]
	public void OnlyRecurringMissingProfilesWithPendingMetadataUseCoreUserCaches()
	{
		using var context = Context.CreateConsole(string.Empty);
		SetUpDatabase(context);
		context.Call("wp_cache_set", 8, "existing", "users");
		var posts = WpMetadataBatch.Missing(context, [7], "post_meta");
		var users = WpMetadataBatch.Missing(context, [7, 8, 9], "user_meta");
		var profiles = WpMetadataBatch.PendingProfiles(context, [7, 8, 10], users);
		Assert.Single(profiles);
		Assert.True(profiles.ContainsKey(7));

		var rows = new PhpArray { JoinedRow("7"), JoinedRow(PhpValue.Null, true) };
		Assert.True(WpMetadataBatch.Collect(rows, posts, null, users, profiles, 12));
		Assert.Equal("red", posts[7].AsArray()["colour"].AsArray()[0].String);
		Assert.Single(posts[7].AsArray());
		Assert.Empty(users[7].AsArray());
		context.Call("update_user_caches", profiles[7]);
		var record = Assert.IsType<stdClass>(context.Call("wp_cache_get", 7, "users").AsObject()).GetRuntimeFields();
		Assert.Equal("extra", record["custom_field"].String);
		Assert.Equal(5, record.Count);
		Assert.False(record.ContainsKey("post_id"));
		Assert.Equal(7, context.Call("wp_cache_get", "sample", "userlogins").ToLong());
		Assert.Equal(7, context.Call("wp_cache_get", "sample-slug", "userslugs").ToLong());
		Assert.Equal(7, context.Call("wp_cache_get", "sample@example.test", "useremail").ToLong());
		Assert.Null(WpMetadataBatch.PendingProfiles(context, [7, 8], users));
		var user = context.Create<WP_User>();
		user.ID = 7;
		user.data = profiles[7];
		context.Call("wp_cache_add_multiple", users, "user_meta");
		context.Call("clean_user_cache", PhpValue.FromClass(user));
		Assert.True(context.Call("wp_cache_get", 7, "user_meta").IsFalse);
		Assert.True(context.Call("wp_cache_get", "sample", "userlogins").IsFalse);
		Assert.True(context.Call("wp_cache_get", "sample-slug", "userslugs").IsFalse);
		Assert.True(context.Call("wp_cache_get", "sample@example.test", "useremail").IsFalse);
		Assert.True(WpMetadataBatch.PendingProfiles(context, [7, 8], users).ContainsKey(7));
	}

	[Fact]
	public void MissingUsersStayUncachedAndMalformedBatchesAreRejected()
	{
		var posts = new PhpArray { [7] = new PhpArray() };
		var users = new PhpArray { [7] = new PhpArray() };
		var profiles = new PhpArray { [7] = PhpValue.Null };
		bool Collect(params PhpValue[] rows) =>
			WpMetadataBatch.Collect(new PhpArray(rows), posts, null, users, profiles, 12);

		Assert.True(Collect(JoinedRow(PhpValue.Null)));
		Assert.True(profiles[7].IsNull);
		Assert.False(Collect(JoinedRow("8")));
		Assert.False(Collect(JoinedRow("7", true)));
		Assert.False(Collect(JoinedRow(PhpValue.Null, true)));
		Assert.False(WpMetadataBatch.Collect(new PhpArray { JoinedRow("7") }, posts, null, users, profiles, 13));
		Assert.False(Collect(JoinedRow("7"), JoinedRow("7")));
	}

	private static WpApp SetUpDatabase(Context context)
	{
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		Assert.True(bridge.UseSharedObjectCache(Substitute.For<IWpAppCache>()));
		var db = (wpdb)RuntimeHelpers.GetUninitializedObject(typeof(wpdb));
		db.postmeta = "site_postmeta";
		db.termmeta = "site_termmeta";
		db.usermeta = "site_usermeta";
		db.users = "site_users";
		context.Globals["wpdb"] = PhpValue.FromClass(db);
		foreach (var script in new[] { "user", "pluggable" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		var user = (WP_User)RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
		user.ID = 0;
		context.Globals["current_user"] = PhpValue.FromClass(user);
		return bridge;
	}

	[Theory]
	[InlineData("signed-in")]
	[InlineData("external")]
	[InlineData("filtered")]
	public void UserMetadataIsLeftToCoreWhenPrimingIsIneligible(string reason)
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SetUpDatabase(context);
		var calls = 0;
		if (reason == "signed-in") Assert.IsType<WP_User>(context.Globals["current_user"].AsObject()).ID = 1;
		if (reason == "external") context.Call("wp_using_ext_object_cache", true);
		if (reason == "filtered")
			bridge.AddFilter("update_user_metadata_cache", new Func<PhpValue, PhpValue>(_ => ++calls));
		Assert.False(WpMetadataBatch.TryPrime(context, [7, 8], [], [7], [7]));
		Assert.True(context.Call("wp_cache_get", 7, "users").IsFalse);
		Assert.Equal(0, calls);
		Assert.True(context.Call("wp_cache_get", 7, "user_meta").IsFalse);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	[InlineData(null)]
	public void TermCacheFiltersCanPreventPriming(bool? result)
	{
		using var context = Context.CreateConsole(string.Empty);
		var bridge = SetUpDatabase(context);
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
