using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Scan step: resets the refresh bits of the ASCII text variables on the current display.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The program asks for a text refresh by setting an MB bit, and the controller operating system reads the vector and resets
/// that bit. The step is registered after the ladder, so a bit set during a scan is served in the same scan.
/// [WARNINGS AND CONSEQUENCES]
/// The text on the simulator display is read live, also without the refresh bit. A program that forgets to set the bit
/// therefore shows the new text here earlier than a real controller does.
/// </remarks>
public sealed class HmiAsciiRefreshStep : IScanStep
{
    private readonly HmiState _hmi;
    private Dictionary<int, OperandAddress[]> _triggersByDisplay = [];

    public HmiAsciiRefreshStep(HmiState hmi)
    {
        ArgumentNullException.ThrowIfNull(hmi);
        _hmi = hmi;
    }

    /// <summary>Replaces the list of displays after a project is loaded (safe during a scan).</summary>
    public void Load(IReadOnlyList<HmiDisplay> displays)
    {
        ArgumentNullException.ThrowIfNull(displays);

        var triggers = new Dictionary<int, OperandAddress[]>();
        foreach (var display in displays)
        {
            var addresses = display.Elements
                .Where(e => HmiElementKindResolver.Resolve(e) == HmiElementKind.AsciiText)
                .Select(FindTrigger)
                .OfType<OperandAddress>()
                .Distinct()
                .ToArray();
            if (addresses.Length > 0)
            {
                triggers[display.Id] = addresses;
            }
        }

        Volatile.Write(ref _triggersByDisplay, triggers);
    }

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        if (!Volatile.Read(ref _triggersByDisplay).TryGetValue(_hmi.CurrentDisplayId, out var triggers))
        {
            return;
        }

        foreach (var address in triggers)
        {
            if (memory.Contains(address) && memory.GetBit(address))
            {
                memory.SetBit(address, false);
            }
        }
    }

    private static OperandAddress? FindTrigger(HmiElement element) =>
        element.VarOperandAddress >= 0
        && VisiLogicOperandCodes.TryGetOperandType(element.VarOperandType, out var type)
        && type == OperandType.MB
            ? new OperandAddress(type, element.VarOperandAddress)
            : null;
}
