using System.Globalization;
using System.Numerics;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Operand type codes stored by VisiLogic in the OprndType / Elmnt_Oprnd_Type columns.</summary>
public static class VisiLogicOperandCodes
{
    public const int FloatConstant = 15;
    public const int Label = 29;
    public const int HmiPage = 30;
    public const int Subroutine = 31;

    // [TODO]
    // The XB/XI/XL/XDW codes are not yet confirmed on a project; an operand with an unknown code goes to
    // ElementOperandKind.Unknown and to the warnings, instead of being guessed.
    private static readonly Dictionary<int, OperandType> MemoryCodes = new()
    {
        [1] = OperandType.MB,
        [2] = OperandType.SB,
        [3] = OperandType.MI,
        [4] = OperandType.SI,
        [5] = OperandType.ML,
        [6] = OperandType.SL,
        [7] = OperandType.MF,
        [9] = OperandType.I,
        [10] = OperandType.O,
        [11] = OperandType.T,
        [12] = OperandType.C,
        [16] = OperandType.DW,
        [36] = OperandType.SDW,
    };

    // Immediate constants: the value is in LdrOperands.OprndPowerUp under the key (code, address).
    private static readonly HashSet<int> ConstantCodes = [FloatConstant, 34, 35, 37, 38];

    public static bool TryGetOperandType(int code, out OperandType type) => MemoryCodes.TryGetValue(code, out type);

    public static bool IsConstant(int code) => ConstantCodes.Contains(code);

    public static ElementOperandKind Classify(int code) => code switch
    {
        HmiPage => ElementOperandKind.HmiPage,
        Subroutine => ElementOperandKind.Subroutine,
        Label => ElementOperandKind.Label,
        _ when IsConstant(code) => ElementOperandKind.Constant,
        _ when MemoryCodes.ContainsKey(code) => ElementOperandKind.Memory,
        _ => ElementOperandKind.Unknown,
    };

    // [ALGORITHM AND MATH]
    // A floating-point constant is 32 IEEE-754 bits stored as an integer with the 16-bit words swapped.
    /// <summary>Decodes the OprndPowerUp value of a constant with the code <see cref="FloatConstant"/>.</summary>
    public static double DecodeFloatConstant(long raw)
    {
        var bits = BitOperations.RotateLeft(unchecked((uint)raw), 16);
        return BitConverter.UInt32BitsToSingle(bits);
    }

    /// <summary>Parses the OprndPowerUp text (integer or floating-point number, with \0 characters).</summary>
    public static bool TryParsePowerUp(string? raw, out long value)
    {
        value = 0;
        var text = raw?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // VisiLogic stores some values as "5.0"; the fraction is truncated as in an assignment to an integer register.
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number is >= long.MinValue and <= long.MaxValue)
        {
            value = (long)number;
            return true;
        }

        return false;
    }
}
