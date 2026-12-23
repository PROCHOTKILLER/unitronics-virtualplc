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

    private const int UnitOffset = 6;

    public static byte[] CreateBuffer() => new byte[HeaderLength + MaxPduLength];

    /// <summary>Unit number (Slave ID) of the frame in the buffer.</summary>
    public static byte Unit(ReadOnlySpan<byte> buffer) => buffer[UnitOffset];

    /// <summary>Transaction number of the frame in the buffer.</summary>
    public static ushort Transaction(ReadOnlySpan<byte> buffer) => BinaryPrimitives.ReadUInt16BigEndian(buffer);

    /// <summary>Reads a frame into the buffer and returns the PDU length; 0 means the other side closed the connection.</summary>
    public static async Task<int> ReadAsync(
        NetworkStream stream,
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
            if (protocol != 0 || pduLength is < 1 or > MaxPduLength)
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
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 5);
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
        var range = request.Length >= 5
            ? TextFormat.Format(CoreText.Modbus_RequestRange, BinaryPrimitives.ReadUInt16BigEndian(request[1..]))
            : string.Empty;
        return TextFormat.Format(CoreText.Modbus_RequestRejected, request[0], range, reason);
    }
}
