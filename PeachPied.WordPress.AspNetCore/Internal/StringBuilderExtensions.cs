using System.Text;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal static class StringBuilderExtensions
{
	internal static StringBuilder AppendUpperInvariant(this StringBuilder builder, string value)
	{
		if (string.IsNullOrEmpty(value)) return builder;

		builder.EnsureCapacity(builder.Length + value.Length);
		foreach (var t in value)
		{
			builder.Append(char.ToUpperInvariant(t));
		}

		return builder;
	}
}