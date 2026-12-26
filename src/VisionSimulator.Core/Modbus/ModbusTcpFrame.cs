using System.Buffers.Binary;
using System.Net.Sockets;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus TCP frames (MBAP header and PDU) of a server and of a master.</summary>
internal static class ModbusTcpFrame
{
    public const int HeaderLength = 7;
    public const int MaxPduLength = 253;

    // [INTENT AND RATIONALE]
    // The vendor allows 500 bytes for each direction of "Read/Write Mix", twice as much as a standard frame. Only the
    // connections of the program accept such a frame; the server of the terminals keeps the limit of the standard.
    private const int MaxProgramPduLength = 512;

    private const int UnitOffset = 6;

    private const uint KeepAliveTimeMs = 10_000;

    private const uint KeepAliveIntervalMs = 1_000;

    /// <summary>Buffer for a frame of the standard length; its size is the limit used by <see cref="ReadAsync"/>.</summary>
    public static byte[] CreateBuffer() => new byte[HeaderLength + MaxPduLength];

    /// <summary>Buffer for the connections of the MODBUS blocks of the program, which also use longer vendor frames.</summary>
    public static byte[] CreateProgramBuffer() => new byte[HeaderLength + MaxProgramPduLength];

    /// <summary>Unit number (Slave ID) of the frame in the buffer.</summary>
    public static byte Unit(ReadOnlySpan<byte> buffer) => buffer[UnitOffset];

    /// <summary>Transaction number of the frame in the buffer.</summary>
    public static ushort Transaction(ReadOnlySpan<byte> buffer) => BinaryPrimitives.ReadUInt16BigEndian(buffer);

    /// <summary>Reads a frame into the buffer and returns the PDU length; 0 means the other side closed the connection.</summary>
    public static async Task<int> ReadAsync(
        Stream stream,
        byte[] buffer,
        int idleTimeoutSeconds,
        CancellationToken serverToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        if (idleTimeoutSeconds > 0)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(idleTimeoutSeconds));
        }

        try
        {
            var read = await stream.ReadAtLeastAsync(
                buffer.AsMemory(0, HeaderLength),
                HeaderLength,
                throwOnEndOfStream: false,
                idle.Token).ConfigureAwait(false);
            if (read == 0)
            {
                return 0;
            }

            if (read < HeaderLength)
            {
                throw new EndOfStreamException(CoreText.Modbus_HeaderInterrupted);
            }

            var protocol = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2));
            var pduLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4)) - 1;
            if (protocol != 0 || pduLength < 1 || pduLength > buffer.Length - HeaderLength)
            {
                // [ERROR HANDLING AND EDGE CASES]
                // After a bad header the start of the next frame is unknown, so the connection is closed.
                throw new InvalidDataException(TextFormat.Format(CoreText.Modbus_HeaderInvalid, protocol, pduLength + 1));
            }

            await stream.ReadExactlyAsync(buffer.AsMemory(HeaderLength, pduLength), idle.Token).ConfigureAwait(false);
            return pduLength;
        }
        catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
        {
            throw new TimeoutException(TextFormat.Format(CoreText.Net_IdleTimeout, idleTimeoutSeconds));
        }
    }

    /// <summary>Request frame of a master.</summary>
    public static byte[] CreateRequest(ushort transaction, byte unit, ReadOnlySpan<byte> pdu)
    {
        var request = new byte[HeaderLength + pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(request, transaction);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4), (ushort)(pdu.Length + 1));
        request[UnitOffset] = unit;
        pdu.CopyTo(request.AsSpan(HeaderLength));
        return request;
    }

    /// <summary>Response frame for the request in the buffer.</summary>
    public static byte[] CreateResponse(ReadOnlySpan<byte> request, ReadOnlySpan<byte> pdu)
    {
        // [ALGORITHM AND MATH]
        // MBAP header: transaction number and protocol from the request, new length (unit + PDU), unit number.
        var response = new byte[HeaderLength + pdu.Length];
        request[..HeaderLength].CopyTo(response);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(4), (ushort)(pdu.Length + 1));
        pdu.CopyTo(response.AsSpan(HeaderLength));
        return response;
    }

    public static void EnableKeepAlive(Socket socket)
    {
        // [INTENT AND RATIONALE]
        // Windows 7 and 8.1 have no socket options for the keep-alive times, only this control code (tcp_keepalive:
        // on, idle time and interval in milliseconds). The number of probes is fixed by Windows (10).
        var settings = new byte[3 * sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(settings, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(settings.AsSpan(sizeof(uint)), KeepAliveTimeMs);
        BinaryPrimitives.WriteUInt32LittleEndian(settings.AsSpan(2 * sizeof(uint)), KeepAliveIntervalMs);
        socket.IOControl(IOControlCode.KeepAliveValues, settings, null);
    }

    /// <summary>Log message about a request answered with an exception.</summary>
    public static string DescribeRejection(ReadOnlySpan<byte> request, ReadOnlySpan<byte> response)
    {
        var reason = (ModbusExceptionCode)response[1] switch
        {
            ModbusExceptionCode.IllegalFunction => CoreText.Modbus_ReasonFunction,
            ModbusExceptionCode.IllegalDataAddress => CoreText.Modbus_ReasonAddress,
            _ => CoreText.Modbus_ReasonData,
        };

        // [INTENT AND RATIONALE]
        // The vendor functions of the simulator (100 and 101) have no 16-bit address after the code.
        var range = request.Length >= 5 && request[0] < ModbusDataTablePdu.Function
            ? TextFormat.Format(CoreText.Modbus_RequestRange, BinaryPrimitives.ReadUInt16BigEndian(request[1..]))
            : string.Empty;
        return TextFormat.Format(CoreText.Modbus_RequestRejected, request[0], range, reason);
    }
}
