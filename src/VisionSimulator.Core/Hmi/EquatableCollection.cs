using System.Collections;

namespace VisionSimulator.Core.Hmi;

/// <summary>Niezmienna lista porównywana według zawartości.</summary>
/// <remarks>
/// [OPTYMALIZACJA WYDAJNOŚCI (PERFORMANCE)]
/// Widok przerysowuje ekran tylko wtedy, gdy migawka się zmieniła. Rekord ze zwykłą listą byłby zawsze „inny”, bo listy
/// porównują się przez referencję.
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
