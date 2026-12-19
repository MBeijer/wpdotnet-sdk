using System;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pchp.Core;
using PeachPied.WordPress.AspNetCore;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;
using Xunit;

namespace AspNetCore.Tests;

public class WpCronTests
{
	private sealed class Theme(IWpApp app)
	{
		public IWpApp App => app;
	}

	[Fact]
	public void ScheduledScriptsResolveTheirOwnScopedBridgeAndThemeWithoutHttp()
	{
		var services = new ServiceCollection();
		services.AddWordPress();
		services.AddScoped<Theme>();
		using var root = services.BuildServiceProvider(validateScopes: true);

		Theme ResolveTheme()
		{
			using var scope = root.CreateScope();
			var context = scope.ServiceProvider.GetRequiredService<WpCronContext>();
			Assert.False(context.IsWebApplication);
			var bridge = Substitute.For<WpApp>(context);
			context.SetProperty<WpApp>(bridge);
			var theme = context.GetRequiredService<Theme>();
			Assert.Same(bridge, context.GetRequiredService<WpApp>());
			Assert.Same(context, theme.App.Context);
			Assert.Same(theme, scope.ServiceProvider.GetRequiredService<Theme>());
			return theme;
		}

		Assert.NotSame(ResolveTheme(), ResolveTheme());
	}
}
