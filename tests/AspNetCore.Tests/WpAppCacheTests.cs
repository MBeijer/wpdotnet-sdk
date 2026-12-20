using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public sealed class WpAppCacheTests : IDisposable
{
	private readonly ServiceProvider _services;

	public WpAppCacheTests()
	{
		var services = new ServiceCollection();
		services.AddWordPress();
		services.AddScoped(_ => Context.CreateConsole(string.Empty));
		services.AddScoped(provider =>
		{
			var context = provider.GetRequiredService<Context>();
			context.Globals["wp_filter"] = new PhpArray();
			return Substitute.For<WpApp>(context);
		});
		_services = services.BuildServiceProvider(validateScopes: true);
	}

	[Fact]
	public void ReadsStayWithinTheScopeAndWritesInvalidateThem()
	{
		using var first = _services.CreateScope();
		var bridge = first.ServiceProvider.GetRequiredService<WpApp>();
		var app = first.ServiceProvider.GetRequiredService<IWpApp>();
		Assert.IsType<CachedWpApp>(app);
		Assert.Same(bridge.Context, app.Context);
		bridge.GetOption("colour").Returns((PhpValue)"red", (PhpValue)"green");
		Assert.Equal("red", app.GetOption("colour").String);
		Assert.Equal("red", app.GetOption("colour").String);
		var hook = bridge.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(WpApp.AddFilter) &&
			(string)c.GetArguments()[0] == "updated_option");
		((Action)hook.GetArguments()[1])();
		Assert.Equal("green", app.GetOption("colour").String);

		using var second = _services.CreateScope();
		second.ServiceProvider.GetRequiredService<WpApp>().GetOption("colour").Returns((PhpValue)"blue");
		Assert.Equal("blue", second.ServiceProvider.GetRequiredService<IWpApp>().GetOption("colour").String);
	}

	[Fact]
	public void FiltersAddedAfterAWarmReadAndOutputAlwaysRun()
	{
		using var scope = _services.CreateScope();
		var bridge = scope.ServiceProvider.GetRequiredService<WpApp>();
		var app = scope.ServiceProvider.GetRequiredService<IWpApp>();
		bridge.GetTemplateDirectoryUri().Returns((PhpValue)"/one", (PhpValue)"/two", (PhpValue)"/three");
		Assert.Equal("/one", app.GetTemplateDirectoryUri().String);
		Assert.Equal("/one", app.GetTemplateDirectoryUri().String);
		app.Context.Globals["wp_filter"].AsArray()["template_directory_uri"] = true;
		Assert.Equal("/two", app.GetTemplateDirectoryUri().String);
		Assert.Equal("/three", app.GetTemplateDirectoryUri().String);
		app.GetHeader();
		app.GetHeader();
		bridge.Received(2).GetHeader();
	}

	[Fact]
	public void MetadataIsCopiedAndImplicitPostIdsStayLive()
	{
		using var scope = _services.CreateScope();
		var bridge = scope.ServiceProvider.GetRequiredService<WpApp>();
		var app = scope.ServiceProvider.GetRequiredService<IWpApp>();
		bridge.GetAttachmentMetadata(7).Returns((PhpValue)new PhpArray { ["width"] = 42 });
		app.GetAttachmentMetadata(7).AsArray()["width"] = 99;
		Assert.Equal(42, app.GetAttachmentMetadata(7).AsArray()["width"].ToLong());
		bridge.Received(1).GetAttachmentMetadata(7);
		app.GetAttachmentMetadata(0);
		app.GetAttachmentMetadata(0);
		bridge.Received(2).GetAttachmentMetadata(0);
	}

	[Fact]
	public void MetadataKeysDistinguishSourceIdFieldAndCardinality()
	{
		using var scope = _services.CreateScope();
		var bridge = scope.ServiceProvider.GetRequiredService<WpApp>();
		var app = scope.ServiceProvider.GetRequiredService<IWpApp>();
		bridge.GetTermMeta(7, "name", true).Returns((PhpValue)"term");
		bridge.GetCommentMeta(7, "name", true).Returns((PhpValue)"comment");
		bridge.GetTermMeta(7, "name", false).Returns((PhpValue)new PhpArray { "term" });
		bridge.GetTermMeta(7, "label", true).Returns((PhpValue)"label");
		bridge.GetTermMeta(8, "name", true).Returns((PhpValue)"other");

		Assert.Equal("term", app.GetTermMeta(7, "name", true).String);
		Assert.Equal("comment", app.GetCommentMeta(7, "name", true).String);
		Assert.Equal("term", app.GetTermMeta(7, "name", false).AsArray()[0].String);
		Assert.Equal("label", app.GetTermMeta(7, "label", true).String);
		Assert.Equal("other", app.GetTermMeta(8, "name", true).String);
		Assert.Equal("term", app.GetTermMeta(7, "name", true).String);
		bridge.Received(1).GetTermMeta(7, "name", true);
	}

	[Fact]
	public void CollidingRawKeysStayIsolatedAcrossGroupsAndOwners()
	{
		using var scope = _services.CreateScope();
		using var memory = new MemoryCache(new MemoryCacheOptions { SizeLimit = 8 });
		var bridge = scope.ServiceProvider.GetRequiredService<WpApp>();
		var first = new WpAppCache(bridge, memory);
		var second = new WpAppCache(bridge, memory);
		// IntStringKey hashes only the low 32 bits of integer keys.
		const long other = (1L << 32) + 7;
		first.Store("group", 7, false);
		first.Store("group", other, "second");
		first.Store("another", 7, "third");
		second.Store("group", 7, "fourth");
		Assert.True(first.TryGet("group", 7, out var value));
		Assert.True(value.IsFalse);
		first.Remove("group", other);
		Assert.False(first.TryGet("group", other, out _));
		Assert.True(first.TryGet("group", 7, out value));
		Assert.True(value.IsFalse);
		Assert.True(first.TryGet("another", 7, out value));
		Assert.Equal("third", value.String);
		Assert.True(second.TryGet("group", 7, out value));
		Assert.Equal("fourth", value.String);
		memory.Clear();
		Assert.False(second.TryGet("group", 7, out _));
	}

	[Fact]
	public void RefillsAfterWritesReuseTheSameBoundedSlots()
	{
		using var scope = _services.CreateScope();
		using var memory = new MemoryCache(new MemoryCacheOptions { SizeLimit = 2 });
		var cache = new WpAppCache(scope.ServiceProvider.GetRequiredService<WpApp>(), memory);
		for (var version = 1; version <= 8; version++)
		{
			cache.Invalidate();
			Assert.False(cache.TryGet("group", "key", out _));
			cache.Store("group", "key", version);
			Assert.True(cache.TryGet("group", "key", out var raw));
			Assert.Equal(version, raw.ToLong());
			Assert.Equal(version, cache.Read("derived", () => version).ToLong());
			Assert.Equal(version, cache.Read("derived", () => -1).ToLong());
		}
	}

	public void Dispose() => _services.Dispose();
}
