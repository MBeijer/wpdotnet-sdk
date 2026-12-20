using System;
using System.Collections.Generic;
using System.Linq;
using Pchp.Core;
using Pchp.Core.Reflection;
using Pchp.Core.Utilities;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>Load recurring options alongside WordPress's autoloaded options on the first cold read.</summary>
internal static class WpOptionBatch
{
	private const string Hook = "pre_wp_load_alloptions";

	internal static void Register(Context context, string[] names)
	{
		// WordPress normalizes preinitialized callbacks when plugin.php loads.
		// Leave installations with their own bootstrap hooks alone.
		if (!context.Globals["wp_filter"].IsNull || names.Length == 0 ||
		    Array.Exists(names, name => name is "alloptions" or "notoptions")) return;
		Func<PhpValue, PhpValue, PhpValue> callback = null;
		callback = (prior, force) =>
		{
			var removed = context.Call("remove_filter", Hook, PhpValue.FromClass(callback), 0);
			if (removed.ToBoolean() && prior.IsNull && !force.ToBoolean()) Prime(context, names);
			// WordPress still reads the cache and applies its ordinary filters.
			return prior;
		};
		var entry = new PhpArray { ["function"] = PhpValue.FromClass(callback), ["accepted_args"] = 2 };
		context.Globals["wp_filter"] = new PhpArray { [Hook] = new PhpArray { new PhpArray { entry } } };
	}

	private static void Prime(Context context, string[] names)
	{
		if (Enabled("WP_ADMIN") || Enabled("WP_SETUP_CONFIG") || Enabled("MULTISITE") ||
		    context.Globals["wpdb"].AsObject() is not wpdb db || db.GetType() != typeof(wpdb) ||
		    !db.options.IsString(out var table) || string.IsNullOrEmpty(table) ||
		    context.Globals["wp_object_cache"].AsObject() is not WP_Object_Cache cache ||
		    cache.GetType() != typeof(WP_Object_Cache) ||
		    cache.__get("cache").AsArray() is not { } groups || groups.ContainsKey("options") ||
		    !WpPostPriming.AllowsBatch(context, db) ||
		    context.Globals["wp_filter"].AsArray() is not { } hooks ||
		    hooks.ContainsKey(Hook) || hooks.ContainsKey("pre_cache_alloptions") ||
		    hooks.ContainsKey("alloptions") || hooks.ContainsKey("wp_autoload_values_to_autoload") ||
		    context.Call("wp_installing").ToBoolean() || context.Call("is_multisite").ToBoolean() ||
		    context.Call("wp_using_ext_object_cache").ToBoolean() ||
		    context.Call("wp_suspend_cache_addition").ToBoolean() ||
		    context.Call("wp_autoload_values_to_autoload").AsArray() is not { Count: > 0 } flags)
			return;

		// Keep the two index lookups independent. Return the actual names of
		// matching autoloaded options twice, but transfer their values only once.
		var values = Placeholders(flags.Count);
		var sql = $"SELECT option_name, option_value, 1 AS is_auto FROM %i WHERE autoload IN ({values}) " +
		          $"UNION ALL SELECT option_name, IF(autoload IN ({values}), NULL, option_value), 0 " +
		          $"FROM %i WHERE option_name IN ({Placeholders(names.Length)})";
		var args = new PhpArray(2 + names.Length + 2 * flags.Count) { db.options };
		foreach (var pair in flags) args.Add(pair.Value);
		foreach (var pair in flags) args.Add(pair.Value);
		args.Add(db.options);
		foreach (var name in names) args.Add(name);

		var prepared = db.prepare(sql, args);
		if (prepared.IsFalse) return;
		var rows = db.get_results(prepared, "OBJECT").AsArray();
		if (db.last_error.ToBoolean() || !Split(rows, names, out var all, out var extra, out var missing)) return;

		// Leave core's fallback intact for installations with no autoloaded rows.
		if (!context.Call("wp_cache_add", "alloptions", all, "options").ToBoolean()) return;
		if (extra.Count != 0) context.Call("wp_cache_add_multiple", extra, "options");
		if (missing.Count != 0) context.Call("wp_cache_add", "notoptions", missing, "options");

		bool Enabled(string name) => context.TryGetConstant(name, out var value) && value.ToBoolean();
	}

	private static string Placeholders(int count) => string.Join(',', Enumerable.Repeat("%s", count));

	internal static bool Split(PhpArray rows, string[] names, out PhpArray all, out PhpArray extra, out PhpArray missing)
	{
		all = extra = missing = null;
		if (rows is not { Count: > 0 }) return false;
		all = new PhpArray(rows.Count);
		extra = new PhpArray();
		var pending = new HashSet<string>(names, StringComparer.Ordinal);
		foreach (var item in rows)
		{
			if (item.Value.AsObject() is not stdClass record ||
			    record.GetRuntimeFields() is not { Count: 3 } fields ||
			    !fields["option_name"].IsString(out var name) || !fields.ContainsKey("option_value") ||
			    fields["is_auto"].ToString() is not ("0" or "1")) return false;
			var key = fields["option_name"].ToIntStringKey();
			if (fields["is_auto"].ToBoolean()) all[key] = fields["option_value"];
			else
			{
				// Don't mark a differently cased or accented database match absent.
				if (!pending.Remove(name)) return false;
				if (!fields["option_value"].IsNull) extra[key] = fields["option_value"];
			}
		}
		if (all.Count == 0) return false;
		missing = new PhpArray(pending.Count);
		foreach (var name in pending) missing[((PhpValue)name).ToIntStringKey()] = true;
		return true;
	}
}
