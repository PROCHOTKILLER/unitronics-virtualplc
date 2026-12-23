using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Reads limits from the project: entry limits and axis ranges of trend curves.</summary>
internal static class HmiLimitReader
{
    /// <summary>
    /// Current value of a limit. The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>The value, or null when the limit is neither a constant nor an integer register in memory.</returns>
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
