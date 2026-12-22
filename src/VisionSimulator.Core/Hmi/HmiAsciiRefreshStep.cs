using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Krok skanu: kasuje bity odświeżenia zmiennych tekstowych ASCII na bieżącym ekranie.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Program prosi o odświeżenie tekstu ustawieniem bitu MB, a system operacyjny sterownika odczytuje wektor i kasuje ten bit.
/// Krok jest rejestrowany po drabince, więc bit ustawiony w skanie jest obsłużony w tym samym skanie.
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Tekst na ekranie symulatora jest odczytywany na bieżąco, także bez bitu odświeżenia. Program, który zapomina ustawić bit,
/// pokaże więc tu nowy tekst wcześniej niż prawdziwy sterownik.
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

    /// <summary>Podmienia listę ekranów po wczytaniu projektu (bezpieczne w trakcie skanu).</summary>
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
