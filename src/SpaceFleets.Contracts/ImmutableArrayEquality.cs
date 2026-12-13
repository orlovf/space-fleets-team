using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

internal static class ImmutableArrayEquality
{
    internal static bool ContentEquals<T>(this ImmutableArray<T> items, ImmutableArray<T> other)
        where T : IEquatable<T> =>
        items.IsDefault == other.IsDefault && items.AsSpan().SequenceEqual(other.AsSpan());

    internal static int GetContentHashCode<T>(this ImmutableArray<T> items)
    {
        var hash = new HashCode();
        hash.Add(items.IsDefault);
        foreach (var item in items.AsSpan())
        {
            hash.Add(item);
        }
        return hash.ToHashCode();
    }
}
