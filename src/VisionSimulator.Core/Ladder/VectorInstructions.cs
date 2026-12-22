using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Adresowanie pośrednie: odczyt MI o numerze z rejestru (1000), odczyt (Vector Load, 1217) i zapis
/// (Vector Store, 1218) operandu „początek + offset” oraz wspólne pomocniki bloków pracujących na zakresach operandów.
/// </summary>
internal static class VectorInstructions
{
    public const int LoadIndirectOpcode = 1000;
    public const int LoadOpcode = 1217;
    public const int StoreOpcode = 1218;

    private const string IncompleteOperands = "blok bez kompletu operandów";
    private const string OutOfRange = "offset wektora poza zakresem pamięci";

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(LoadIndirectOpcode, "LOAD-IND", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: LoadIndirect);
        yield return new(LoadOpcode, "VLOAD", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: Load);
        yield return new(StoreOpcode, "VSTORE", InstructionRole.Action, InstructionRegistry.NarrowBlockWidth, Action: Store);
    }

    /// <summary>Czy element ma co najmniej <paramref name="count"/> operandów znanego rodzaju; brak = anomalia.</summary>
    public static bool HasOperands(CompiledElement element, LadderExecution execution, int count)
    {
        var operands = element.Operands;
        var complete = operands.Length >= count;
        for (var i = 0; complete && i < count; i++)
        {
            complete = operands[i].Kind != ElementOperandKind.Unknown;
        }

        if (!complete)
        {
            execution.ReportAnomaly(element, IncompleteOperands);
        }

        return complete;
    }

    /// <summary>
    /// Sprawdza cały zakres „<paramref name="start"/> + <paramref name="offset"/>, <paramref name="count"/> operandów”
    /// przed pierwszym dostępem i zwraca adres pierwszego z nich.
    /// </summary>
    public static bool TryRange(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand start,
        long offset,
        long count,
        out OperandAddress first)
    {
        first = default;
        if (!start.IsMemory)
        {
            execution.ReportAnomaly(element, IncompleteOperands);
            return false;
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Zakres wychodzący poza obszar pamięci (także ujemny): bez odczytu i zapisu, żeby nie zmienić obcego rejestru.
        // Granice offsetu i długości sprawdzane są przed dodawaniem, więc suma nie może się przepełnić.
        var capacity = execution.Memory.GetCapacity(start.Address.Type);
        if (offset is < int.MinValue or > int.MaxValue || count is < 0 or > int.MaxValue)
        {
            execution.ReportAnomaly(element, OutOfRange);
            return false;
        }

        var index = start.Address.Index + offset;
        if (index < 0 || index + count > capacity)
        {
            execution.ReportAnomaly(element, OutOfRange);
            return false;
        }

        first = new OperandAddress(start.Address.Type, (int)index);
        return true;
    }

    /// <summary>Adres przesunięty o <paramref name="offset"/> operandów tego samego typu.</summary>
    public static OperandAddress At(OperandAddress first, int offset) => new(first.Type, first.Index + offset);

    public static long ReadInteger(PlcMemory memory, OperandAddress address)
    {
        if (address.Type.IsBit())
        {
            return memory.GetBit(address) ? 1 : 0;
        }

        return address.Type == OperandType.MF ? ToInteger(memory.GetFloat(address.Index)) : memory.GetNumber(address);
    }

    public static double ReadReal(PlcMemory memory, OperandAddress address) =>
        address.Type == OperandType.MF ? memory.GetFloat(address.Index) : ReadInteger(memory, address);

    public static void WriteInteger(PlcMemory memory, OperandAddress address, long value)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, value);
        }
        else if (address.Type.IsBit())
        {
            memory.SetBit(address, value != 0);
        }
        else
        {
            memory.SetNumber(address, value);
        }
    }

    public static void WriteReal(PlcMemory memory, OperandAddress address, double value)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, (float)value);
        }
        else
        {
            WriteInteger(memory, address, ToInteger(value));
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Zakresy mogą się nakładać tylko w obrębie jednego typu. Gdy cel leży wyżej niż źródło, kopiujemy od końca,
    // co daje wynik jak przy kopii przez bufor, bez alokacji w skanie.
    public static void CopyRange(PlcMemory memory, OperandAddress source, OperandAddress destination, int count)
    {
        var backwards = source.Type == destination.Type && destination.Index > source.Index;
        var real = source.Type == OperandType.MF || destination.Type == OperandType.MF;
        for (var step = 0; step < count; step++)
        {
            var i = backwards ? count - 1 - step : step;
            if (real)
            {
                WriteReal(memory, At(destination, i), ReadReal(memory, At(source, i)));
            }
            else
            {
                WriteInteger(memory, At(destination, i), ReadInteger(memory, At(source, i)));
            }
        }
    }

    // Rejestry mają najwyżej 32 bity, a rzutowanie NaN lub wartości spoza long daje wynik nieokreślony.
    private static long ToInteger(double value) =>
        double.IsFinite(value) ? (long)Math.Clamp(value, -4_294_967_296.0, 4_294_967_295.0) : 0;

    private static void LoadIndirect(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !HasOperands(element, execution, 2))
        {
            return;
        }

        var number = execution.ReadLong(element.Operands[0]);
        if (number < 0 || number >= execution.Memory.GetCapacity(OperandType.MI))
        {
            execution.ReportAnomaly(element, OutOfRange);
            return;
        }

        var value = execution.Memory.GetNumber(new OperandAddress(OperandType.MI, (int)number));
        execution.WriteLong(element, element.Operands[1], value);
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Operandy obu bloków: 0 = początek wektora, 1 = offset. Trzeci to cel odczytu albo wartość do zapisu.
    // Adres = indeks początku + wartość offsetu, typ operandu taki jak początku wektora.
    private static void Load(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power && TryResolve(element, execution, out var item))
        {
            execution.Copy(element, item, element.Operands[2]);
        }
    }

    private static void Store(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power && TryResolve(element, execution, out var item))
        {
            execution.Copy(element, element.Operands[2], item);
        }
    }

    private static bool TryResolve(CompiledElement element, LadderExecution execution, out CompiledOperand item)
    {
        item = null!;
        if (!HasOperands(element, execution, 3)
            || !TryRange(element, execution, element.Operands[0], execution.ReadLong(element.Operands[1]), 1, out var address))
        {
            return false;
        }

        item = new CompiledOperand { Kind = ElementOperandKind.Memory, Address = address };
        return true;
    }
}
