namespace PeachPied.WordPress.AspNetCore.Internal;

internal readonly record struct PostQueryKey(long Generation, string Host, string Sql);
