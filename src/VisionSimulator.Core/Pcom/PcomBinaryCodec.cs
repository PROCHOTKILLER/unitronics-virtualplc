using System.Buffers.Binary;

namespace VisionSimulator.Core.Pcom;

/// <summary>Codec of PCOM Binary messages: a header of 24 bytes, the details section and a footer of 3 bytes (little-endian).</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Header: 0–5 "/_OPLC", 6 controller identifier, 7 0xFE, 8 1, 9–11 0, 12 command, 13 0, 14–19 command parameters,
/// 20–21 details length, 22–23 checksum of bytes 0–21. Footer: checksum of the details and "\".
/// The checksum is the two's complement of the 16-bit sum of the bytes.
/// A response has bytes 6 and 7 swapped and 0x80 added to the command. The description calls byte 9 reserved, but the
/// checksums of all its response examples are correct only when this byte is 1.
/// </remarks>
internal static class PcomBinaryCodec
{
    public const int HeaderLength = 24;
    public const int ParametersOffset = 14;
    public const int ParametersLength = 6;

    /// <summary>The longest message that the controller accepts and sends.</summary>
    public const int MaxMessageLength = 500;

    public const int MaxDetailsLength = MaxMessageLength - HeaderLength - FooterLength;

    /// <summary>Command number of an error response.</summary>
    public const byte ErrorCommand = 0xFF;

    private const int FooterLength = 3;
    private const int ResponseMarkOffset = 9;
    private const int CommandOffset = 12;
    private const int DetailsLengthOffset = 20;
    private const int HeaderChecksumOffset = 22;
    private const byte ResponseFlag = 0x80;
    private const byte EndMarker = 0x5C;

    private static ReadOnlySpan<byte> StartMarker => "/_OPLC"u8;

    /// <summary>Whether the bytes begin like a message, so that a response to them can be built.</summary>
    public static bool IsMessage(ReadOnlySpan<byte> message) =>
        message.Length >= HeaderLength + FooterLength && message.StartsWith(StartMarker);

    /// <summary>Checks the length, both checksums and the end marker of a message.</summary>
    public static bool IsIntact(ReadOnlySpan<byte> message)
    {
        if (!IsMessage(message)
            || message.Length > MaxMessageLength
            || message.Length != HeaderLength + FooterLength + ReadUInt16(message, DetailsLengthOffset))
        {
            return false;
        }

        return ReadUInt16(message, HeaderChecksumOffset) == Checksum(message[..HeaderChecksumOffset])
            && ReadUInt16(message, message.Length - FooterLength) == Checksum(Details(message))
            && message[^1] == EndMarker;
    }

    public static byte Command(ReadOnlySpan<byte> message) => message[CommandOffset];

    public static ReadOnlySpan<byte> Parameters(ReadOnlySpan<byte> message) => message.Slice(ParametersOffset, ParametersLength);

    public static ReadOnlySpan<byte> Details(ReadOnlySpan<byte> message) => message[HeaderLength..^FooterLength];

    /// <summary>Builds a request message (used by clients and tests).</summary>
    public static byte[] BuildRequest(byte unitId, byte command, ReadOnlySpan<byte> parameters, ReadOnlySpan<byte> details)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        header.Clear();
        StartMarker.CopyTo(header);
        header[6] = unitId;
        header[7] = 0xFE;
        header[8] = 1;
        header[CommandOffset] = command;
        parameters.CopyTo(header.Slice(ParametersOffset, ParametersLength));
        return Seal(header, details);
    }

    /// <summary>Builds the response to a request; the other header bytes are repeated as the controller does.</summary>
    public static byte[] BuildResponse(ReadOnlySpan<byte> request, ReadOnlySpan<byte> details) =>
        BuildReply(request, (byte)(Command(request) | ResponseFlag), details);

    /// <summary>Builds an error response without details.</summary>
    public static byte[] BuildError(ReadOnlySpan<byte> request) => BuildReply(request, ErrorCommand, []);

    public static ushort Checksum(ReadOnlySpan<byte> bytes)
    {
        var sum = 0;
        foreach (var value in bytes)
        {
            sum += value;
        }

        return unchecked((ushort)-sum);
    }

    private static byte[] BuildReply(ReadOnlySpan<byte> request, byte command, ReadOnlySpan<byte> details)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        request[..HeaderLength].CopyTo(header);
        (header[6], header[7]) = (header[7], header[6]);
        header[ResponseMarkOffset] = 1;
        header[CommandOffset] = command;
        return Seal(header, details);
    }

    private static byte[] Seal(ReadOnlySpan<byte> header, ReadOnlySpan<byte> details)
    {
        var message = new byte[HeaderLength + details.Length + FooterLength];
        header.CopyTo(message);
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(DetailsLengthOffset), (ushort)details.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(
            message.AsSpan(HeaderChecksumOffset), Checksum(message.AsSpan(0, HeaderChecksumOffset)));
        details.CopyTo(message.AsSpan(HeaderLength));
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(message.Length - FooterLength), Checksum(details));
        message[^1] = EndMarker;
        return message;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
}
