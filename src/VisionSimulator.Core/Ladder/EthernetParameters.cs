using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Protocol selected in the Socket Init block; the values are those stored in the project.</summary>
internal enum EthernetProtocol : byte
{
    Tcp = 0,
    Udp = 1,
    UdpRaw = 2,
    Http = 3,
    TcpRaw = 4,
    Icmp = 5,
}

/// <summary>Binary parameters (MoreParamsBin) of an Ethernet block.</summary>
internal abstract record EthernetParameters;

/// <summary>Parameters of "Card Init".</summary>
internal sealed record CardInitParameters(EthernetAddress Gateway, EthernetAddress SubnetMask, EthernetAddress Address)
    : EthernetParameters;

/// <summary>Parameters of "Socket Init".</summary>
internal sealed record SocketInitParameters(int Socket, EthernetProtocol Protocol, bool IsServer) : EthernetParameters;

/// <summary>Parameters of "TCP Connect".</summary>
internal sealed record TcpConnectParameters(int Socket, EthernetAddress Address) : EthernetParameters;

/// <summary>Parameters of "TCP Close".</summary>
internal sealed record TcpCloseParameters(int Socket) : EthernetParameters;

/// <summary>IP address of a block: a constant, or a vector of four operands with one byte each.</summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// Only the first byte is kept, because it is the only part that the controller checks and the simulator never uses the
/// address itself.
/// </remarks>
internal readonly record struct EthernetAddress(byte FirstByte, OperandAddress? Vector)
{
    /// <summary>Whether the controller accepts the address: its first byte is not zero.</summary>
    public bool IsValid(PlcMemory memory) => Vector is { } vector ? memory.GetNumber(vector) != 0 : FirstByte != 0;
}

/// <summary>Parses MoreParamsBin of Ethernet blocks; null means a missing or an unsupported format.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Every block starts with the marker 0x64 and a zero byte. A value takes 6 bytes: 1 for a constant or 0 for an operand,
/// the operand type, and 4 bytes with the address bytes in reading order or the little-endian operand number. Card Init:
/// gateway at 2, subnet mask at 8, own address at 14. Socket Init: socket at 2, protocol at 3, 1 for a server at 4, port
/// at 6. TCP Connect: socket at 2, address at 4, port at 10. TCP Close: socket at 2. Confirmed by the vendor examples.
/// </remarks>
internal static class EthernetParameterReader
{
    private const byte Marker = 0x64;
    private const int CardInitSize = 20;
    private const int SocketInitSize = 12;
    private const int ConnectSize = 16;
    private const int CloseSize = 4;

    public static CardInitParameters? ReadCardInit(ReadOnlySpan<byte> data) =>
        HasFormat(data, CardInitSize)
        && ReadAddress(data[2..]) is { } gateway
        && ReadAddress(data[8..]) is { } subnetMask
        && ReadAddress(data[14..]) is { } address
            ? new CardInitParameters(gateway, subnetMask, address)
            : null;

    public static SocketInitParameters? ReadSocketInit(ReadOnlySpan<byte> data) =>
        HasFormat(data, SocketInitSize) && data[3] <= (byte)EthernetProtocol.Icmp && data[4] <= 1
            ? new SocketInitParameters(data[2], (EthernetProtocol)data[3], data[4] == 1)
            : null;

    public static TcpConnectParameters? ReadConnect(ReadOnlySpan<byte> data) =>
        HasFormat(data, ConnectSize) && ReadAddress(data[4..]) is { } address
            ? new TcpConnectParameters(data[2], address)
            : null;

    public static TcpCloseParameters? ReadClose(ReadOnlySpan<byte> data) =>
        HasFormat(data, CloseSize) ? new TcpCloseParameters(data[2]) : null;

    private static bool HasFormat(ReadOnlySpan<byte> data, int size) => data.Length == size && data[0] == Marker;

    private static EthernetAddress? ReadAddress(ReadOnlySpan<byte> field)
    {
        switch (field[0])
        {
            case 1:
                return new EthernetAddress(field[2], null);
            case 0 when VisiLogicOperandCodes.TryGetOperandType(field[1], out var type):
                return new EthernetAddress(0, new OperandAddress(type, BinaryPrimitives.ReadInt32LittleEndian(field[2..])));
            default:
                return null;
        }
    }
}
