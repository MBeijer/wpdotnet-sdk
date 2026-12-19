using System;
using System.Threading;
using System.Threading.Tasks;
using Pchp.Core;

namespace PeachPied.WordPress.AspNetCore.Internal;

// simple background scheduler that invokes wp-cron.php in specified interval.
internal sealed class WpCronScheduler(Action<Context> startup, TimeSpan interval, string rootPath)
{
	public TimeSpan        Interval { get; } = interval;
	public Action<Context> Startup  { get; } = startup;
	public string          RootPath { get; } = rootPath;

	private readonly CancellationTokenSource _cancel = new();

	private void ExecuteAsync()
	{
		try
		{
			using var ctx                       = Context.CreateEmpty();

			ctx.RootPath = ctx.WorkingDirectory = RootPath;        // wordpress content files location
			Startup(ctx);                   // sets the settings constants
			ctx.Include("", "wp-load.php", once: true); // include 'wp-load.php'
			ctx.Include("", "wp-cron.php");             // include 'wp-cron.php'
		}
		catch
		{
			// TODO: log the exception
		}
	}

	public void Stop()
	{
		_cancel.Cancel();
	}

	public static void StartScheduler(Action<Context> startup, TimeSpan interval, string rootpath)
	{
		var scheduler = new WpCronScheduler(startup, interval, rootpath);
		_ = scheduler.Start();
	}

	private async Task Start()
	{
		while (!_cancel.IsCancellationRequested)
		{
			await Task.Delay(Interval);
			ExecuteAsync();
		}
	}
}