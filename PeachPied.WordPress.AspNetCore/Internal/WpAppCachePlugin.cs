using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class WpAppCachePlugin : IWpPlugin
{
	public ValueTask ConfigureAsync(WpApp app, CancellationToken token)
	{
		var context = app.Context;
		if (context.IsWebApplication)
			app.UseSharedObjectCache(context.GetHttpContext().RequestServices.GetRequiredService<IWpAppCache>());

		return ValueTask.CompletedTask;
	}
}
