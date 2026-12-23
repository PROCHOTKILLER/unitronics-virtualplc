using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>
/// Table of forced bits (I/O, MB, SB). Two scan steps, <see cref="BeforeLogic"/> and <see cref="AfterLogic"/>,
/// apply the forced values before and after the ladder is executed.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Inputs, MB and SB are forced before LAD so that the program sees the forced value. After LAD all forces are applied,
/// so a program coil does not restore the value of an O output or of an MB bit.
/// [WARNINGS AND CONSEQUENCES]
/// The own lock protects only the dictionary of forces; writing to <see cref="PlcMemory"/> happens on the scan thread
/// under <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class ForceTable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<OperandAddress, bool> _forced = new();

    public ForceTable()
    {
        BeforeLogic = new ApplyStep(this, includeOutputs: false);
        AfterLogic = new ApplyStep(this, includeOutputs: true);
    }

    /// <summary>Event raised when the table contents change (raised outside the lock, on the caller's thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Scan step that forces I/MB/SB (without O outputs) before the ladder.</summary>
    public IScanStep BeforeLogic { get; }

    /// <summary>Scan step that applies all forces after the ladder.</summary>
    public IScanStep AfterLogic { get; }

    /// <summary>Forces the value of a bit; only bit operands are allowed (I, O, MB, SB, XB).</summary>
    public void Force(OperandAddress bit, bool value)
    {
        if (!bit.Type.IsBit())
        {
            throw new ArgumentException($"{bit.Type} is not a bit operand and cannot be forced.", nameof(bit));
        }

        if (bit.Index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bit), bit, "The operand index cannot be negative.");
        }

        lock (_gate)
        {
            _forced[bit] = value;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a force; returns false when the operand was not forced. The last value stays in memory.</summary>
    public bool Release(OperandAddress address)
    {
        bool removed;
        lock (_gate)
        {
            removed = _forced.Remove(address);
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>Removes all forces.</summary>
    public void ReleaseAll()
    {
        bool any;
        lock (_gate)
        {
            any = _forced.Count > 0;
            _forced.Clear();
        }

        if (any)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A copy of the current forces (independent of later changes).</summary>
    public IReadOnlyDictionary<OperandAddress, bool> Snapshot()
    {
        lock (_gate)
        {
            return new Dictionary<OperandAddress, bool>(_forced);
        }
    }

    private void Apply(PlcMemory memory, bool includeOutputs)
    {
        KeyValuePair<OperandAddress, bool>[] entries;
        lock (_gate)
        {
            if (_forced.Count == 0)
            {
                return;
            }

            entries = _forced.ToArray();
        }

        foreach (var (address, value) in entries)
        {
            if (!includeOutputs && address.Type == OperandType.O)
            {
                continue;
            }

            // [ERROR HANDLING AND EDGE CASES]
            // A force outside the range of the memory layout (e.g. after a model change) is skipped and does not stop the scan.
            if (memory.Contains(address))
            {
                memory.SetBit(address, value);
            }
        }
    }

    private sealed class ApplyStep(ForceTable owner, bool includeOutputs) : IScanStep
    {
        public void Execute(PlcMemory memory, ScanContext context) => owner.Apply(memory, includeOutputs);
    }
}
