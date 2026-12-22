using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Adresowanie pośrednie: odczyt (Vector Load, 1217) i zapis (Vector Store, 1218) operandu „początek + offset”.</summary>
internal static class VectorInstructions
{
    private const int BlockWidth = 6;

    public const int LoadOpcode = 1217;
    public const int StoreOpcode = 1218;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(LoadOpcode, "VLOAD", InstructionRole.Action, BlockWidth, Action: Load);
        yield return new(StoreOpcode, "VSTORE", InstructionRole.Action, BlockWidth, Action: Store);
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
        item = element.Operands.Length > 0 ? element.Operands[0] : new CompiledOperand { Kind = ElementOperandKind.Constant };
        if (element.Operands.Length < 3 || !item.IsMemory)
        {
            execution.ReportAnomaly(element, "blok wektorowy bez kompletu operandów");
            return false;
        }

        var start = item.Address;
        var index = start.Index + execution.ReadLong(element.Operands[1]);

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Offset wyprowadzający poza obszar pamięci (także ujemny): bez odczytu i zapisu, żeby nie zmienić obcego rejestru.
        if (index is < 0 or > int.MaxValue || !execution.Memory.Contains(new OperandAddress(start.Type, (int)index)))
        {
            execution.ReportAnomaly(element, "offset wektora poza zakresem pamięci");
            return false;
        }

        item = new CompiledOperand
        {
            Kind = ElementOperandKind.Memory,
            Address = new OperandAddress(start.Type, (int)index),
        };
        return true;
    }
}
