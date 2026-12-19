using System;
using Microsoft.Extensions.Caching.Memory;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>Uses a dedicated, bounded memory cache disposed by the request scope.</summary>
public sealed class WpAppCache : IWpAppCache
{
	private readonly IMemoryCache _memory;
	private object _generation = new();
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
		var entry = (_generation, Revision: _revision, key);
		if (_memory.TryGetValue(entry, out PhpValue cached))
			return cached.DeepCopy();

		var result = load();
		if (entry.Revision == _revision)
			Remember(entry, result);
		return result;
	}

	/// <inheritdoc/>
	public bool TryGet(IntStringKey group, IntStringKey key, out PhpValue value)
	{
		if (!_memory.TryGetValue((_generation, group, key), out value)) return false;
		value = value.DeepCopy();
		return true;
	}

	/// <inheritdoc/>
	public void Store(IntStringKey group, IntStringKey key, PhpValue value) =>
		Remember((_generation, group, key), value);

	private void Remember(object key, PhpValue value)
	{
		// Native WordPress clones objects on read. Leave those, aliases and mutable strings to it.
		if (value.TypeCode is PhpTypeCode.PhpArray or PhpTypeCode.String or PhpTypeCode.Long
		    or PhpTypeCode.Double or PhpTypeCode.Boolean or PhpTypeCode.Null)
			_memory.Set(key, value.DeepCopy(), new MemoryCacheEntryOptions().SetSize(1));
	}

	/// <inheritdoc/>
	public void Remove(IntStringKey group, IntStringKey key)
	{
		_revision++;
		_memory.Remove((_generation, group, key));
	}

	/// <inheritdoc/>
	public void Invalidate()
	{
		_revision++;
		_generation = new object();
	}
}
