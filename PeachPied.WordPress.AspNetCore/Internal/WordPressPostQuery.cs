using System;
using System.Collections.Generic;
using Pchp.Core;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed class WordPressPostQuery : IWordPressPostQuery
{
	private readonly Dictionary<WP_Query, Action<PhpArray>> _pending = new(ReferenceEqualityComparer.Instance);
	private bool _listening;

	public PhpValue Execute(WpApp app, WP_Query query, Action<PhpArray> onLoaded = null)
	{
		_pending.Remove(query);
		if (onLoaded != null)
		{
			if (!_listening)
			{
				app.AddFilter("posts_results", (Func<PhpValue, WP_Query, PhpValue>)OnResults, int.MinValue, 2);
				_listening = true;
			}

			_pending[query] = onLoaded;
		}

		// Null from posts_pre_query continues through WordPress's own cache and database.
		return PhpValue.Null;
	}

	private PhpValue OnResults(PhpValue posts, WP_Query query)
	{
		if (_pending.Remove(query, out var loaded) && posts.AsArray() is { } rows)
			loaded(rows);

		return posts;
	}
}
