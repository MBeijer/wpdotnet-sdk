using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal static class EnumerationExtensions
{
	extension<T>(IEnumerable<T> collection)
	{
		/// <summary>
		/// Gets value indicating whether the enumeration is null or empty for sure.
		/// </summary>
		public bool IsEmpty()
		{
			return collection == null || ((collection is ICollection col) && col.Count == 0);
		}

		/// <summary>
		/// Safely concatenates two enumerations. They both can be <c>null</c>.
		/// The method always returns non-null object.
		/// </summary>
		public IEnumerable<T>/*!*/ConcatSafe(IEnumerable<T> collection2)
		{
			if (collection2.IsEmpty())
			{
				return collection ?? [];
			}

			if (collection.IsEmpty())
			{
				return collection2;
			}

			return collection.Concat(collection2);
		}
	}

	/// <summary>
	/// Creates array with concatenation of given item and an enumeration.
	/// </summary>
	public static T[]/*!*/ArrayConcat<T>(this T item, IEnumerable<T> enumeration)
	{
		if (enumeration.IsEmpty())
		{
			return [item];
		}

		T[] result;

		if (enumeration is ICollection collection)
		{
			result    = new T[1 + collection.Count];
			result[0] = item;
			collection.CopyTo(result, 1);
		}
		else
		{
			List<T> list =
			[
				item,
				.. enumeration,
			];
			result = [.. list];
		}

		return result;
	}
}