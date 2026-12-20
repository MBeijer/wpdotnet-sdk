using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pchp.Core;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public class PostCacheTests
{
	private sealed class SampleClock : TimeProvider
	{
		public override long TimestampFrequency => TimeSpan.TicksPerSecond;
		public TimeSpan Elapsed { get; set; }
		public override long GetTimestamp() => Elapsed.Ticks;
	}

	private static DefaultHttpContext Request(IServiceProvider services, string path = "/articles/")
	{
		var http = new DefaultHttpContext { RequestServices = services };
		http.Features.Set<IHttpConnectionFeature>(new HttpConnectionFeature());
		http.Request.Path = path;
		http.Request.Method = "GET";
		http.Request.Host = new HostString("example.test");
		http.Features.Get<IHttpRequestFeature>().RawTarget = path;
		return http;
	}

	[Fact]
	public async Task ScheduledWritesInvalidatePublicReadsAndReloadsBypassSnapshots()
	{
		var registrations = new ServiceCollection();
		registrations.AddLogging();
		registrations.AddWordPress();
		using var root = registrations.BuildServiceProvider(validateScopes: true);
		var config = new WordPressConfig();
		config.PostCacheDurations.Add("page", TimeSpan.FromMinutes(1));
		var hooks = new WpPostQueryHooks(config);

		async Task<PostQueryCache> Observe(bool reload)
		{
			using var scope = root.CreateScope();
			var http = Request(scope.ServiceProvider);
			if (reload) http.Request.Headers.CacheControl = "no-cache";
			using var context = http.GetOrCreateContext();
			await hooks.ConfigureAsync(Substitute.For<WpApp>(context), default);
			return context.TryGetProperty<PostQueryCache>();
		}

		var cache = await Observe(false);
		Assert.NotNull(cache);
		Assert.Null(await Observe(true));
		var generation = cache.Generation;
		using (var scope = root.CreateScope())
		{
			var context = scope.ServiceProvider.GetRequiredService<WpCronContext>();
			var bridge = Substitute.For<WpApp>(context);
			await hooks.ConfigureAsync(bridge, default);
			Assert.Null(context.TryGetProperty<PostQueryCache>());
			var hook = bridge.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(WpApp.AddFilter)
				&& Equals(c.GetArguments()[0], "clean_post_cache"));
			((Action)hook.GetArguments()[1])();
			Assert.True(cache.Generation > generation);
			generation = cache.Generation;
		}
		Assert.True(cache.Generation > generation);
		Assert.Same(cache, await Observe(false));
	}

	[Fact]
	public void ReloadsCanBatchFreshLookupsWithoutLearningFromPrivateRequests()
	{
		var history = new WpLookupHistory<long>();
		using var services = new ServiceCollection().BuildServiceProvider();
		long[] Observe(long id, bool session = false, string path = "/articles/")
		{
			using var context = Context.CreateEmpty();
			var http = Request(services, path);
			http.Request.Headers.CacheControl = "no-cache";
			if (session) http.Request.Headers.Cookie = "session=test";
			return history.Observe(context, http, new HashSet<long> { id, 42 });
		}

		Assert.Empty(Observe(1));
		Assert.Equal(new long[] { 1, 42 }, Observe(3, session: true).Order());
		Assert.Equal(new long[] { 1, 42 }, Observe(2).Order());
		Assert.Equal(new long[] { 42 }, Observe(3, session: true));
		Assert.Empty(Observe(3, session: true, path: "/other/"));
		Assert.Empty(Observe(2, path: "/other/"));
		Assert.Equal(new long[] { 42 }, Observe(2));
		Assert.Equal(new long[] { 2, 42 }, Observe(3, session: true).Order());
		Assert.Equal(new long[] { 2, 42 }, Observe(2).Order());
	}

	[Fact]
	public void PublicHintsAreIsolatedByHostAndUnavailableForAuthenticatedOrParameterizedRequests()
	{
		using var services = new ServiceCollection().BuildServiceProvider();
		var history = new WpLookupHistory<string>();
		string[] Read(Action<HttpRequest> configure)
		{
			using var context = Context.CreateEmpty();
			var http = Request(services);
			configure(http.Request);
			return history.Observe(context, http, new HashSet<string> { "first", "second" });
		}

		Assert.Empty(Read(_ => { }));
		Assert.Equal(2, Read(_ => { }).Length);
		var other = Request(services);
		other.Request.Host = new HostString("another.test");
		Assert.Null(history.Peek(other));
		Assert.Null(history.Peek(Request(services, "/other/")));
		var preview = Request(services);
		preview.Request.QueryString = new QueryString("?preview=true");
		Assert.Null(history.Peek(preview));
		Assert.Equal(2, history.Peek(Request(services)).Length);
		Assert.Null(Read(r => r.Headers.Authorization = "Bearer test"));
		Assert.Null(Read(r => r.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity("test"))));
		Assert.Null(Read(r => r.QueryString = new QueryString("?preview=true")));
		Assert.Null(Read(r => r.Method = "POST"));
		Assert.Empty(Read(r =>
		{
			r.Headers.Cookie = "session=test";
			r.Host = new HostString("another.test");
		}));
		Assert.Equal(2, Read(r => r.Headers.Cookie = "session=test").Length);
	}

	[Theory]
	[InlineData("early")]
	[InlineData("routing")]
	[InlineData("signed-in")]
	[InlineData("external")]
	[InlineData("filtered")]
	public async Task PostBatchRunsOnceAtFirstEligibleReadOrAtRouting(string scenario)
	{
		var registrations = new ServiceCollection();
		registrations.AddLogging();
		registrations.AddWordPress();
		using var root = registrations.BuildServiceProvider(validateScopes: true);
		var priming = new WpPostPriming();
		for (var visit = 0; visit < 3; visit++)
		{
			using var scope = root.CreateScope();
			using var context = Request(scope.ServiceProvider).GetOrCreateContext();
			var bridge = SharedObjectCacheTests.CreateBridge(context);
			foreach (var script in new[] { "post", "user", "pluggable" })
				context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
			var user = (WP_User)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
			user.ID = visit == 1 && scenario == "signed-in" ? 1 : 0;
			context.Globals["current_user"] = PhpValue.FromClass(user);
			context.Globals["wpdb"] = PhpValue.FromClass(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(wpdb)));
			var cache = new WpAppCache(bridge, scope.ServiceProvider.GetRequiredKeyedService<IMemoryCache>(typeof(IWpApp)));
			Assert.True(bridge.UseSharedObjectCache(cache));
			var objects = Assert.IsType<WpObjectCache>(context.Globals["wp_object_cache"].AsObject());
			if (visit == 1 && scenario == "external") context.Call("wp_using_ext_object_cache", true);
			if (visit == 1 && scenario == "filtered")
				bridge.AddFilter("query", new Func<PhpValue, PhpValue>(value => value));

			// Core checks every ID via wp_cache_get_multiple before hitting the database.
			// With both IDs cached the two hits identify a real prime without requiring SQL.
			context.Call("wp_cache_set", 7, "first", "posts");
			context.Call("wp_cache_set", 8, "second", "posts");
			await priming.ConfigureAsync(bridge, default);
			context.Call("do_action", "init");
			if (visit == 0)
			{
				context.Call("do_action", "parse_request");
				context.Call("wp_cache_get", 7, "posts");
				context.Call("wp_cache_get", 8, "posts");
				continue;
			}

			if (visit == 2)
			{
				// Neither the early read nor the prime should renew routing hints.
				if (scenario != "signed-in") Assert.Null(objects.ObserveObjectRead);
				break;
			}

			context.Call("wp_cache_get", 7, "terms");
			context.Call("wp_cache_get", 99, "posts");
			context.Call("wp_cache_get", 7, "posts", true);
			var before = objects.cache_hits.ToLong();
			if (scenario != "routing")
			{
				Assert.Equal("first", context.Call("wp_cache_get", 7, "posts").String);
				Assert.Equal(before + (scenario == "early" ? 3 : 1), objects.cache_hits.ToLong());
			}

			before = objects.cache_hits.ToLong();
			context.Call("do_action", "parse_request");
			Assert.Equal(before + (scenario is "routing" or "filtered" ? 2 : 0), objects.cache_hits.ToLong());
			context.Call("wp_cache_delete", 7, "posts");
			Assert.True(context.Call("wp_cache_get", 7, "posts").IsFalse);
		}
	}

	[Fact]
	public async Task MetadataBatchesStaySeparateAndCannotRenewThemselves()
	{
		var registrations = new ServiceCollection();
		registrations.AddLogging();
		registrations.AddWordPress();
		using var root = registrations.BuildServiceProvider(validateScopes: true);
		var priming = new WpPostPriming();
		for (var visit = 0; visit < 3; visit++)
		{
			using var scope = root.CreateScope();
			using var context = Request(scope.ServiceProvider).GetOrCreateContext();
			var bridge = SharedObjectCacheTests.CreateBridge(context);
			foreach (var script in new[] { "class-wp-metadata-lazyloader", "comment", "user", "pluggable" })
				context.Include("", $"wp-includes/{script}.php", once: true, throwOnError: true);
			var user = (WP_User)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
			user.ID = 0;
			context.Globals["current_user"] = PhpValue.FromClass(user);
			var cache = new WpAppCache(bridge, scope.ServiceProvider.GetRequiredKeyedService<IMemoryCache>(typeof(IWpApp)));
			Assert.True(bridge.UseSharedObjectCache(cache));
			var batches = new Dictionary<string, long[]>();
			bridge.AddFilter("metadata_lazyloader_queued_objects", new Action<PhpArray, string>((ids, type) =>
				batches[type] = ids.Values.Select(id => id.ToLong()).Order().ToArray()), 10, 2);
			await priming.ConfigureAsync(bridge, default);
			context.Call("do_action", "parse_request");
			if (visit == 1)
			{
				Assert.Equal(new long[] { 9 }, batches["term"]);
				Assert.Equal(new long[] { 10 }, batches["comment"]);
			}
			else Assert.Empty(batches);

			// A single native batch on the next visit must not perpetuate SDK hints.
			context.Call("wp_lazyload_term_meta", new PhpArray { 7 });
			context.Call("wp_lazyload_comment_meta", new PhpArray { 8 });
			if (visit == 0)
			{
				context.Call("wp_lazyload_term_meta", new PhpArray { 9, 0, 9, -1 });
				context.Call("wp_lazyload_comment_meta", new PhpArray { 10 });
			}
		}
	}

	[Fact]
	public async Task StableOptionsReuseRequestReadsAndRespectNewFilters()
	{
		var registrations = new ServiceCollection();
		registrations.AddLogging();
		registrations.AddWordPress();
		using var root = registrations.BuildServiceProvider(validateScopes: true);
		var priming = new WpOptionPriming();
		for (var visit = 0; visit < 3; visit++)
		{
			using var scope = root.CreateScope();
			using var context = Request(scope.ServiceProvider).GetOrCreateContext();
			var bridge = SharedObjectCacheTests.CreateBridge(context);
			var colour = "red" + visit;
			context.Call("wp_cache_set", "alloptions", new PhpArray { ["colour"] = colour, ["size"] = "large" }, "options");
			var app = new CachedWpApp(bridge, scope.ServiceProvider.GetRequiredKeyedService<IMemoryCache>(typeof(IWpApp)));
			await priming.ConfigureAsync(bridge, default);

			Assert.Equal(colour, app.GetOption("colour").String);
			Assert.Equal(colour, app.GetOption("colour").String);
			Assert.Equal("large", app.GetOption("size").String);
			bridge.Received(visit == 2 ? 1 : 2).GetOption("colour");

			if (visit == 2)
			{
				var calls = 0;
				app.AddFilter("option_colour", new Func<string, string>(s => s + ++calls));
				Assert.Equal(colour + "1", app.GetOption("colour").String);
				Assert.Equal(colour + "2", app.GetOption("colour").String);
			}
		}
	}

	[Fact]
	public void StableOptionKeysPauseSamplingUntilTheDeadlineAndThenAdapt()
	{
		using var services = new ServiceCollection().BuildServiceProvider();
		var clock = new SampleClock();
		var history = new WpLookupHistory<string>(sampleInterval: TimeSpan.FromSeconds(30), clock: clock);
		string[] Read(int second, bool expectedLearning, params string[] names)
		{
			using var context = Context.CreateEmpty();
			clock.Elapsed = TimeSpan.FromSeconds(second);
			var hints = history.Observe(context, Request(services), new HashSet<string>(names), out var learning);
			Assert.Equal(expectedLearning, learning);
			return hints.Order().ToArray();
		}

		Assert.Empty(Read(0, true, "one", "two"));
		Assert.Equal(new[] { "one", "two" }, Read(1, true, "two", "one"));
		Assert.Equal(new[] { "one", "two" }, Read(2, false));
		Assert.Equal(new[] { "one", "two" }, Read(30, false));
		// Looking up the batch before bootstrap must not delay the next sample.
		Assert.Equal(new[] { "one", "two" }, history.Peek(Request(services)).Order());
		Assert.Equal(new[] { "one", "two" }, Read(31, true, "one", "three"));
		Assert.Equal(new[] { "one" }, Read(32, true, "one", "three"));
		Assert.Equal(new[] { "one", "three" }, Read(33, false));
	}

	[Fact]
	public void SiteFallbackLearnsOnlyRepeatedNamesWithinOneHost()
	{
		using var services = new ServiceCollection().BuildServiceProvider();
		var history = new WpLookupHistory<string>(siteWide: true);
		string[] Read(string path, string name, string host = "example.test")
		{
			using var context = Context.CreateEmpty();
			var http = Request(services, path);
			http.Request.Host = new HostString(host);
			return history.Observe(context, http, new HashSet<string> { name, "common" });
		}

		Assert.Empty(Read("/one", "first"));
		Assert.Empty(Read("/two", "second"));
		Assert.Empty(Read("/three", "second", "another.test"));
		Assert.Equal(new[] { "common" }, Read("/two?preview=true", "private"));
		Assert.Equal(new[] { "common" }, Read("/two?preview=true", "private"));
		Assert.Equal(new[] { "common" }, Read("/three", "third"));
	}

	[Fact]
	public void CookieOnlyVisitsLearnFreshKeysWithoutChangingPublicOrOtherVisitorHistory()
	{
		using var services = new ServiceCollection().BuildServiceProvider();
		var history = new WpLookupHistory<long>();
		long[] Read(string cookie, long key, int? userId = 0, int status = 200)
		{
			using var context = Context.CreateEmpty();
			var http = Request(services);
			http.Response.StatusCode = status;
			if (cookie != null) http.Request.Headers.Cookie = cookie;
			var hints = history.Observe(context, http, new HashSet<long> { key, 42 });
			// WordPress establishes the user after the initial option reads.
			if (userId.HasValue)
			{
				var user = (WP_User)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WP_User));
				user.ID = userId.Value;
				context.Globals["current_user"] = PhpValue.FromClass(user);
			}
			return hints;
		}

		Assert.Empty(Read("a=1", 1, userId: 7));
		Assert.Empty(Read("a=1", 2, userId: null));
		Assert.Empty(Read("a=1", 3, status: 404));
		Assert.Empty(Read("a=1", 4));
		Assert.Empty(Read("a=2", 5));
		Assert.Equal(new long[] { 4, 42 }, Read("a=1", 6).Order());
		Assert.Equal(new long[] { 5, 42 }, Read("a=2", 5).Order());
		Assert.Empty(Read(null, 8));
		Assert.Equal(new long[] { 8, 42 }, Read("a=1", 7).Order());
		Assert.Equal(new long[] { 8, 42 }, Read(null, 8).Order());
	}
}
