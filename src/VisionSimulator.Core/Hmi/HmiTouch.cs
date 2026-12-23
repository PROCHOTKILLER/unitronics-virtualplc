using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Hmi;

/// <summary>Touch handling of the HMI display.</summary>
public static class HmiTouch
{
    /// <summary>
    /// Momentary button: pressing sets the bit, releasing resets it.
    /// The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>True when the bit was written; false for an address outside memory or a non-bit operand.</returns>
    public static bool Press(PlcMemory memory, OperandAddress address, bool pressed)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [ERROR HANDLING AND EDGE CASES]
        // An address from the project may be outside the memory layout; touch is then ignored, without an exception.
        if (!address.Type.IsBit() || !memory.Contains(address))
        {
            return false;
        }

        memory.SetBit(address, pressed);
        return true;
    }

    /// <summary>
    /// Touch on a trend graph: the next curve comes to the front, and after the last one the first again.
    /// The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Controller memory.</param>
    /// <param name="address">Register with the number of the front curve (from 1).</param>
    /// <param name="curveCount">Number of curves in the graph.</param>
    /// <returns>True after the write; false for an address outside memory, a non-numeric operand or a graph without curves.</returns>
    public static bool NextCurve(PlcMemory memory, OperandAddress address, int curveCount)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (curveCount < 1 || !HmiScreenBuilder.IsWritableRegister(memory, address) || address.Type == OperandType.MF)
        {
            return false;
        }

        memory.SetNumber(address, (HmiGraphBuilder.FrontCurve(memory.GetNumber(address), curveCount) % curveCount) + 1);
        return true;
    }
}
