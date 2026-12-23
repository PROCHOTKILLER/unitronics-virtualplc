using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Ethernet blocks: Card Init, Socket Init, TCP Connect, TCP Close, Set PLC Name and, for the V700, Read Socket Status.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The blocks only change <see cref="EthernetState"/>, so that a program that waits for a connected socket goes on. The
/// addresses and ports in the project have no effect (see <see cref="EthernetState"/>), and neither does the PLC name.
/// </remarks>
internal static class EthernetInstructions
{
    private const int CardInitOpcode = 1405;
    private const int SocketInitOpcode = 1406;
    private const int ConnectOpcode = 1407;
    private const int CloseOpcode = 1408;
    private const int PlcNameOpcode = 1417;
    private const int SocketStatusOpcode = 1837;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Block<CardInitParameters>(CardInitOpcode, "ETH-CARD-INIT", InitializeCard);
        yield return Block<SocketInitParameters>(SocketInitOpcode, "ETH-SOCKET-INIT", InitializeSocket);
        yield return Block<TcpConnectParameters>(ConnectOpcode, "TCP-CONNECT", Connect);
        yield return Block<TcpCloseParameters>(CloseOpcode, "TCP-CLOSE", Close);
        yield return ModbusInstructions.Block(PlcNameOpcode, "ETH-PLC-NAME", static (_, _, _) => { });
        yield return ModbusInstructions.Block(SocketStatusOpcode, "ETH-SOCKET-STATUS", ModbusInstructions.WithPower(ReadStatus));
    }

    /// <summary>Parameters of the block; null for other elements and for parameters that could not be read.</summary>
    public static EthernetParameters? Parse(LadderElement element) => element.Type switch
    {
        CardInitOpcode => EthernetParameterReader.ReadCardInit(element.MoreParams.Span),
        SocketInitOpcode => EthernetParameterReader.ReadSocketInit(element.MoreParams.Span),
        ConnectOpcode => EthernetParameterReader.ReadConnect(element.MoreParams.Span),
        CloseOpcode => EthernetParameterReader.ReadClose(element.MoreParams.Span),
        _ => null,
    };

    private static InstructionDefinition Block<T>(int opcode, string name, Action<CompiledElement, LadderExecution, T> body)
        where T : EthernetParameters =>
        ModbusInstructions.Block(opcode, name, ModbusInstructions.WithPower((element, execution) =>
        {
            if (element.Ethernet is T parameters)
            {
                body(element, execution, parameters);
            }
            else
            {
                execution.ReportAnomaly(element, CoreText.Ladder_EthernetParameters);
            }
        }));

    private static void InitializeCard(CompiledElement element, LadderExecution execution, CardInitParameters parameters)
    {
        var memory = execution.Memory;
        var isValid = parameters.Gateway.IsValid(memory)
            && parameters.SubnetMask.IsValid(memory)
            && parameters.Address.IsValid(memory);
        if (!execution.Ethernet.InitializeCard(memory, isValid))
        {
            execution.ReportAnomaly(element, CoreText.Ladder_EthernetAddress);
        }
    }

    private static void InitializeSocket(CompiledElement element, LadderExecution execution, SocketInitParameters parameters)
    {
        if (HasSocket(element, execution, parameters.Socket))
        {
            execution.Ethernet.InitializeSocket(execution.Memory, parameters.Socket, parameters.Protocol, parameters.IsServer);
        }
    }

    private static void Connect(CompiledElement element, LadderExecution execution, TcpConnectParameters parameters)
    {
        if (!HasSocket(element, execution, parameters.Socket))
        {
            return;
        }

        if (!execution.Ethernet.IsTcp(parameters.Socket))
        {
            execution.ReportAnomaly(element, TextFormat.Format(CoreText.Ladder_EthernetNotTcp, parameters.Socket));
            return;
        }

        if (!execution.Ethernet.Connect(execution.Memory, parameters.Socket, parameters.Address.IsValid(execution.Memory)))
        {
            execution.ReportAnomaly(element, CoreText.Ladder_EthernetAddress);
        }
    }

    private static void Close(CompiledElement element, LadderExecution execution, TcpCloseParameters parameters)
    {
        if (HasSocket(element, execution, parameters.Socket))
        {
            execution.Ethernet.Close(execution.Memory, parameters.Socket);
        }
    }

    // Operands: socket number, parameter number, result.
    private static void ReadStatus(CompiledElement element, LadderExecution execution)
    {
        if (!VectorInstructions.HasOperands(element, execution, 3))
        {
            return;
        }

        var socket = execution.ReadLong(element.Operands[0]);
        if (!HasSocket(element, execution, socket))
        {
            return;
        }

        var parameter = execution.ReadLong(element.Operands[1]);
        if (execution.Ethernet.Query((int)socket, parameter) is { } value)
        {
            execution.WriteLong(element, element.Operands[2], value);
        }
        else
        {
            execution.ReportAnomaly(element, TextFormat.Format(CoreText.Ladder_EthernetQuery, parameter));
        }
    }

    private static bool HasSocket(CompiledElement element, LadderExecution execution, long socket)
    {
        if (execution.Ethernet.HasSocket(socket))
        {
            return true;
        }

        execution.ReportAnomaly(element, TextFormat.Format(CoreText.Ladder_EthernetSocket, socket));
        return false;
    }
}
