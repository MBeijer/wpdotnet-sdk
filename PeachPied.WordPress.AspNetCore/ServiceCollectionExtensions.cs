using System;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.AspNetCore.Internal;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore;

/// <summary>
/// Configuration extension methods.
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <summary>
	/// Adds optional WordPress services and configuration callback.
	/// </summary>
	public static IServiceCollection AddWordPress(this IServiceCollection services, Action<WordPressConfig> config = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddPhp();
		WpConfigurationLoader.LoadSiteModules();
		if (config != null)
			services.Configure(config);

		// The core bridge publishes the request's WpApp before configuring WordPress plugins.
		services.AddScoped<WpCronContext>();
		services.AddScoped<WpApp>(provider =>
			(provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.GetOrCreateContext()
			 ?? provider.GetRequiredService<WpCronContext>()).TryGetProperty<WpApp>()
			?? throw new InvalidOperationException("The WordPress bridge has not started in this request."));

		services.AddScoped<IWpApp>(provider => provider.GetRequiredService<WpApp>());
		services.AddKeyedScoped<IMemoryCache>(typeof(IWpApp), (_, _) =>
			new MemoryCache(new MemoryCacheOptions { SizeLimit = 256 }));
		services.AddScoped<IWpAppCache>(provider => new WpAppCache(provider.GetRequiredService<WpApp>(),
			provider.GetRequiredKeyedService<IMemoryCache>(typeof(IWpApp))));
		services.Decorate<IWpApp>((inner, provider) =>
			new CachedWpApp(inner, provider.GetRequiredService<IWpAppCache>()));

		services.AddSingleton<IWpPluginLogger, Logger>();

		services.AddScoped<IWordPressPostQuery, WordPressPostQuery>();
		services.Decorate<IWordPressPostQuery, CachedWordPressPostQuery>();

		return services;
	}

	///// <summary>
	///// Registers all shared views as WordPress shortcodes correspondingly.
	///// </summary>
	///// <remarks>Same as configuring WordPress with <see cref="PeachPied.WordPress.AspNetCore.WpAppExtension.RegisterPartialViewAsShortcode"/> for each shared view.</remarks>
	//public static IServiceCollection AddWordPressShortcodesFromViews(this IServiceCollection services)
	//{
	//    if (services == null)
	//    {
	//        throw new ArgumentNullException(nameof(services));
	//    }

	//    services.Add(new ServiceDescriptor(
	//        typeof(IWpPluginProvider),
	//        typeof(ViewsAsShortcodesPlugin),
	//        ServiceLifetime.Transient
	//        ));

	//    //
	//    return services;
	//}
}