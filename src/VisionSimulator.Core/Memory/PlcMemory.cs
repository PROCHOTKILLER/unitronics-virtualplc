using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Memory;

/// <summary>Image of the controller memory: bits, integer registers and floating-point registers.</summary>
public sealed class PlcMemory
{
    private readonly Dictionary<OperandType, bool[]> _bits;
    private readonly Dictionary<OperandType, long[]> _numbers;
    private readonly float[] _floats;
    private readonly PlcTimer[] _timers;
    private readonly PlcCounter[] _counters;

    public PlcMemory(PlcMemoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Layout = layout;

        _bits = new()
        {
            [OperandType.I] = new bool[layout.Inputs],
            [OperandType.O] = new bool[layout.Outputs],
            [OperandType.MB] = new bool[layout.MemoryBits],
            [OperandType.SB] = new bool[layout.SystemBits],
            [OperandType.XB] = new bool[layout.FastBits],
        };

        // [ARCHITECTURE AND ADR]
        // All integer registers are kept as long, and the type range (16/32 bit, signed or unsigned)
        // is enforced by Normalize(). A single read/write path simplifies the LAD interpreter and PCOM.
        _numbers = new()
        {
            [OperandType.MI] = new long[layout.MemoryIntegers],
            [OperandType.SI] = new long[layout.SystemIntegers],
            [OperandType.XI] = new long[layout.FastIntegers],
            [OperandType.ML] = new long[layout.MemoryLongs],
            [OperandType.SL] = new long[layout.SystemLongs],
            [OperandType.XL] = new long[layout.FastLongs],
            [OperandType.DW] = new long[layout.DoubleWords],
            [OperandType.SDW] = new long[layout.SystemDoubleWords],
            [OperandType.XDW] = new long[layout.FastDoubleWords],
        };

        _floats = new float[layout.MemoryFloats];

        _timers = new PlcTimer[layout.Timers];
        for (var i = 0; i < _timers.Length; i++)
        {
            _timers[i] = new PlcTimer();
        }

        _counters = new PlcCounter[layout.Counters];
        for (var i = 0; i < _counters.Length; i++)
        {
            _counters[i] = new PlcCounter();
        }

        SetSystemDefaults();
    }

    /// <summary>Unit ID of the controller in a network; the vendor help gives 1 as the default.</summary>
    public static OperandAddress UnitId { get; } = new(OperandType.SI, 8);

    public PlcMemoryLayout Layout { get; }

    /// <summary>Data Tables of the loaded project; battery-backed like MI.</summary>
    public DataTableMemory DataTables { get; } = new();

    // [ARCHITECTURE AND ADR]
    // One lock for the scan thread, the UI and the PCOM server. PlcMemory does not take it itself on every read
    // (cost and deadlock risk); the caller that changes or reads a consistent part of the memory is responsible for it.
    // The type is object, because the Lock class of the compatibility layer is internal to each assembly.
    /// <summary>Shared memory lock: every access from outside the scan thread requires <c>lock (memory.SyncRoot)</c>.</summary>
    public object SyncRoot { get; } = new();

    public bool GetBit(OperandAddress address) => address.Type switch
    {
        OperandType.T => GetTimer(address.Index).Output,
        OperandType.C => GetCounter(address.Index).Output,
        _ => BitArray(address)[address.Index],
    };

    public void SetBit(OperandAddress address, bool value)
    {
        switch (address.Type)
        {
            case OperandType.T:
                GetTimer(address.Index).Output = value;
                break;
            case OperandType.C:
                GetCounter(address.Index).Output = value;
                break;
            default:
                BitArray(address)[address.Index] = value;
                break;
        }
    }

    public long GetNumber(OperandAddress address) => address.Type switch
    {
        OperandType.T => GetTimer(address.Index).Current,
        OperandType.C => GetCounter(address.Index).Current,
        _ => NumberArray(address)[address.Index],
    };

    public void SetNumber(OperandAddress address, long value)
    {
        switch (address.Type)
        {
            case OperandType.T:
                GetTimer(address.Index).Current = value;
                break;
            case OperandType.C:
                GetCounter(address.Index).Current = value;
                break;
            default:
                NumberArray(address)[address.Index] = Normalize(address.Type, value);
                break;
        }
    }

    public PlcTimer GetTimer(int index) => _timers[CheckIndex(index, _timers.Length, OperandType.T)];

    public PlcCounter GetCounter(int index) => _counters[CheckIndex(index, _counters.Length, OperandType.C)];

    /// <summary>Number of operands of the given type available in this memory layout (0 when the type is not supported).</summary>
    public int GetCapacity(OperandType type)
    {
        switch (type)
        {
            case OperandType.MF:
                return _floats.Length;
            case OperandType.T:
                return _timers.Length;
            case OperandType.C:
                return _counters.Length;
        }

        if (_bits.TryGetValue(type, out var bits))
        {
            return bits.Length;
        }

        return _numbers.TryGetValue(type, out var numbers) ? numbers.Length : 0;
    }

    /// <summary>Whether the address is within the memory range (without throwing an exception).</summary>
    public bool Contains(OperandAddress address) => (uint)address.Index < (uint)GetCapacity(address.Type);

    public float GetFloat(int index) => _floats[CheckIndex(index, _floats.Length, OperandType.MF)];

    public void SetFloat(int index, float value) => _floats[CheckIndex(index, _floats.Length, OperandType.MF)] = value;

    /// <summary>
    /// Power failure: clears the operands that are not battery-backed (I, O, SB, SI, SL, SDW and X operands);
    /// MB, MI, ML, DW, MF, timers, counters and Data Tables keep their values.
    /// </summary>
    public void ClearVolatile()
    {
        foreach (var (type, array) in _bits)
        {
            if (!type.IsBatteryBacked())
            {
                Array.Clear(array);
            }
        }

        foreach (var (type, array) in _numbers)
        {
            if (!type.IsBatteryBacked())
            {
                Array.Clear(array);
            }
        }

        SetSystemDefaults();
    }

    /// <summary>Clears the whole memory including the retained area; Data Tables get back the values stored in the project.</summary>
    public void Clear()
    {
        ClearVolatile();
        foreach (var (type, array) in _bits)
        {
            if (type.IsBatteryBacked())
            {
                Array.Clear(array);
            }
        }

        foreach (var (type, array) in _numbers)
        {
            if (type.IsBatteryBacked())
            {
                Array.Clear(array);
            }
        }

        Array.Clear(_floats);

        foreach (var timer in _timers)
        {
            timer.Clear();
        }

        foreach (var counter in _counters)
        {
            counter.Clear();
        }

        // [TODO]
        // Confirm on a controller what "Initialize & Reset" leaves in the tables; the VisiLogic help does not say it.
        DataTables.Reset();
    }

    // [ERROR HANDLING AND EDGE CASES]
    // A project profile can set a smaller number of system integers, without the Unit ID.
    private void SetSystemDefaults()
    {
        if (Contains(UnitId))
        {
            SetNumber(UnitId, 1);
        }
    }

    private bool[] BitArray(OperandAddress address)
    {
        if (!_bits.TryGetValue(address.Type, out var array))
        {
            throw new ArgumentException($"{address.Type} is not a bit operand.", nameof(address));
        }

        CheckIndex(address.Index, array.Length, address.Type);
        return array;
    }

    private long[] NumberArray(OperandAddress address)
    {
        if (!_numbers.TryGetValue(address.Type, out var array))
        {
            throw new ArgumentException($"{address.Type} is not an integer register.", nameof(address));
        }

        CheckIndex(address.Index, array.Length, address.Type);
        return array;
    }

    private static int CheckIndex(int index, int length, OperandType type) =>
        (uint)index < (uint)length
            ? index
            : throw new ArgumentOutOfRangeException(
                nameof(index), index, TextFormat.Format(CoreText.Memory_IndexOutOfRange, type, length - 1));

    private static long Normalize(OperandType type, long value) => type switch
    {
        OperandType.MI or OperandType.SI or OperandType.XI => (short)value,
        OperandType.ML or OperandType.SL or OperandType.XL => (int)value,
        OperandType.DW or OperandType.SDW or OperandType.XDW => (uint)value,
        _ => value,
    };
}
