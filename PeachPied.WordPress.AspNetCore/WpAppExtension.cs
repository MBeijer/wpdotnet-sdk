#nullable enable

using System;
using System.Collections.Generic;
using Pchp.Core;
using Peachpie.AspNetCore.Mvc;
using PeachPied.WordPress.Standard;
using PeachPied.WordPress.AspNetCore.Internal;

namespace PeachPied.WordPress.AspNetCore;

/// <summary>
/// Provides extension functions to <see cref="WpApp"/> instances.
/// </summary>
[PhpHidden]
public static class WpAppExtension
{
	/// <param name="app">WordPress request instance.</param>
	extension(WpApp app)
	{
		/// <summary>Share raw reads with the current request's built-in, single-site object cache.</summary>
		public bool UseSharedObjectCache(IWpAppCache cache)
		{
			ArgumentNullException.ThrowIfNull(cache);
			var context = app.Context;
			var globals = context.Globals;
			if (globals["_wp_using_ext_object_cache"].ToBoolean() ||
			    globals["wp_object_cache"].AsObject() is not WP_Object_Cache original ||
			    original.GetType() != typeof(WP_Object_Cache) ||
			    context.GetDeclaredFunction("is_multisite") is not { } multisite || multisite.Invoke(context, null).ToBoolean())
				return false;

			globals.SetItemValue((IntStringKey)"wp_object_cache", PhpValue.FromClass(new WpObjectCache(context, original, cache)));
			return true;
		}

		/// <summary>
		/// Register shortcode that renders shared partial view (<c>.cshtml</c> file).
		/// <br/>
		/// Shortcode can be used in WordPress in form <c>[viewName]</c>.
		/// </summary>
		/// <param name="viewName">Name of the shared partial view. Also name of the registered shortcode.</param>
		/// <param name="shortCodeName">Name for the short code.</param>
		/// <param name="viewModelFact">Optional function that provides model for the view. The input parameter is a dictionary of shortcode arguments provided by WordPress.</param>
		public void RegisterPartialViewAsShortcode(
			string viewName,
			string shortCodeName,
			Func<IDictionary<IntStringKey, PhpValue>, object?>? viewModelFact = null)
		{
			if (viewName == null)
			{
				throw new ArgumentNullException(nameof(viewName));
			}

			//
			app.AddShortcode(shortCodeName ?? viewName, new shortcode_handler((attrs, _, _) =>
			{
				//
				var viewModel = viewModelFact?.Invoke(attrs);

				return app.Context.Partial(viewName, viewModel);
			}));
		}

		/// <summary>
		/// Register shortcode that renders shared partial view (<c>.cshtml</c> file).
		/// <br/>
		/// Shortcode can be used in WordPress in form <c>[viewName]</c>.
		/// </summary>
		/// <param name="viewName">Name of the shared partial view. Also name of the registered shortcode.</param>
		/// <param name="viewModelFact">Optional function that provides model for the view. The input parameter is a dictionary of shortcode arguments provided by WordPress.</param>
		public void RegisterPartialViewAsShortcode(
			string viewName,
			Func<IDictionary<IntStringKey, PhpValue>, object?>? viewModelFact = null)
		{
			if (viewName == null)
			{
				throw new ArgumentNullException(nameof(viewName));
			}

			app.RegisterPartialViewAsShortcode(
				viewName,
				shortCodeName: viewName.Replace('/', '_').Replace('\\', '_'),
				viewModelFact: viewModelFact
			);
		}
	}
}