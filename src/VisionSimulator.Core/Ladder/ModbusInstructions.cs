using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// MODBUS function blocks of the slave side: Configuration, Scan and ScanEX in the serial (1601xx) and IP (1603xx)
/// families, and COM Init (1400).
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The parameters of a Configuration are read only when it is activated, and the blocks that belong to one configuration
/// share its number (MoreParamsLng). The port parameters have no effect: masters connect to
/// <see cref="ProgramModbusServer"/>, whatever port the program selects.
/// </remarks>
internal static class ModbusInstructions
{
    private const int ComInitOpcode = 1400;
    private const int SerialFamily = 1601;
    private const int IpFamily = 1603;
    private const int FamilySize = 100;
    private const int ConfigurationBlock = 1;
    private const int ScanBlock = 2;
    private const int ScanExBlock = 15;

    private const int NetworkIdOperand = 1;
    private const int InProgressOperand = 4;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Block(ComInitOpcode, "COM-INIT", static (_, _) => { });
        foreach (var (family, prefix) in new[] { (SerialFamily, "MB"), (IpFamily, "MBIP") })
        {
            yield return Block((family * FamilySize) + ConfigurationBlock, $"{prefix}-CFG", Configure);
            yield return Block((family * FamilySize) + ScanBlock, $"{prefix}-SCAN", Scan);
            yield return Block((family * FamilySize) + ScanExBlock, $"{prefix}-SCANEX", Scan);
        }
    }

    // [INTENT AND RATIONALE]
    // The width of these blocks in the grid is not confirmed, so it follows from the elements around the block.
    private static InstructionDefinition Block(int opcode, string name, Action<CompiledElement, LadderExecution> body) =>
        new(
            opcode,
            name,
            InstructionRole.Action,
            InstructionRegistry.DefaultBlockWidth,
            Action: (element, execution, power) =>
            {
                if (power)
                {
                    body(element, execution);
                }
            },
            WidthFromLayout: true);

    private static void Configure(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        if (operands.Length <= NetworkIdOperand)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_OperandInvalid);
            return;
        }

        var networkId = execution.ReadLong(operands[NetworkIdOperand]);
        if (networkId is < byte.MinValue or > byte.MaxValue)
        {
            execution.ReportAnomaly(element, TextFormat.Format(CoreText.Ladder_ModbusNetworkId, networkId));
            return;
        }

        if (operands.Length > InProgressOperand)
        {
            execution.WriteBit(element, operands[InProgressOperand], false);
        }

        execution.Modbus?.Activate(InstanceOf(element), (byte)networkId);
    }

    // [INTENT AND RATIONALE]
    // Scan and ScanEX differ in the controller in the handling of odd addresses in the 32-bit areas. The vendor help
    // contradicts the vendor examples there, so both blocks follow the examples (see ModbusProgramMap).
    private static void Scan(CompiledElement element, LadderExecution execution) =>
        execution.Modbus?.Answer(InstanceOf(element), execution.Memory, execution.ModbusMap);

    private static ModbusInstance InstanceOf(CompiledElement element) => new(element.Type / FamilySize, element.MoreParamsLng);
}
