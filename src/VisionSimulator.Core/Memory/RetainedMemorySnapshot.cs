namespace VisionSimulator.Core.Memory;

/// <summary>Battery-backed state of a timer.</summary>
public sealed record RetainedTimer(long Preset, long Current, bool Output, bool Enabled);

/// <summary>Battery-backed state of a counter, including the input edge memory.</summary>
public sealed record RetainedCounter(long Preset, long Current, bool Output, bool Input);

/// <summary>Battery-backed cells of the Data Tables.</summary>
/// <param name="Structure">Checksum of the table structure (<see cref="DataTableSet.Fingerprint"/>).</param>
/// <param name="Cells">All cells of the RAM area.</param>
public sealed record RetainedDataTables(uint Structure, ReadOnlyMemory<byte> Cells);

/// <summary>
/// Copy of the battery-backed retained memory (MB, MI, ML, DW, MF, T, C and Data Tables). Only non-zero values are
/// stored, and the tables only when they differ from the project, so the file stays small and readable.
/// </summary>
public sealed record RetainedMemorySnapshot
{
    public const int CurrentFormat = 1;

    /// <summary>File format version; a missing field means an unrecognized file.</summary>
    public required int Format { get; init; }

    /// <summary>Memory layout the copy comes from (for information).</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>Project name (for information).</summary>
    public string Project { get; init; } = string.Empty;

    /// <summary>Numbers of the MB bits with value 1.</summary>
    public IReadOnlyList<int> Mb { get; init; } = [];

    public IReadOnlyDictionary<int, long> Mi { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, long> Ml { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, long> Dw { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, float> Mf { get; init; } = new Dictionary<int, float>();

    public IReadOnlyDictionary<int, RetainedTimer> T { get; init; } = new Dictionary<int, RetainedTimer>();

    public IReadOnlyDictionary<int, RetainedCounter> C { get; init; } = new Dictionary<int, RetainedCounter>();

    /// <summary>Data Tables changed by the program; null when they have the values stored in the project.</summary>
    public RetainedDataTables? DataTables { get; init; }

    /// <summary>
    /// Numbers of the I inputs marked by the user as NC contacts. This is a simulator setting, not controller memory,
    /// so <see cref="Capture"/> and <see cref="Restore"/> do not concern it.
    /// </summary>
    public IReadOnlyList<int> NcInputs { get; init; } = [];

    /// <summary>Reads the retained memory under <see cref="PlcMemory.SyncRoot"/>.</summary>
    public static RetainedMemorySnapshot Capture(PlcMemory memory, string project)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(project);

        lock (memory.SyncRoot)
        {
            return new RetainedMemorySnapshot
            {
                Format = CurrentFormat,
                Model = memory.Layout.Model,
                Project = project,
                Mb = CaptureBits(memory),
                Mi = CaptureNumbers(memory, OperandType.MI),
                Ml = CaptureNumbers(memory, OperandType.ML),
                Dw = CaptureNumbers(memory, OperandType.DW),
                Mf = CaptureFloats(memory),
                T = CaptureTimers(memory),
                C = CaptureCounters(memory),
                DataTables = CaptureDataTables(memory.DataTables),
            };
        }
    }

    /// <summary>
    /// Writes the copy to memory under <see cref="PlcMemory.SyncRoot"/> and returns the number of skipped addresses outside
    /// the layout. The copy contains no zero values, so the memory must be cleared first. Data Tables with a structure
    /// other than in the loaded project count as one skipped entry and keep the project values.
    /// </summary>
    public int Restore(PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        var skipped = 0;

        lock (memory.SyncRoot)
        {
            foreach (var index in Mb)
            {
                var address = new OperandAddress(OperandType.MB, index);
                if (CanRestore(memory, address, ref skipped))
                {
                    memory.SetBit(address, true);
                }
            }

            RestoreNumbers(memory, OperandType.MI, Mi, ref skipped);
            RestoreNumbers(memory, OperandType.ML, Ml, ref skipped);
            RestoreNumbers(memory, OperandType.DW, Dw, ref skipped);

            foreach (var (index, value) in Mf)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.MF, index), ref skipped))
                {
                    memory.SetFloat(index, value);
                }
            }

            // [ERROR HANDLING AND EDGE CASES]
            // The file can be edited by hand, so a null entry in a dictionary is counted as skipped.
            foreach (var (index, timer) in T)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.T, index), ref skipped, timer is not null))
                {
                    memory.GetTimer(index).Restore(timer!.Preset, timer.Current, timer.Output, timer.Enabled);
                }
            }

            foreach (var (index, counter) in C)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.C, index), ref skipped, counter is not null))
                {
                    memory.GetCounter(index).Restore(counter!.Preset, counter.Current, counter.Output, counter.Input);
                }
            }

            if (DataTables is { } tables && !memory.DataTables.TryRestore(tables.Structure, tables.Cells))
            {
                skipped++;
            }
        }

        return skipped;
    }

    private static RetainedDataTables? CaptureDataTables(DataTableMemory tables) =>
        tables.IsChanged ? new RetainedDataTables(tables.Tables.Fingerprint, tables.Capture()) : null;

    private static List<int> CaptureBits(PlcMemory memory)
    {
        var result = new List<int>();
        for (var i = 0; i < memory.GetCapacity(OperandType.MB); i++)
        {
            if (memory.GetBit(new OperandAddress(OperandType.MB, i)))
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static Dictionary<int, long> CaptureNumbers(PlcMemory memory, OperandType type)
    {
        var result = new Dictionary<int, long>();
        for (var i = 0; i < memory.GetCapacity(type); i++)
        {
            var value = memory.GetNumber(new OperandAddress(type, i));
            if (value != 0)
            {
                result.Add(i, value);
            }
        }

        return result;
    }

    private static Dictionary<int, float> CaptureFloats(PlcMemory memory)
    {
        var result = new Dictionary<int, float>();
        for (var i = 0; i < memory.GetCapacity(OperandType.MF); i++)
        {
            var value = memory.GetFloat(i);
            if (value != 0f)
            {
                result.Add(i, value);
            }
        }

        return result;
    }

    private static Dictionary<int, RetainedTimer> CaptureTimers(PlcMemory memory)
    {
        var result = new Dictionary<int, RetainedTimer>();
        for (var i = 0; i < memory.GetCapacity(OperandType.T); i++)
        {
            var timer = memory.GetTimer(i);
            if (timer.Preset != 0 || timer.Current != 0 || timer.Output || timer.Enabled)
            {
                result.Add(i, new RetainedTimer(timer.Preset, timer.Current, timer.Output, timer.Enabled));
            }
        }

        return result;
    }

    private static Dictionary<int, RetainedCounter> CaptureCounters(PlcMemory memory)
    {
        var result = new Dictionary<int, RetainedCounter>();
        for (var i = 0; i < memory.GetCapacity(OperandType.C); i++)
        {
            var counter = memory.GetCounter(i);
            if (counter.Preset != 0 || counter.Current != 0 || counter.Output || counter.PreviousInput)
            {
                result.Add(i, new RetainedCounter(counter.Preset, counter.Current, counter.Output, counter.PreviousInput));
            }
        }

        return result;
    }

    private static void RestoreNumbers(
        PlcMemory memory, OperandType type, IReadOnlyDictionary<int, long> values, ref int skipped)
    {
        foreach (var (index, value) in values)
        {
            var address = new OperandAddress(type, index);
            if (CanRestore(memory, address, ref skipped))
            {
                memory.SetNumber(address, value);
            }
        }
    }

    private static bool CanRestore(PlcMemory memory, OperandAddress address, ref int skipped, bool hasValue = true)
    {
        if (hasValue && memory.Contains(address))
        {
            return true;
        }

        skipped++;
        return false;
    }
}
