using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Scan step: display jump conditions from the HMIJumps table for the currently shown display.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The step is registered at the end of the scan, so it sees the bits after the ladder and the forces. The jump table is
/// immutable and replaced atomically (<see cref="Load"/> from the UI thread); the edge state belongs only to the scan thread.
/// [TODO]
/// The condition semantics (rising edge of the bit) still has to be confirmed on a controller. On V350 the table is usually
/// empty; the ladder then does the navigation (the instruction that jumps to a display).
/// </remarks>
public sealed class HmiJumpStep : IScanStep
{
    private readonly HmiState _hmi;
    private JumpTable? _table;

    // [WARNINGS AND CONSEQUENCES]
    // Only the scan thread (Execute) changes the fields below.
    private JumpTable? _armedTable;
    private int _armedDisplayId = int.MinValue;
    private bool[] _previous = [];

    public HmiJumpStep(HmiState hmi)
    {
        ArgumentNullException.ThrowIfNull(hmi);
        _hmi = hmi;
    }

    /// <summary>Number of display jumps in the loaded project.</summary>
    public int JumpCount => Volatile.Read(ref _table)?.Count ?? 0;

    /// <summary>Loads the jump conditions of all project displays.</summary>
    public void Load(IReadOnlyList<HmiDisplay> displays)
    {
        ArgumentNullException.ThrowIfNull(displays);

        var byDisplay = new Dictionary<int, HmiJump[]>();
        var count = 0;
        foreach (var display in displays)
        {
            var jumps = display.Jumps.Where(IsUsable).OrderBy(j => j.Order).ToArray();
            if (jumps.Length > 0 && byDisplay.TryAdd(display.Id, jumps))
            {
                count += jumps.Length;
            }
        }

        Volatile.Write(ref _table, new JumpTable(byDisplay, displays.Select(d => d.Id).ToHashSet(), count));
    }

    public void Unload() => Volatile.Write(ref _table, null);

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        var table = Volatile.Read(ref _table);
        var displayId = _hmi.CurrentDisplayId;
        if (table is null || !table.ByDisplay.TryGetValue(displayId, out var jumps))
        {
            _armedTable = table;
            _armedDisplayId = displayId;
            _previous = [];
            return;
        }

        // [ALGORITHM AND MATH]
        // On entering a display (or after a project is loaded) the current bit states are stored without jumping. Only a
        // 0 → 1 edge makes the jump, so a bit still held after the previous jump does not switch to another display at once.
        if (!ReferenceEquals(table, _armedTable) || displayId != _armedDisplayId || _previous.Length != jumps.Length)
        {
            _armedTable = table;
            _armedDisplayId = displayId;
            _previous = new bool[jumps.Length];
            for (var i = 0; i < jumps.Length; i++)
            {
                _previous[i] = ReadCondition(memory, jumps[i]);
            }

            return;
        }

        for (var i = 0; i < jumps.Length; i++)
        {
            var now = ReadCondition(memory, jumps[i]);
            var rising = now && !_previous[i];
            _previous[i] = now;
            if (rising && TryResolveTarget(memory, jumps[i], table, out var target) && target != displayId)
            {
                _hmi.ShowDisplay(target);
                return;
            }
        }
    }

    private static bool IsUsable(HmiJump jump) =>
        jump.OperandAddress >= 0
        && VisiLogicOperandCodes.TryGetOperandType(jump.OperandTypeCode, out var type)
        && type.IsBit();

    private static bool ReadCondition(PlcMemory memory, HmiJump jump) =>
        VisiLogicOperandCodes.TryGetOperandType(jump.OperandTypeCode, out var type)
        && new OperandAddress(type, jump.OperandAddress) is var address
        && memory.Contains(address)
        && memory.GetBit(address);

    private bool TryResolveTarget(PlcMemory memory, HmiJump jump, JumpTable table, out int target)
    {
        target = jump.TargetAddress;
        if (jump.TargetTypeCode != HmiJump.DisplayTargetCode)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Target in a register: the display number is read from memory; a register outside memory or a bit type means no jump.
            if (!VisiLogicOperandCodes.TryGetOperandType(jump.TargetTypeCode, out var type) || type.IsBit())
            {
                return false;
            }

            var register = new OperandAddress(type, jump.TargetAddress);
            if (!memory.Contains(register))
            {
                return false;
            }

            var value = type == OperandType.MF ? (long)memory.GetFloat(register.Index) : memory.GetNumber(register);
            if (value is < int.MinValue or > int.MaxValue)
            {
                return false;
            }

            // [INTENT AND RATIONALE]
            // The register holds the controller display number (as in SI 252), and the jump table holds project identifiers.
            if (!_hmi.TryFindByNumber((int)value, out target))
            {
                return false;
            }
        }

        // [ERROR HANDLING AND EDGE CASES]
        // A jump to a display that does not exist is skipped, so that the panel does not end up empty.
        return table.DisplayIds.Contains(target);
    }

    private sealed record JumpTable(IReadOnlyDictionary<int, HmiJump[]> ByDisplay, IReadOnlySet<int> DisplayIds, int Count);
}
