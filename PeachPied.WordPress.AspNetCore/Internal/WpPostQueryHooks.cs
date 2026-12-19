using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Pchp.Core;
using Peachpie.AspNetCore.Web;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class WpPostQueryHooks(WordPressConfig options) : IWpPlugin
{
	private static readonly string[] ChangeHooks =
	[
		"save_post", "clean_post_cache", "deleted_post", "clean_term_cache",
		"wp_insert_comment", "edit_comment", "trashed_comment", "spammed_comment",
		"transition_comment_status", "deleted_comment",
		"activate_plugin", "deactivate_plugin", "switch_theme"
	];

	private readonly PostQueryCache _cache = new(options.PostCacheDurations);

	public ValueTask ConfigureAsync(WpApp app, CancellationToken token)
	{
		var context = app.Context;
		// Cron can change posts too, even though it never consumes public snapshots.
		if (_cache.Enabled)
		{
			var changed = false;
			Action invalidate = () =>
			{
				_cache.Invalidate();
				if (changed) return;

				// Metadata may be written after save_post. Discard reads made mid-update.
				changed = true;
				context.RegisterShutdownCallback(_ => _cache.Invalidate());
			};

			foreach (var hook in ChangeHooks)
				app.AddFilter(hook, invalidate, accepted_args: 0);
		}

		if (!context.IsWebApplication) return ValueTask.CompletedTask;
		var http = context.GetHttpContext();
		var service = http.RequestServices.GetRequiredService<IWordPressPostQuery>();
		if (_cache.Enabled)
		{
			var request = http.Request;
			if (HttpMethods.IsGet(request.Method) && !request.QueryString.HasValue &&
			    !request.Headers.ContainsKey("Cookie") && !request.Headers.ContainsKey("Authorization") &&
			    !request.Headers.ContainsKey("Cache-Control") && !request.Headers.ContainsKey("Pragma") &&
			    !http.User.Identities.Any(identity => identity.IsAuthenticated) &&
			    !Enabled("WP_ADMIN") && !Enabled("MULTISITE") && !Enabled("WP_INSTALLING") && !Enabled("WP_SETUP_CONFIG"))
				context.SetProperty(_cache);
		}

		app.AddFilter("posts_pre_query", new Func<PhpValue, WP_Query, PhpValue>((posts, query) =>
			posts.IsNull ? service.Execute(app, query) : posts), int.MaxValue, 2);
		return ValueTask.CompletedTask;

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();
	}
}
