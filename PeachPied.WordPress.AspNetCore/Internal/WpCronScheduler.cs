using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pchp.Core;

namespace PeachPied.WordPress.AspNetCore.Internal;

// Cron is a non-HTTP PHP execution with its own scoped theme, bridge and caches.
internal sealed class WpCronContext : Context
{
	public WpCronContext(IServiceProvider services) : base(services)
	{
		EnableImplicitAutoload = true;
		InitOutput(null);
		InitSuperglobals();
	}

	internal void Run(Action<Context> startup, string root)
	{
		RootPath = WorkingDirectory = root;
		AutoloadFiles();
		startup(this);
		// WpStandard already defines ABSPATH, so wp-cron skips its own bootstrap.
		Include("", "wp-load.php", once: true, throwOnError: true);
		try
		{
			Include("", "wp-cron.php", once: true, throwOnError: true);
		}
		catch (ScriptDiedException exit) when (exit.Status.TypeCode == PhpTypeCode.Long && exit.Status.Long is 0 or 255)
		{
			// PeachPie uses 255 for a bare die() at the end of wp-cron.
		}
	}
}

internal static class WpCronScheduler
{
	public static void Start(IServiceProvider services, Action<Context> startup, string root)
	{
		var lifetime = services.GetRequiredService<IHostApplicationLifetime>();
		var logger = services.GetRequiredService<ILogger<WpCronContext>>();
		var scopes = services.GetRequiredService<IServiceScopeFactory>();
		_ = RunAsync(lifetime.ApplicationStopping);

		async Task RunAsync(CancellationToken stopping)
		{
			using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
			try
			{
				while (await timer.WaitForNextTickAsync(stopping))
				{
					try
					{
						// Run PHP shutdown hooks while the scoped services are still alive.
						await using (var scope = scopes.CreateAsyncScope())
						using (var context = scope.ServiceProvider.GetRequiredService<WpCronContext>())
							context.Run(startup, root);
						logger.LogDebug("WordPress cron completed.");
					}
					catch (Exception error)
					{
						logger.LogError(error, "WordPress cron failed.");
					}
				}
			}
			catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
		}
	}
}
