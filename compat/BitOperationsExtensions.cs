using System.Numerics;

namespace Polyfills;

/// <summary>A separate class, because the signature is the same as <c>uint.RotateLeft</c> in <see cref="CompatExtensions"/>.</summary>
[Microsoft.CodeAnalysis.Embedded]
internal static class BitOperationsExtensions
{
    extension(BitOperations)
    {
        public static uint RotateLeft(uint value, int offset) => uint.RotateLeft(value, offset);
    }
}
