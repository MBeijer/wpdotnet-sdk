using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class ViewsAsShortcodesPlugin(IViewComponentDescriptorCollectionProvider viewsProvider) : IWpPlugin, IWpPluginProvider // TODO
{
	ValueTask IWpPlugin.ConfigureAsync(WpApp app, CancellationToken token)
	{
		if (viewsProvider == null) return ValueTask.CompletedTask;

		foreach (var item in viewsProvider.ViewComponents.Items)
		{

		}

		return ValueTask.CompletedTask;
	}

	IEnumerable<IWpPlugin> IWpPluginProvider.GetPlugins(IServiceProvider provider, string wpRootPath) => [this];
}