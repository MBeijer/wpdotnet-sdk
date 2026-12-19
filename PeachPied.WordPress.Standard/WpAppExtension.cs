#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>Delegate for "the_content" filter.</summary>
public delegate string the_content_filter(string content);

/// <summary>Delegate for "the_title" filter.</summary>
public delegate string the_title_filter(string title, int post_id);

/// <summary>Delegate for "the_permalink" filter.</summary>
public delegate string the_permalink_filter(string link, int post_id);

/// <summary>Delegate to handle shortcode, used in "add_shortcode" function.</summary>
/// <param name="attrs">Given dictionary of attributes used in shortcode.</param>
/// <param name="content">Content of the shortcode if any.</param>
/// <param name="shortcode_tag">Shortcode tag itself.</param>
/// <returns>Text to be inserted instead of the shortcode in post.</returns>
public delegate string shortcode_handler(IDictionary<IntStringKey, PhpValue> attrs, string content, string shortcode_tag);

/// <summary>
/// Provides extension functions to <see cref="WpApp"/> instances.
/// </summary>
[PhpHidden]
public static class WpAppExtension
{
	/// <param name="app">WP app.</param>
	extension(WpApp app)
	{
		/// <summary>
		/// Gets WordPress version string.
		/// </summary>
		public string GetVersion()
			=> app.Context.Globals["wp_version"].ToString();

		/// <summary>
		/// Gets site url value.
		/// </summary>
		public string GetSiteUrl(string path = "", string? scheme = null)
			=> app.Context.Call("site_url", path, scheme).ToString();

		/// <summary>
		/// Registers <c>the_content</c> filter.
		/// </summary>
		public void FilterContent(the_content_filter filter)
			=> app.AddFilter("the_content", filter);

		/// <summary>
		/// Registers <c>the_title</c> filter.
		/// </summary>
		public void FilterTitle(the_title_filter filter)
			=> app.AddFilter("the_title", filter);

		/// <summary>
		/// Registers <c>the_permalink</c> filter.
		/// </summary>
		public void FilterPermalink(the_permalink_filter filter)
			=> app.AddFilter("the_permalink", filter);

		/// <summary>
		/// Hooks onto <c>rightnow_end</c> action to provide additional content to the dashboard summary box.
		/// </summary>
		public void DashboardRightNow(Action<TextWriter> htmlwriter) =>
			app.AddFilter(
				"rightnow_end",
				new Action<Context>(ctx => htmlwriter(ctx.Output)));

		/// <summary>
		/// Hooks onto <c>wp_dashboard_setup</c> and registers <c>dashboard_widget</c> through <c>wp_add_dashboard_widget</c> API call.
		/// </summary>
		public void DashboardWidget(string widget_id, string widget_name, Action<TextWriter> htmlwriter) =>
			app.AddFilter(
				"wp_dashboard_setup",
				new Action(() => app.Context.Call("wp_add_dashboard_widget",
				                                  (PhpValue)widget_id, (PhpValue)widget_name, PhpValue.FromClass(new Action(() => htmlwriter(app.Context.Output))))));

		/// <summary>
		/// Adds meta data to a user.
		/// </summary>
		public bool AddUserMeta(int userid, string metakey, PhpValue metavalue, bool unique = false) =>
			app.Context
			   .Call("add_user_meta", userid, (PhpValue)metakey, metavalue, unique)
			   .IsInteger();

		/// <summary>
		/// Retrieve user meta field for a user.
		/// </summary>
		/// <returns>
		/// Will be an array if <paramref name="single"/> is <c>false</c>.
		/// Will be value of meta data field if <paramref name="single"/> is <c>true</c>.
		/// </returns>
		public PhpValue GetUserMeta(int userId, string metaKey, bool single = false)
			=> app.GetMetaData("user", userId, metaKey, single);

		/// <summary>
		/// Retrieve metadata for the specified object.
		/// </summary>
		/// <returns>
		/// Will be an array if <paramref name="single"/> is <c>false</c>.
		/// Will be value of meta data field if <paramref name="single"/> is <c>true</c>.
		/// </returns>
		public PhpValue GetMetaData(string metaType, int objectId, string metaKey, bool single = false)
			=> app.Context.Call("get_metadata", metaType, objectId, metaKey, single);

		/// <summary>
		/// Retrieves an option value based on an option name.
		/// </summary>
		public PhpValue GetOption(string option, PhpValue @default = default/*NULL*/)
			=> app.Context.Call("get_option", option, @default);

		/// <summary>
		/// Updates the value of an option that was already added.
		/// </summary>
		public bool UpdateOption(string option, PhpValue value)
			=> (bool)app.Context.Call("update_option", option, value);

		/// <summary>
		/// Gets <c>admin_email</c> option (Administrator email).
		/// </summary>
		public string? GetAdminEmail()
			=> app.GetOption("admin_email").IsString(out var email) ? email : null;

		/// <summary>
		/// Registers ajax hook.
		/// </summary>
		/// <param name="action">Name of the ajax action. Internally it will be prefixed with "wp_ajax_{<paramref name="action"/>}".</param>
		/// <param name="callback">The callback handler.</param>
		public void AddAjaxAction(string action, Func<string> callback) =>
			app.AddFilter("wp_ajax_" + action, new Action(() =>
			{
				app.Context.Echo(callback());
				app.Context.Call("wp_die");
			}));

		/// <summary>
		/// Registers .js script to be enqueued.
		/// </summary>
		/// <param name="handle">Name of the script. Should be unique.</param>
		/// <param name="src">
		/// Full URL of the script, or path of the script relative to the WordPress root directory.
		/// Default: ''
		/// </param>
		/// <param name="in_footer">Enqueue the script to footer instead of header.</param>
		public void EnqueueScript(string handle, string src, bool in_footer = false)
			=> app.Context.Call("wp_enqueue_script", handle, src, PhpArray.NewEmpty(), PhpValue.False, in_footer); // wp_enqueue_script( string $handle, string $src = '', string[] $deps = array(), string|bool|null $ver = false, bool $in_footer = false )

		/// <summary>
		/// Registers .css style to be enqueued.
		/// </summary>
		/// <param name="handle">Name of the style. Should be unique.</param>
		/// <param name="src">
		/// Full URL of the style, or path of the style relative to the WordPress root directory.
		/// Default: ''
		/// </param>
		public void EnqueueStyle(string handle, string src)
			=> app.Context.Call("wp_enqueue_style", handle, src); // wp_enqueue_style( 'style-name', get_stylesheet_uri() );

		/// <summary>
		/// <c>wp_enqueue_scripts</c> hook.
		/// The callback is responsible for enqueuing .js and .css files through <see cref="EnqueueScript"/> and <see cref="EnqueueStyle"/>.
		/// </summary>
		public void EnqueueScripts(Action callback)
			=> app.AddFilter("wp_enqueue_scripts", callback);

		/// <summary>
		/// Registers 'admin_init' hook.
		/// </summary>
		public void OnAdminInit(Action action)
			=> app.AddFilter("admin_init", action);

		/// <summary>
		/// Registers 'admin_menu' hook.
		/// </summary>
		public void AdminMenu(Action action)
			=> app.AddFilter("admin_menu", action);

		/// <summary>
		/// Registers 'admin_notices' callback.
		/// </summary>
		/// <param name="callback">Delegate that returns the notices HTML code.</param>
		public void AdminNotices(Func<string> callback)
			=> app.AddFilter("admin_notices", new Action(() => app.Context.Echo(callback())));

		/// <summary>
		/// Registers 'add_management_page' callback.
		/// </summary>
		public string? AddManagementPage(string pageTitle, string menuTitle, string capability, string slug, Action<TextWriter> callback, int? position = null)
		{
			var hook = app.Context.Call("add_management_page", pageTitle, menuTitle, capability, slug, new Action(() =>
			{
				callback(app.Context.Output);

			}), position.HasValue ? position.Value : PhpValue.Null);

			if (hook.IsFalse)
			{
				return null;
			}

			return hook.ToString();
		}

		/// <summary>
		/// Registers 'wp_footer' callback.
		/// </summary>
		public void Footer(Action<TextWriter> callback, long priority = 100) =>
			app.AddFilter("wp_footer", new Action(() =>
			{
				callback(app.Context.Output);
			}), priority);

		/// <summary>
		/// Registers 'admin_footer_text' callback.
		/// </summary>
		public void AdminFooterText(Action<TextWriter> callback, long priority = 100) =>
			app.AddFilter("admin_footer_text", new Action(() =>
			{
				callback(app.Context.Output);
			}), priority);
	}
}