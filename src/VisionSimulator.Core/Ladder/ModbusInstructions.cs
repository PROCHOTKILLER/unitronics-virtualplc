using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// MODBUS function blocks shared by both sides or used by the slave side: Configuration, Scan, ScanEX and Scan 32 in the
/// serial (1601xx) and IP (1603xx) families, and COM Init (1400).
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The parameters of a Configuration are read only when it is activated, and the blocks that belong to one configuration
/// share its number (MoreParamsLng). The port parameter selects only the socket shown in <see cref="EthernetState"/>: masters
/// connect to <see cref="ProgramModbusServer"/>, and the requests of <see cref="ModbusMasterInstructions"/> leave through
/// <see cref="ModbusSlaveLink"/>, whatever port the program selects.
/// </remarks>
internal static class ModbusInstructions
{
    public const int SerialFamily = 1601;
    public const int IpFamily = 1603;

    private const int ComInitOpcode = 1400;
    private const int FamilySize = 100;
    private const int ConfigurationBlock = 1;
    private const int ScanBlock = 2;
    private const int ScanExBlock = 15;
    private const int Scan32Block = 19;

    private const int PortOperand = 0;
    private const int NetworkIdOperand = 1;
    private const int TimeoutOperand = 2;
    private const int RetriesOperand = 3;
    private const int InProgressOperand = 4;

    // The port operand of the IP family: 128 is socket 0.
    private const int FirstSocketPort = 128;

    private const int TimeoutUnitMs = 10;
    private const int MaxTimeoutUnits = 360_000;
    private const int MaxRetries = ushort.MaxValue;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Block(ComInitOpcode, "COM-INIT", static (_, _, _) => { });
        foreach (var (family, prefix) in new[] { (SerialFamily, "MB"), (IpFamily, "MBIP") })
        {
            yield return Block(family, ConfigurationBlock, $"{prefix}-CFG", Configure);
            yield return Block(family, ScanBlock, $"{prefix}-SCAN", WithPower(static (e, x) => Scan(e, x)));
            yield return Block(family, ScanExBlock, $"{prefix}-SCANEX", WithPower(static (e, x) => Scan(e, x)));
            yield return Block(family, Scan32Block, $"{prefix}-SCAN32", WithPower(static (e, x) => Scan(e, x, scan32: true)));
        }
    }

    public static InstructionDefinition Block(int family, int number, string name, ActionHandler action) =>
        Block((family * FamilySize) + number, name, action);

    /// <summary>Handler that does its work only in the scans in which the block has power.</summary>
    public static ActionHandler WithPower(Action<CompiledElement, LadderExecution> body) =>
        (element, execution, power) =>
        {
            if (power)
            {
                body(element, execution);
            }
        };

    /// <summary>Configuration to which the block belongs.</summary>
    public static ModbusInstance InstanceOf(CompiledElement element) => new(element.Type / FamilySize, element.MoreParamsLng);

    // [INTENT AND RATIONALE]
    // The width of these blocks in the grid is not confirmed, so it follows from the elements around the block.
    public static InstructionDefinition Block(int opcode, string name, ActionHandler action) =>
        new(
            opcode,
            name,
            InstructionRole.Action,
            InstructionRegistry.DefaultBlockWidth,
            Action: action,
            WidthFromLayout: true);

    // [INTENT AND RATIONALE]
    // The block is usually activated once, but it has to be scanned in every cycle: this is when a request of the master
    // side gets its answer.
    private static void Configure(CompiledElement element, LadderExecution execution, bool power)
    {
        var session = execution.ModbusMasters[InstanceOf(element)];
        session.Poll(execution);
        if (power)
        {
            Activate(element, execution, session);
        }
    }

    private static void Activate(CompiledElement element, LadderExecution execution, ModbusMasterSession session)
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

        var timeoutMs = ReadParameter(element, execution, TimeoutOperand, MaxTimeoutUnits) * TimeoutUnitMs;
        session.Activate(
            element,
            execution,
            TimeSpan.FromMilliseconds(timeoutMs),
            ReadParameter(element, execution, RetriesOperand, MaxRetries),
            operands.Length > InProgressOperand ? operands[InProgressOperand] : null);
        var instance = InstanceOf(element);
        execution.Modbus?.Activate(instance, (byte)networkId);
        if (instance.Family == IpFamily)
        {
            execution.Ethernet.AssignModbus(execution.Memory, instance, execution.ReadLong(operands[PortOperand]) - FirstSocketPort);
        }
    }

    private static int ReadParameter(CompiledElement element, LadderExecution execution, int index, int maximum) =>
        element.Operands.Length > index
            ? (int)Math.Clamp(execution.ReadLong(element.Operands[index]), 0, maximum)
            : 0;

    // [INTENT AND RATIONALE]
    // Scan and ScanEX differ in the controller in the handling of odd addresses in the 32-bit areas. The vendor help
    // contradicts the vendor examples there, so both blocks follow the examples (see ModbusProgramMap).
    private static void Scan(CompiledElement element, LadderExecution execution, bool scan32 = false)
    {
        if (execution.Modbus is not { } bus)
        {
            return;
        }

        var instance = InstanceOf(element);
        var (received, sent) = bus.Answer(instance, execution.Memory, execution.ModbusMap, scan32);
        if (received > 0)
        {
            execution.Ethernet.CountTraffic(execution.Memory, instance, sent, received, isSlave: true);
        }
    }
}
