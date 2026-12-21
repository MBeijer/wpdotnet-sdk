using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public sealed class SharedObjectCacheTests : IDisposable
{
	private readonly ServiceProvider _services;
	private readonly IServiceScope _scope;
	private readonly Context _context;
	private readonly WpApp _bridge;
	private readonly IWpAppCache _cache;

	static SharedObjectCacheTests() => Context.AddScriptReference(typeof(WP_Object_Cache).Assembly);

	public SharedObjectCacheTests()
	{
		_context = Context.CreateConsole(string.Empty);
		_bridge = CreateBridge(_context);

		_bridge.GetTermMeta(Arg.Any<PhpValue>(), Arg.Any<PhpValue>(), Arg.Any<PhpValue>())
			.Returns(call => _context.Call("get_term_meta", call.ArgAt<PhpValue>(0), call.ArgAt<PhpValue>(1), call.ArgAt<PhpValue>(2)));

		var services = new ServiceCollection();
		services.AddWordPress();
		services.AddScoped(_ => _bridge);
		_services = services.BuildServiceProvider(validateScopes: true);
		_scope = _services.CreateScope();
		_cache = _scope.ServiceProvider.GetRequiredService<IWpAppCache>();
	}

	internal static WpApp CreateBridge(Context context)
	{
		context.DefineConstant("ABSPATH", context.RootPath + "/");
		context.DefineConstant("WPINC", "wp-includes");
		foreach (var script in new[] { "load", "plugin", "cache", "cache-compat", "functions", "meta", "taxonomy" })
			context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
		context.Call("wp_cache_init");

		var bridge = Substitute.For<WpApp>(context);
		bridge.When(x => x.AddFilter(Arg.Any<string>(), Arg.Any<Delegate>(), Arg.Any<long>(), Arg.Any<long>()))
			.Do(call => context.Call("add_filter", call.ArgAt<string>(0), PhpValue.FromClass(call.ArgAt<Delegate>(1)),
				call.ArgAt<long>(2), call.ArgAt<long>(3)));
		bridge.GetOption(Arg.Any<string>()).Returns(call => context.Call("get_option", call.ArgAt<string>(0)));
		return bridge;
	}

	[Fact]
	public void PhpAndCSharpShareRawReadsWhileOptionFiltersStayLive()
	{
		var options = new PhpArray { ["colour"] = "red" };
		_context.Call("wp_cache_set", "alloptions", options, "options");
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var app = _scope.ServiceProvider.GetRequiredService<IWpApp>();
		var calls = 0;
		var observations = 0;
		app.AddFilter("pre_option", new Func<PhpValue, string, PhpValue>((value, name) =>
		{
			if (name == "colour") observations++;
			return value;
		}), int.MaxValue, 2);
		app.AddFilter("option_colour", new Func<string, string>(s => s + ++calls));
		Assert.Equal("red1", _context.Call("get_option", "colour").String);
		Assert.True(_cache.TryGet("options", "alloptions", out var raw));
		Assert.Equal("red", raw.AsArray()["colour"].String);
		Assert.Equal("red2", app.GetOption("colour").String);

		_context.Call("wp_cache_set", "alloptions", new PhpArray { ["colour"] = "blue" }, "options");
		Assert.False(_cache.TryGet("options", "alloptions", out _));
		Assert.Equal("blue3", app.GetOption("colour").String);
		Assert.True(_cache.TryGet("options", "alloptions", out _));
		Assert.Equal("blue4", _context.Call("get_option", "colour").String);
		Assert.Equal(4, observations);
	}

	[Fact]
	public void BulkOptionReadsReportHitsAndMissesWithoutChangingCoreResults()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var cache = Assert.IsType<WpObjectCache>(_context.Globals["wp_object_cache"].AsObject());
		var keys = new PhpArray { "colour", "size" };
		_context.Call("wp_cache_set", "colour", "red", "options");
		var observed = new List<string>();
		cache.ObserveBulkOption = observed.Add;

		_context.Call("wp_cache_get_multiple", keys, "terms");
		_context.Call("wp_cache_get_multiple", keys, "options", true);
		_context.Call("wp_cache_get", "colour", "options");
		Assert.Empty(observed);

		var result = _context.Call("wp_cache_get_multiple", keys, "options").AsArray();
		Assert.Equal("red", result["colour"].String);
		Assert.True(result["size"].IsFalse);
		Assert.Equal(new[] { "colour", "size" }, observed);

		_context.Call("wp_cache_set", "size", "large", "options");
		_context.Call("wp_cache_delete", "colour", "options");
		result = _context.Call("wp_cache_get_multiple", keys, "options").AsArray();
		Assert.True(result["colour"].IsFalse);
		Assert.Equal("large", result["size"].String);
	}

	[Fact]
	public void ObjectReadsIncludeBulkMissesAndWarmHitsButExcludeForcedReads()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var cache = Assert.IsType<WpObjectCache>(_context.Globals["wp_object_cache"].AsObject());
		var reads = new List<(string, long)>();
		_context.Call("wp_cache_set", 7, "post", "posts");
		cache.ObserveObjectRead = (group, id) => reads.Add((group, id));

		var values = _context.Call("wp_cache_get_multiple", new PhpArray { 7, 8 }, "posts").AsArray();
		Assert.Equal("post", values[7].String);
		Assert.True(values[8].IsFalse);
		Assert.Equal("post", _context.Call("wp_cache_get", 7, "posts").String);
		_context.Call("wp_cache_get", "7", "post_meta");
		_context.Call("wp_cache_get", 7, "terms");
		_context.Call("wp_cache_get", 7, "term_meta");
		_context.Call("wp_cache_get_multiple", new PhpArray { 7 }, "user_meta");

		_context.Call("wp_cache_get", 7, "posts", true);
		_context.Call("wp_cache_get", 7, "user_meta", true);
		_context.Call("wp_cache_get_multiple", new PhpArray { 7, 8 }, "terms", true);
		_context.Call("wp_cache_get", "last_changed", "posts");
		_context.Call("wp_cache_get", -1, "post_meta");
		_context.Call("wp_cache_get", 9, "users");
		_context.Call("wp_cache_get", 10, "users", true);
		_context.Call("wp_cache_get", 11, "userlogins");
		_context.Call("wp_cache_get", 12, "useremail");
		_context.Call("wp_cache_set", 10, "new", "posts");
		_context.Call("wp_cache_delete", 7, "posts");
		Assert.Equal(new[] { ("posts", 7L), ("posts", 8L), ("posts", 7L), ("post_meta", 7L),
			("terms", 7L), ("term_meta", 7L), ("user_meta", 7L), ("users", 9L) }, reads);
	}

	[Fact]
	public void BulkUpdatesAndFlushesCannotLeaveStaleRows()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		_context.Call("wp_cache_set_multiple", new PhpArray { [7] = "one" }, "terms");
		var ids = new PhpArray { 7 };
		Assert.Equal("one", _context.Call("wp_cache_get_multiple", ids, "terms").AsArray()[7].String);
		Assert.True(_cache.TryGet("terms", 7, out _));
		_context.Call("wp_cache_set_multiple", new PhpArray { [7] = "two" }, "terms");
		Assert.Equal("two", _context.Call("wp_cache_get", 7, "terms").String);
		_context.Call("wp_cache_delete_multiple", ids, "terms");
		Assert.True(_context.Call("wp_cache_get", 7, "terms").IsFalse);
		_context.Call("wp_cache_add", 7, "three", "terms");
		Assert.Equal("three", _context.Call("wp_cache_get", 7, "terms").String);
		_context.Call("wp_cache_flush_group", "terms");
		Assert.True(_context.Call("wp_cache_get", 7, "terms").IsFalse);
	}

	[Fact]
	public void PhpCallersCanOmitOptionalCacheArguments()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var native = _context.Globals["wp_object_cache"];
		PhpValue Invoke(string method, params PhpValue[] args) =>
			PhpCallback.Create(native, (PhpValue)method).Invoke(_context, args);

		Assert.True(Invoke("add", "count", 4).ToBoolean());
		Assert.Equal(5, Invoke("incr", "count").ToLong());
		Assert.Equal(4, Invoke("decr", "count").ToLong());
		Assert.True(Invoke("replace", "count", 9).ToBoolean());
		Assert.Equal(9, Invoke("get", "count").ToLong());
		Assert.True(_context.Call("wp_cache_delete", "count").ToBoolean());
		Assert.True(Invoke("get", "count").IsFalse);
		Assert.True(Invoke("set", "count", 7).ToBoolean());
		Assert.True(Invoke("delete", "count").ToBoolean());
	}

	[Fact]
	public void CachedFalseIsDistinctFromAMiss()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var native = (WP_Object_Cache)_context.Globals["wp_object_cache"].AsObject();
		var found = PhpAlias.Create(false);
		native.set("key", false, "", 0);
		Assert.True(native.get("key", "", false, found).IsFalse);
		Assert.True(found.Value.ToBoolean());
		found.Value = false;
		Assert.True(native.get("key", "default", false, found).IsFalse);
		Assert.True(found.Value.ToBoolean());
		Assert.True(native.get("key", "other", false, found).IsFalse);
		Assert.False(found.Value.ToBoolean());
	}

	[Fact]
	public void MetadataFiltersAndArrayCopiesSurviveSharedReads()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var app = _scope.ServiceProvider.GetRequiredService<IWpApp>();
		var meta = new PhpArray { ["colour"] = new PhpArray { "red", "green" } };
		_context.Call("wp_cache_set", 7, meta, "term_meta");
		var calls = 0;
		app.AddFilter("get_term_metadata", new Func<PhpValue, PhpValue>(value => ++calls == 3 ? "override" : value));
		Assert.Equal("red", app.GetTermMeta(7, "colour", true).String);
		Assert.True(_cache.TryGet("term_meta", 7, out var cached));
		cached.AsArray()["colour"] = new PhpArray { "changed" };
		Assert.Equal("green", _context.Call("get_term_meta", 7, "colour", false).AsArray()[1].String);
		Assert.Equal("override", app.GetTermMeta(7, "colour", true).String);
		Assert.Equal(3, calls);
	}

	[Fact]
	public void QuerySaltsAndForcedReadsRemainAuthoritative()
	{
		var original = (WP_Object_Cache)_context.Globals["wp_object_cache"].AsObject();
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		foreach (var group in new[] { "post-queries", "term-queries", "comment-queries" })
		{
			_context.Call("wp_cache_set_salted", "query", new PhpArray { 7 }, group, "v1");
			Assert.Equal(7, _context.Call("wp_cache_get_salted", "query", group, "v1").AsArray()[0].ToLong());
			Assert.True(_cache.TryGet(group, "query", out _));
			Assert.True(_context.Call("wp_cache_get_salted", "query", group, "v2").IsFalse);
		}
		_context.Call("wp_cache_set", "number", 3);
		Assert.Equal(3, _context.Call("wp_cache_get", "number").ToLong());
		original.set("number", 5, "default", 0);
		Assert.Equal(5, _context.Call("wp_cache_get", "number", "", true).ToLong());
		_context.Call("wp_cache_incr", "number");
		Assert.Equal(6, _context.Call("wp_cache_get", "number").ToLong());
		_context.Call("wp_cache_flush");
		Assert.True(_context.Call("wp_cache_get", "number").IsFalse);
	}

	[Fact]
	public void InvalidationDuringAReadDoesNotRepublishStaleValues()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		Assert.Equal("old", _cache.Read("derived", () =>
		{
			_context.Call("do_action", "updated_option", "colour", "old", "new");
			return "old";
		}).String);
		Assert.Equal("new", _cache.Read("derived", () => "new").String);
		_context.Call("wp_cache_set", 7, "updated", "terms");
		Assert.Equal("updated", _cache.Read("derived", () => "updated").String);
	}

	[Fact]
	public void MultisiteAndRepeatedSetupLeaveTheCurrentCacheAlone()
	{
		Assert.True(_bridge.UseSharedObjectCache(_cache));
		var wrapper = _context.Globals["wp_object_cache"].AsObject();
		Assert.False(_bridge.UseSharedObjectCache(_cache));
		Assert.Same(wrapper, _context.Globals["wp_object_cache"].AsObject());

		_context.DefineConstant("MULTISITE", true);
		_context.Call("wp_cache_init");
		var original = _context.Globals["wp_object_cache"].AsObject();
		Assert.False(_bridge.UseSharedObjectCache(_cache));
		Assert.Same(original, _context.Globals["wp_object_cache"].AsObject());
	}

	[Fact]
	public void ExternalCachesAreLeftInPlace()
	{
		var original = _context.Globals["wp_object_cache"].AsObject();
		_context.Call("wp_using_ext_object_cache", true);
		Assert.False(_bridge.UseSharedObjectCache(_cache));
		Assert.Same(original, _context.Globals["wp_object_cache"].AsObject());
	}

	public void Dispose()
	{
		_scope.Dispose();
		_services.Dispose();
		_context.Dispose();
	}
}
