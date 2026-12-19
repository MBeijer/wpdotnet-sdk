using System;
using System.Collections.Generic;
using Microsoft.Extensions.Caching.Memory;

namespace PeachPied.WordPress.AspNetCore.Internal;

// One store per WordPress installation, shared by its site and admin middleware.
internal sealed class PostQueryCache(IReadOnlyDictionary<string, TimeSpan> durations)
{
	private long _generation;
	public long Generation => System.Threading.Volatile.Read(ref _generation);
	public void Invalidate() => System.Threading.Interlocked.Increment(ref _generation);
	public bool Enabled => durations.Count > 0;
	public TimeSpan Lifetime(string postType) => durations.GetValueOrDefault(postType);
	public MemoryCache Entries { get; } = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });
}
