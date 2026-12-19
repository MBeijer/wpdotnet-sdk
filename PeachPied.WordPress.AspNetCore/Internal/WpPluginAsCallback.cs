using System;
using System.Threading;
using System.Threading.Tasks;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class WpPluginAsCallback(Action<WpApp> configure) : IWpPlugin
{
	private Action<WpApp> Configure { get; } = configure ?? throw new ArgumentNullException(nameof(configure));

	ValueTask IWpPlugin.ConfigureAsync(WpApp app, CancellationToken token)
	{
		Configure(app);
		return ValueTask.CompletedTask;
	}
}