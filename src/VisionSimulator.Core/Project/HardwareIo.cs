using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Rodzaj punktu I/O widziany przez użytkownika.</summary>
public enum IoPointKind
{
    DigitalInput,
    DigitalOutput,
    AnalogInput,
    Temperature,
    Counter,
    LoadCell,
    AnalogOutput,
}

/// <summary>Punkt I/O z konfiguracji sprzętu projektu: moduł, rodzaj sygnału i operand, pod którym widzi go program.</summary>
/// <param name="RailIndex">Szyna modułu; -1 dla jednostki centralnej.</param>
/// <param name="ModulePosition">Pozycja modułu na szynie; -1 dla jednostki centralnej.</param>
/// <param name="ModuleModel">Model modułu, np. IO-DI8-TO8.</param>
/// <param name="Kind">Rodzaj punktu.</param>
/// <param name="SignalCode">Kod sygnału VisiLogic (IOType), np. 12 = 0-10 V; 0 dla I/O cyfrowych.</param>
/// <param name="IsFastMode">Tryb Fast wejścia analogowego (niższa rozdzielczość).</param>
/// <param name="Address">Operand: I/O albo rejestr z wartością.</param>
public sealed record IoPoint(
    int RailIndex,
    int ModulePosition,
    string ModuleModel,
    IoPointKind Kind,
    int SignalCode,
    bool IsFastMode,
    OperandAddress Address);

/// <summary>Wiersz HW_Elements połączony z HW_Elements_Operands w postaci surowej.</summary>
/// <param name="RailIndex">Szyna modułu (RailIndex).</param>
/// <param name="ModulePosition">Pozycja modułu (ElementPosition); -1 dla jednostki centralnej.</param>
/// <param name="ModuleModel">Model (ElementModel).</param>
/// <param name="FunctionCode">Rodzaj funkcji (IOGeneralType).</param>
/// <param name="SignalCode">Rodzaj sygnału (IOType).</param>
/// <param name="OperandIndex">Numer argumentu funkcji (OperandIndex), od 1; -1 dla I/O cyfrowych.</param>
/// <param name="OperandTypeCode">Kod typu operandu VisiLogic.</param>
/// <param name="OperandAddress">Adres operandu.</param>
/// <param name="NetworkId">Węzeł sieci; 0 oznacza operand lokalny.</param>
/// <param name="UnitsCode">Kolumna Units; dla wejść analogowych 1 = tryb Fast.</param>
public sealed record HardwareIoRow(
    int RailIndex,
    int ModulePosition,
    string ModuleModel,
    int FunctionCode,
    int SignalCode,
    int OperandIndex,
    int OperandTypeCode,
    int OperandAddress,
    int NetworkId,
    int UnitsCode);

/// <summary>Rozpoznaje punkty I/O w konfiguracji sprzętu projektu VisiLogic.</summary>
public static class HardwareIoMap
{
    private const int DigitalInputFunction = 1;
    private const int DigitalOutputFunction = 2;
    private const int AnalogInputFunction = 3;
    private const int AnalogOutputFunction = 4;
    private const int CounterFunction = 5;
    private const int ResistanceTemperatureFunction = 6;
    private const int LoadCellFunction = 9;
    private const int LoadCellSignal = 44;

    /// <summary>Zamienia wiersze konfiguracji na punkty I/O; nieobsługiwane funkcje zgłasza w <paramref name="skippedFunctions"/>.</summary>
    /// <param name="rows">Wiersze konfiguracji sprzętu.</param>
    /// <param name="skippedFunctions">Moduł i kod funkcji, których panel I/O nie pokazuje (np. PWM, przeładowanie licznika).</param>
    public static IReadOnlyList<IoPoint> Build(IEnumerable<HardwareIoRow> rows, out IReadOnlyList<string> skippedFunctions)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var points = new List<IoPoint>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!VisiLogicOperandCodes.TryGetOperandType(row.OperandTypeCode, out var type) || row.OperandAddress < 0)
            {
                continue;
            }

            // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
            // Wartość funkcji leży w argumencie nr 1; kolejne to parametry sterujące. Operand z innego węzła sieci
            // nie należy do pamięci tego sterownika.
            var kind = Classify(row.FunctionCode, row.SignalCode);
            if (kind is null || row.NetworkId != 0)
            {
                skipped.Add($"{row.ModuleModel}: funkcja {row.FunctionCode}/{row.SignalCode}");
                continue;
            }

            var isDigital = kind is IoPointKind.DigitalInput or IoPointKind.DigitalOutput;
            if (!isDigital && row.OperandIndex > 1)
            {
                continue;
            }

            if (!Matches(kind.Value, type))
            {
                skipped.Add($"{row.ModuleModel}: funkcja {row.FunctionCode}/{row.SignalCode} z operandem {type}");
                continue;
            }

            points.Add(new IoPoint(
                row.RailIndex,
                row.ModulePosition,
                row.ModuleModel,
                kind.Value,
                isDigital ? 0 : row.SignalCode,
                kind == IoPointKind.AnalogInput && row.UnitsCode == 1,
                new OperandAddress(type, row.OperandAddress)));
        }

        skippedFunctions = skipped.ToArray();
        return points.Distinct().ToArray();
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Funkcja 3 obejmuje w katalogu modułów nie tylko napięcie i prąd, ale też temperaturę, licznik i tensometr,
    // więc o rodzaju punktu decyduje kod sygnału.
    private static IoPointKind? Classify(int function, int signal) => function switch
    {
        DigitalInputFunction => IoPointKind.DigitalInput,
        DigitalOutputFunction => IoPointKind.DigitalOutput,
        AnalogInputFunction => signal switch
        {
            >= 12 and <= 14 => IoPointKind.AnalogInput,
            18 or (>= 30 and <= 41) or 43 or (>= 50 and <= 53) => IoPointKind.Temperature,
            (>= 3 and <= 10) or 19 or 20 => IoPointKind.Counter,
            LoadCellSignal => IoPointKind.LoadCell,
            _ => IoPointKind.AnalogInput,
        },
        AnalogOutputFunction => IoPointKind.AnalogOutput,
        CounterFunction => IoPointKind.Counter,
        ResistanceTemperatureFunction => IoPointKind.Temperature,
        LoadCellFunction => IoPointKind.LoadCell,
        _ => null,
    };

    private static bool Matches(IoPointKind kind, OperandType type) => kind switch
    {
        IoPointKind.DigitalInput => type == OperandType.I,
        IoPointKind.DigitalOutput => type == OperandType.O,
        _ => !type.IsBit() && !type.IsTimerOrCounter() && type != OperandType.MF,
    };
}
