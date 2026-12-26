namespace System;

/// <summary>The part of <c>System.HashCode</c> that the program uses; the values are valid only inside one process.</summary>
[Microsoft.CodeAnalysis.Embedded]
internal struct HashCode
{
    private int _value;

    public void Add<T>(T value) => _value = unchecked((_value * 31) + (value?.GetHashCode() ?? 0));

    public readonly int ToHashCode() => _value;
}
