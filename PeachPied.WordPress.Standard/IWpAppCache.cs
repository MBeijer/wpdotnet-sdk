using System;
using Pchp.Core;

namespace PeachPied.WordPress.Standard;

/// <summary>Request-local storage shared by the WordPress object cache and the C# bridge.</summary>
public interface IWpAppCache
{
	/// <summary>Read a derived bridge value, discarding the fill if WordPress writes during the read.</summary>
	PhpValue Read(object key, Func<PhpValue> load);

	/// <summary>Look up a raw WordPress cache entry. A stored false is a hit.</summary>
	bool TryGet(IntStringKey group, IntStringKey key, out PhpValue value);

	/// <summary>Remember a successful raw read for subsequent PHP and C# calls.</summary>
	void Store(IntStringKey group, IntStringKey key, PhpValue value);

	/// <summary>Forget a changed raw entry and invalidate derived reads.</summary>
	void Remove(IntStringKey group, IntStringKey key);

	/// <summary>Invalidate all request reads.</summary>
	void Invalidate();
}
