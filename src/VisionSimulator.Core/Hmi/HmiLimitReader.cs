using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Odczyt granic z projektu: limitów wpisu i zakresu osi krzywych trendu.</summary>
internal static class HmiLimitReader
{
    /// <summary>
    /// Bieżąca wartość granicy. Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>Wartość albo null, gdy granica nie jest stałą ani rejestrem całkowitym w pamięci.</returns>
    public static long? Read(PlcMemory memory, HmiLimit limit)
    {
        if (limit.ConstantValue is { } constant)
        {
            return constant;
        }

        if (limit.Address < 0 || !VisiLogicOperandCodes.TryGetOperandType(limit.TypeCode, out var type) || type.IsBit() || type == OperandType.MF)
        {
            return null;
        }

        var address = new OperandAddress(type, limit.Address);
        return memory.Contains(address) ? memory.GetNumber(address) : null;
    }
}
