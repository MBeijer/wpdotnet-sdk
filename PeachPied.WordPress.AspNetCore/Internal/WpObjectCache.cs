using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

// Decorate the already initialized core cache. WordPress still owns its bootstrap
// data, cache misses, object cloning, query salts, filters and write semantics.
internal sealed class WpObjectCache : WP_Object_Cache
{
	// PHP dispatch inspects the override's parameter metadata for omitted arguments.
	private static readonly PhpValue DefaultGroup = "default";
	private static readonly PhpValue DefaultExpiry = 0;
	private static readonly PhpValue DefaultOffset = 1;
	private static readonly PhpValue Disabled = false;

	private readonly WP_Object_Cache _inner;
	private readonly IWpAppCache _cache;
	internal System.Action<string> ObserveBulkOption { get; set; }
	internal System.Action<string, long> ObserveObjectRead { get; set; }

	public WpObjectCache(Context context, WP_Object_Cache inner, IWpAppCache cache) : base(context)
	{
		_inner = inner;
		_cache = cache;
		cache_hits = PhpValue.EnsureAlias(ref inner.cache_hits).DeepCopy();
		cache_misses = PhpValue.EnsureAlias(ref inner.cache_misses).DeepCopy();
	}

	private static IntStringKey Group(PhpValue group) =>
		group.ToBoolean() ? group.ToIntStringKey() : new IntStringKey("default");

	public override PhpValue get(PhpValue key, [DefaultValue(nameof(DefaultGroup))] PhpValue group,
		[DefaultValue(nameof(Disabled))] PhpValue force, PhpAlias found = null)
	{
		key = key.GetValue();
		group = group.GetValue();
		if ((!key.IsInteger() && (!key.IsString(out var text) || string.IsNullOrWhiteSpace(text))) ||
		    (!group.IsNull && !group.IsString() && !group.IsInteger()))
			return _inner.get(key, group, force, found);

		var bucket = Group(group);
		var id = key.ToIntStringKey();
		var forced = force.ToBoolean();
		// Bulk reads also pass through get. Count hits as demand so a successful
		// prime doesn't cause the following request to forget those IDs.
		if (ObserveObjectRead is { } observe && !forced && id.IsInteger && id.Integer > 0 &&
		    bucket.String is "posts" or "post_meta" or "terms" or "term_meta" or "user_meta" or "users")
			observe(bucket.String, id.Integer);

		if (forced)
			_cache.Remove(bucket, id);
		else if (_cache.TryGet(bucket, id, out var hit))
		{
			if (found != null) found.Value = true;
			cache_hits.Alias.Value = cache_hits.ToLong() + 1;
			return hit;
		}

		found ??= PhpAlias.Create(false);
		var result = _inner.get(key, group, force, found);
		if (found.Value.ToBoolean()) _cache.Store(bucket, id, result);
		return result;
	}

	public override PhpValue get_multiple(PhpValue keys, [DefaultValue(nameof(DefaultGroup))] PhpValue group,
		[DefaultValue(nameof(Disabled))] PhpValue force)
	{
		// Core primes options through bulk lookups, bypassing the pre_option filter.
		if (ObserveBulkOption is { } observe && !force.ToBoolean() &&
		    group.GetValue().IsString(out var name) && name == "options" && keys.AsArray() is { } list)
		{
			foreach (var pair in list)
				if (pair.Value.GetValue().IsString(out var key))
					observe(key);
		}

		return base.get_multiple(keys, group, force);
	}

	private PhpValue Changed(PhpValue key, PhpValue group, PhpValue result)
	{
		if (!result.IsFalse)
			_cache.Remove(Group(group), key.ToIntStringKey());
		return result;
	}

	// Core's bulk methods dispatch each operation through these virtual methods.
	public override PhpValue add(PhpValue key, PhpValue data,
		[DefaultValue(nameof(DefaultGroup))] PhpValue group, [DefaultValue(nameof(DefaultExpiry))] PhpValue expire) =>
		Changed(key, group, _inner.add(key, data, group, expire));
	public override PhpValue set(PhpValue key, PhpValue data,
		[DefaultValue(nameof(DefaultGroup))] PhpValue group, [DefaultValue(nameof(DefaultExpiry))] PhpValue expire) =>
		Changed(key, group, _inner.set(key, data, group, expire));
	public override PhpValue replace(PhpValue key, PhpValue data,
		[DefaultValue(nameof(DefaultGroup))] PhpValue group, [DefaultValue(nameof(DefaultExpiry))] PhpValue expire) =>
		Changed(key, group, _inner.replace(key, data, group, expire));
	public override PhpValue delete(PhpValue key, [DefaultValue(nameof(DefaultGroup))] PhpValue group,
		[DefaultValue(nameof(Disabled))] PhpValue deprecated) =>
		Changed(key, group, _inner.delete(key, group, deprecated));
	public override PhpValue incr(PhpValue key, [DefaultValue(nameof(DefaultOffset))] PhpValue offset,
		[DefaultValue(nameof(DefaultGroup))] PhpValue group) =>
		Changed(key, group, _inner.incr(key, offset, group));
	public override PhpValue decr(PhpValue key, [DefaultValue(nameof(DefaultOffset))] PhpValue offset,
		[DefaultValue(nameof(DefaultGroup))] PhpValue group) =>
		Changed(key, group, _inner.decr(key, offset, group));

	private PhpValue ResetReads(PhpValue result)
	{
		_cache.Invalidate();
		return result;
	}

	public override PhpValue flush() => ResetReads(_inner.flush());
	public override PhpValue flush_group(PhpValue group) => ResetReads(_inner.flush_group(group));
	[System.Obsolete("Use switch_to_blog instead.")]
	public override PhpValue reset() => ResetReads(_inner.reset());
	public override PhpValue switch_to_blog(PhpValue id) => ResetReads(_inner.switch_to_blog(id));
	public override PhpValue add_global_groups(PhpValue groups) => ResetReads(_inner.add_global_groups(groups));
	public override PhpValue stats() => _inner.stats();
	public override PhpValue __get(PhpValue name) => _inner.__get(name);
	public override PhpValue __isset(PhpValue name) => _inner.__isset(name);
	public override PhpValue __set(PhpValue name, PhpValue value) => ResetReads(_inner.__set(name, value));
	public override PhpValue __unset(PhpValue name) => ResetReads(_inner.__unset(name));
}
