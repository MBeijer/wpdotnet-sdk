using System;
using Pchp.Core;
using Pchp.Core.Utilities;
using PeachPied.WordPress.AspNetCore.Internal;
using Xunit;

namespace AspNetCore.Tests;

public class OptionBatchTests
{
	private static PhpValue Row(string name, PhpValue value, string auto) =>
		PhpValue.FromClass(new PhpArray
		{
			["option_name"] = name, ["option_value"] = value, ["is_auto"] = auto
		}.AsStdClass());

	[Fact]
	public void ChangedAutoloadFlagsAndMissingNamesUseOnlyCurrentRows()
	{
		var rows = new PhpArray
		{
			Row("moved", PhpValue.Null, "0"), Row("extra", "0", "0"),
			Row("moved", "current", "1"), Row("unrelated", "value", "1"), Row("7", "", "0")
		};
		Assert.True(WpOptionBatch.Split(rows, ["moved", "extra", "missing", "7"], out var all, out var extra, out var missing));
		Assert.Equal(2, all.Count);
		Assert.Equal("current", all["moved"].String);
		Assert.Equal("value", all["unrelated"].String);
		Assert.Equal(2, extra.Count);
		Assert.Equal("0", extra["extra"].String);
		Assert.Equal("", extra[7].String);
		Assert.Single(missing);
		Assert.True(missing["missing"].ToBoolean());

		// On the next request "moved" no longer autoloads, and "missing" exists.
		rows = new PhpArray { Row("other", "value", "1"), Row("missing", "new", "0") };
		Assert.True(WpOptionBatch.Split(rows, ["missing"], out all, out extra, out missing));
		Assert.False(all.ContainsKey("moved"));
		Assert.False(missing.ContainsKey("moved"));
		Assert.Equal("new", extra["missing"].String);
	}

	[Fact]
	public void UnexpectedRowsOrMissingAutoloadedOptionsLeaveCoreInControl()
	{
		bool Accept(params PhpValue[] rows) =>
			WpOptionBatch.Split(new PhpArray(rows), ["colour"], out _, out _, out _);
		var auto = Row("siteurl", "example", "1");
		Assert.False(Accept());
		Assert.False(Accept(Row("colour", "red", "0")));
		Assert.False(Accept(auto, Row("COLOUR", "red", "0")));
		Assert.False(Accept(auto, Row("colour", "red", "invalid")));
		Assert.False(Accept(auto, PhpValue.False));
	}

	[Fact]
	public void BootstrapLeavesExistingCallbacksAndReservedKeysAlone()
	{
		using var context = Context.CreateConsole(string.Empty);
		WpOptionBatch.Register(context, ["alloptions", "name"]);
		Assert.True(context.Globals["wp_filter"].IsNull);
		WpOptionBatch.Register(context, ["notoptions"]);
		Assert.True(context.Globals["wp_filter"].IsNull);
		var existing = new PhpArray { ["other"] = true };
		context.Globals["wp_filter"] = existing;
		WpOptionBatch.Register(context, ["name"]);
		Assert.Same(existing, context.Globals["wp_filter"].AsArray());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void PreinitializedCallbackDetachesAndPreservesOrdinaryOptionFilters(bool force)
	{
		using var context = Context.CreateConsole(string.Empty);
		WpOptionBatch.Register(context, ["colour", "size"]);
		var bridge = SharedObjectCacheTests.CreateBridge(context);
		const string hook = "pre_wp_load_alloptions";
		Assert.True(context.Call("has_filter", hook).ToBoolean());
		Assert.True(context.Call("apply_filters", hook, PhpValue.Null, force).IsNull);
		Assert.False(context.Call("has_filter", hook).ToBoolean());
		context.Call("wp_cache_set", "alloptions", new PhpArray { ["colour"] = "blue" }, "options");
		bridge.AddFilter("option_colour", new Func<string, string>(value => value + "!"));
		Assert.Equal("blue!", context.Call("get_option", "colour").String);
	}
}
