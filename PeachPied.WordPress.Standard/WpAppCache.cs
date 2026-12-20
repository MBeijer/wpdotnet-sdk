using System;
using Microsoft.Extensions.Caching.Memory;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>Uses a dedicated, bounded memory cache disposed by the request scope.</summary>
public sealed class WpAppCache : IWpAppCache
{
	private readonly IMemoryCache _memory;
	private readonly object _owner = new();
	private sealed record RawKey(object Owner, IntStringKey Group, IntStringKey Key);
	private readonly RawKey[] _keys = new RawKey[128];
	private long _generation;
	private readonly record struct Entry(long Version, PhpValue Value);
	private long _revision;

	/// <summary>Attach invalidation even on PHP requests which never resolve the theme.</summary>
	public WpAppCache(IWpApp app, IMemoryCache memory)
	{
		ArgumentNullException.ThrowIfNull(app);
		_memory = memory ?? throw new ArgumentNullException(nameof(memory));
		Action invalidate = Invalidate;
		foreach (var hook in new[]
		{
			"added_option", "updated_option", "deleted_option", "switch_blog", "switch_theme",
			"change_locale", "set_current_user", "clean_post_cache", "clean_term_cache", "clean_comment_cache",
			"added_post_meta", "updated_post_meta", "deleted_post_meta",
			"added_term_meta", "updated_term_meta", "deleted_term_meta",
			"added_comment_meta", "updated_comment_meta", "deleted_comment_meta"
		})
			app.AddFilter(hook, invalidate, int.MinValue, 0);
	}

	/// <inheritdoc/>
	public PhpValue Read(object key, Func<PhpValue> load)
	{
		// Refill the same slot after a write. Putting revision numbers in keys
		// leaves obsolete entries competing for the request's bounded capacity.
		var revision = _revision;
		object slot = (_owner, key);
		if (_memory.TryGetValue(slot, out Entry cached) && cached.Version == revision)
			return cached.Value.DeepCopy();

		var result = load();
		if (revision == _revision)
			Remember(slot, revision, result);
		return result;
	}

	// IMemoryCache takes object keys. Reuse frequently requested keys without
	// retaining values or growing with the number of distinct IDs in a request.
	private RawKey Slot(IntStringKey group, IntStringKey key)
	{
		var index = HashCode.Combine(group, key) & (_keys.Length - 1);
		var slot = _keys[index];
		if (slot != null && slot.Group.Equals(group) && slot.Key.Equals(key)) return slot;
		return _keys[index] = new RawKey(_owner, group, key);
	}

	/// <inheritdoc/>
	public bool TryGet(IntStringKey group, IntStringKey key, out PhpValue value)
	{
		if (!_memory.TryGetValue(Slot(group, key), out Entry cached) || cached.Version != _generation)
		{
			value = default;
			return false;
		}
		value = cached.Value.DeepCopy();
		return true;
	}

	/// <inheritdoc/>
	public void Store(IntStringKey group, IntStringKey key, PhpValue value) =>
		Remember(Slot(group, key), _generation, value);

	private void Remember(object key, long version, PhpValue value)
	{
		// Native WordPress clones objects on read. Leave those, aliases and mutable strings to it.
		if (value.TypeCode is PhpTypeCode.PhpArray or PhpTypeCode.String or PhpTypeCode.Long
		    or PhpTypeCode.Double or PhpTypeCode.Boolean or PhpTypeCode.Null)
		{
			using var entry = _memory.CreateEntry(key);
			entry.Size = 1;
			entry.Value = new Entry(version, value.DeepCopy());
		}
	}

	/// <inheritdoc/>
	public void Remove(IntStringKey group, IntStringKey key)
	{
		_revision++;
		_memory.Remove(Slot(group, key));
	}

	/// <inheritdoc/>
	public void Invalidate()
	{
		_revision++;
		_generation++;
	}
}
