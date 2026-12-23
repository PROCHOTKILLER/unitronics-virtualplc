using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Initial operand values from the project definition (LdrOperands): power-up values and timer and counter presets.
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The preset of a T timer is read from the power-up field regardless of the "enabled" flag, and its unit is 10 ms.
/// Input operands (I) and system operands (SB, SI, SL, SDW) are skipped; they belong to the controller, not to the program.
/// </remarks>
internal static class PowerUpInitializer
{
    public static (IReadOnlyList<PowerUpValue> Values, IReadOnlyList<PresetValue> Presets) Compile(IEnumerable<OperandInfo> operands)
    {
        var values = new List<PowerUpValue>();
        var presets = new List<PresetValue>();

        foreach (var info in operands)
        {
            if (info.Memory is not { } address)
            {
                continue;
            }

            if (address.Type.IsTimerOrCounter())
            {
                if (VisiLogicOperandCodes.TryParsePowerUp(info.PowerUpRaw, out var preset))
                {
                    presets.Add(new PresetValue(address, preset));
                }

                continue;
            }

            if (!info.PowerUpEnabled || IsOwnedByController(address.Type) || !TryParseValue(info.PowerUpRaw, address.Type, out var integer, out var real))
            {
                continue;
            }

            values.Add(new PowerUpValue(address, integer, real));
        }

        return (values, presets);
    }

    /// <summary>Writes the power-up values to memory (ignores addresses outside the memory layout).</summary>
    public static void ApplyValues(IReadOnlyList<PowerUpValue> values, PlcMemory memory)
    {
        foreach (var value in values)
        {
            var address = value.Address;
            if (!memory.Contains(address))
            {
                continue;
            }

            if (address.Type == OperandType.MF)
            {
                memory.SetFloat(address.Index, (float)value.FloatValue);
            }
            else if (address.Type.IsBit())
            {
                memory.SetBit(address, value.IntegerValue != 0);
            }
            else
            {
                memory.SetNumber(address, value.IntegerValue);
            }
        }
    }

    /// <summary>Sets the presets of timers (unit 10 ms) and counters.</summary>
    public static void ApplyPresets(IReadOnlyList<PresetValue> presets, PlcMemory memory)
    {
        foreach (var preset in presets)
        {
            if (!memory.Contains(preset.Address))
            {
                continue;
            }

            if (preset.Address.Type == OperandType.T)
            {
                memory.GetTimer(preset.Address.Index).LoadPreset(preset.Value);
            }
            else
            {
                memory.GetCounter(preset.Address.Index).Preset = Math.Max(0, preset.Value);
            }
        }
    }

    private static bool IsOwnedByController(OperandType type) =>
        type is OperandType.I or OperandType.SB or OperandType.SI or OperandType.SL or OperandType.SDW;

    // [ERROR HANDLING AND EDGE CASES]
    // The power-up text can be an integer, a fraction ("5.0") or the word True/False; invariant culture.
    private static bool TryParseValue(string? raw, OperandType type, out long integer, out double real)
    {
        integer = 0;
        real = 0;
        var text = raw?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (bool.TryParse(text, out var flag))
        {
            integer = flag ? 1 : 0;
            real = integer;
            return true;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out real) || !double.IsFinite(real))
        {
            return false;
        }

        if (type == OperandType.MF)
        {
            return true;
        }

        return VisiLogicOperandCodes.TryParsePowerUp(text, out integer);
    }
}
