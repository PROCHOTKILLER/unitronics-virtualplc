using System.Text;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Hmi;

/// <summary>ASCII text kept in a vector of controller registers.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Each register byte is one character (code page 1250), least significant byte first: MI holds 2 characters, ML and DW hold
/// 4 each. The text ends after the given number of characters or at a zero byte.
/// </remarks>
public static class HmiAsciiText
{
    private const int BitsPerByte = 8;

    private static readonly Encoding TextEncoding =
        CodePagesEncodingProvider.Instance.GetEncoding(1250, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)
        ?? Encoding.Latin1;

    /// <summary>
    /// Reads the text from the vector. The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>The text, or null when the vector is not in memory or does not consist of MI, ML or DW registers.</returns>
    public static string? Read(PlcMemory memory, HmiAsciiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryGetVector(memory, settings, out var type, out var bytesPerRegister))
        {
            return null;
        }

        var bytes = new List<byte>();
        for (var n = 0; n < settings.Length; n++)
        {
            var value = memory.GetNumber(new OperandAddress(type, settings.VectorAddress + (n / bytesPerRegister)));
            var character = (byte)(value >> (BitsPerByte * (n % bytesPerRegister)));
            if (character == 0)
            {
                break;
            }

            bytes.Add(character);
        }

        // [ERROR HANDLING AND EDGE CASES]
        // The vector may contain plain numbers instead of text; control characters would break the line layout.
        return string.Concat(TextEncoding.GetString([.. bytes]).Select(c => char.IsControl(c) ? ' ' : c));
    }

    /// <summary>
    /// Writes the text to the vector and zeroes the remaining characters. The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>True after the write; false with a description in <paramref name="error"/>, and memory stays unchanged.</returns>
    public static bool TryWrite(PlcMemory memory, HmiAsciiSettings settings, string? text, out string error)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryGetVector(memory, settings, out var type, out var bytesPerRegister))
        {
            error = CoreText.Entry_TextOutsideMemory;
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = TextEncoding.GetBytes(text ?? string.Empty);
        }
        catch (EncoderFallbackException)
        {
            error = CoreText.Entry_TextCharacter;
            return false;
        }

        if (bytes.Length > settings.Length)
        {
            error = TextFormat.Format(CoreText.Entry_TextTooLong, bytes.Length, settings.Length);
            return false;
        }

        for (var first = 0; first < settings.Length; first += bytesPerRegister)
        {
            // [WARNINGS AND CONSEQUENCES]
            // When the length is not divisible by the register size, the last register belongs to the text only in part;
            // its remaining bytes must survive the write.
            var address = new OperandAddress(type, settings.VectorAddress + (first / bytesPerRegister));
            var value = memory.GetNumber(address);
            for (var n = 0; n < bytesPerRegister && first + n < settings.Length; n++)
            {
                var shift = BitsPerByte * n;
                var character = first + n < bytes.Length ? bytes[first + n] : (byte)0;
                value = (value & ~(0xFFL << shift)) | ((long)character << shift);
            }

            memory.SetNumber(address, value);
        }

        error = string.Empty;
        return true;
    }

    private static bool TryGetVector(PlcMemory memory, HmiAsciiSettings settings, out OperandType type, out int bytesPerRegister)
    {
        bytesPerRegister = 0;
        if (!VisiLogicOperandCodes.TryGetOperandType(settings.VectorTypeCode, out type))
        {
            return false;
        }

        bytesPerRegister = type switch
        {
            OperandType.MI => 2,
            OperandType.ML or OperandType.DW => 4,
            _ => 0,
        };
        if (bytesPerRegister == 0 || settings.VectorAddress < 0 || settings.Length <= 0)
        {
            return false;
        }

        var last = settings.VectorAddress + (((long)settings.Length - 1) / bytesPerRegister);
        return last < memory.GetCapacity(type);
    }
}
