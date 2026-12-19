using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pchp.Core;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Batch recurring public post reads into WordPress's request-local object cache.</summary>
internal sealed class WpPostPriming : IWpPlugin
{
	private const int MaxIds = 64;
	private readonly WpLookupHistory<long> _history = new();

	public ValueTask ConfigureAsync(WpApp app, CancellationToken token)
	{
		var context = app.Context;
		if (!context.IsWebApplication || Enabled("WP_ADMIN") || Enabled("MULTISITE") ||
		    Enabled("WP_INSTALLING") || Enabled("WP_SETUP_CONFIG"))
			return ValueTask.CompletedTask;

		var requested = new HashSet<long>();
		var common = _history.Observe(context, context.GetHttpContext(), requested);
		if (common == null) return ValueTask.CompletedTask;

		app.AddFilter("template_redirect", new Action(() =>
		{
			if (context.GetDeclaredFunction("is_user_logged_in") is not { } loggedIn || loggedIn.Invoke(context, null).ToBoolean() ||
			    context.GetDeclaredFunction("wp_using_ext_object_cache") is not { } external || external.Invoke(context, null).ToBoolean() ||
			    context.GetDeclaredFunction("_prime_post_caches") is not { } prime)
				return;

			if (common.Length > 1)
			{
				var ids = new PhpArray(common.Length);
				foreach (var id in common) ids.Add((PhpValue)id);
				prime.Invoke(context, null, ids, false, true);
			}

			// Observe actual reads, including hits. Priming itself must never count as demand.
			app.AddFilter("get_post_metadata", new Func<PhpValue, long, PhpValue>((value, id) =>
			{
				if (value.IsNull && id > 0 && requested.Count < MaxIds)
					requested.Add(id);
				return value;
			}), int.MaxValue, 2);
		}), 0, 0);
		return ValueTask.CompletedTask;

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();
	}
}
