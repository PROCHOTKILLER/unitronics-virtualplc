namespace System.Runtime.CompilerServices;

/// <summary>Lets the compiler translate <c>array[from..to]</c>; .NET Framework has the class, but not this method.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// This class hides the one of .NET Framework in the whole assembly. Constant arrays are then filled element by element
/// instead of from a data block, which matters only for very large tables.
/// </remarks>
[Microsoft.CodeAnalysis.Embedded]
internal static class RuntimeHelpers
{
    public static T[] GetSubArray<T>(T[] array, Range range)
    {
        var start = range.Start.GetOffset(array.Length);
        var end = range.End.GetOffset(array.Length);
        if (start < 0 || end < start || end > array.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(range));
        }

        var result = new T[end - start];
        Array.Copy(array, start, result, 0, result.Length);
        return result;
    }
}
