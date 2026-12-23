using System.Collections;

namespace VisionSimulator.Core.Hmi;

/// <summary>An immutable list compared by content.</summary>
/// <remarks>
/// [PERFORMANCE]
/// The view redraws the display only when the snapshot has changed. A record with a plain list would always be "different",
/// because lists are compared by reference.
/// </remarks>
public sealed class EquatableCollection<T> : IReadOnlyList<T>, IEquatable<EquatableCollection<T>>
{
    private readonly T[] _items;

    public EquatableCollection(IEnumerable<T> items) => _items = [.. items];

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    public bool Equals(EquatableCollection<T>? other) =>
        ReferenceEquals(this, other) || (other is not null && _items.AsSpan().SequenceEqual(other._items, EqualityComparer<T>.Default));

    public override bool Equals(object? obj) => Equals(obj as EquatableCollection<T>);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}
