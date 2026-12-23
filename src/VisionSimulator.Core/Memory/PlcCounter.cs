namespace VisionSimulator.Core.Memory;

/// <summary>
/// Controller counter (C operand): counts rising edges of the input signal;
/// the output bit is set when the current value reaches the preset (Preset &gt; 0).
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The class is not thread-safe; access only under <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class PlcCounter
{
    /// <summary>Input state from the last <see cref="Count"/> call (edge memory).</summary>
    public bool PreviousInput { get; private set; }

    /// <summary>Counter preset.</summary>
    public long Preset { get; set; }

    /// <summary>Current value.</summary>
    public long Current { get; set; }

    /// <summary>Counter bit: 1 when Current &gt;= Preset (and Preset &gt; 0).</summary>
    public bool Output { get; set; }

    /// <summary>One counter step: counts only the 0 → 1 transition of the <paramref name="input"/> signal.</summary>
    public void Count(bool input)
    {
        if (input && !PreviousInput && Current < int.MaxValue)
        {
            Current++;
        }

        PreviousInput = input;
        Output = Preset > 0 && Current >= Preset;
    }

    /// <summary>Counter reset (R coil): Current = 0, bit = 0.</summary>
    public void Reset()
    {
        Current = 0;
        Output = false;
    }

    /// <summary>
    /// Restores the battery-backed state. The edge memory is part of the state, so that a signal present before the failure
    /// and after it is not counted a second time.
    /// </summary>
    public void Restore(long preset, long current, bool output, bool previousInput)
    {
        Preset = preset;
        Current = current;
        Output = output;
        PreviousInput = previousInput;
    }

    /// <summary>Cold start: also clears the preset and the edge memory.</summary>
    public void Clear()
    {
        Preset = 0;
        PreviousInput = false;
        Reset();
    }
}
