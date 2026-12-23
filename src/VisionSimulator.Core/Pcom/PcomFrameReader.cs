using System.Text;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Frame received from TCP: ASCII text and an optional 6-byte PCOM/TCP header that the response must repeat.
/// </summary>
internal sealed record PcomFrame(byte[]? Header, string Text)
{
    /// <summary>Response bytes; with a TCP header, copies the first 4 bytes and sets the new length (little-endian).</summary>
    public byte[] BuildResponse(string response)
    {
        var payload = Encoding.ASCII.GetBytes(response);
        if (Header is null)
        {
            return payload;
        }

        var result = new byte[PcomFrameReader.HeaderLength + payload.Length];
        Array.Copy(Header, result, 4);
        result[4] = (byte)(payload.Length & 0xFF);
        result[5] = (byte)((payload.Length >> 8) & 0xFF);
        payload.CopyTo(result, PcomFrameReader.HeaderLength);
        return result;
    }
}

/// <summary>Reads PCOM frames from a TCP stream: raw ASCII ending with CR, or ASCII preceded by a TCP header.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The header is recognized by bytes 2 and 3 equal to 0x65 0x00 (protocol identifier); a raw frame starts
/// with "/" and has command letters or digits at these positions, so the two modes do not mix.
/// [ERROR HANDLING AND EDGE CASES]
/// The transaction identifier is a binary number and may have bytes equal to CR, LF or space. Line endings and whitespace
/// may therefore be interpreted only after four bytes are read and a header is ruled out.
/// [WARNINGS AND CONSEQUENCES]
/// Header layout: transaction id[2], protocol 0x65 = ASCII, 0x00, length LE[2].
/// The PCOM binary protocol (header 0x66) is not supported; such a frame closes the connection with a log entry.
/// </remarks>
internal static class PcomFrameReader
{
    public const int HeaderLength = 6;

    private const int PrefixLength = 4;

    /// <summary>Reads one frame; returns null when the connection is closed cleanly between frames.</summary>
    /// <exception cref="InvalidDataException">The frame exceeds the limit or has an invalid length.</exception>
    /// <exception cref="EndOfStreamException">The connection was closed in the middle of a frame.</exception>
    public static async Task<PcomFrame?> ReadAsync(Stream stream, int maxLength, CancellationToken cancellationToken)
    {
        var one = new byte[1];
        var bytes = new List<byte>(64);

        while (true)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return bytes.TrueForAll(IsSeparator)
                    ? null
                    : throw new EndOfStreamException(CoreText.Pcom_FrameInterrupted);
            }

            var value = one[0];
            bytes.Add(value);

            if (bytes.Count < PrefixLength)
            {
                continue;
            }

            if (bytes.Count == PrefixLength)
            {
                if (bytes[2] == 0x65 && bytes[3] == 0x00)
                {
                    return await ReadTcpFrameAsync(stream, bytes, maxLength, cancellationToken).ConfigureAwait(false);
                }

                if (bytes[2] == 0x66 && bytes[3] == 0x00)
                {
                    throw new InvalidDataException(CoreText.Pcom_BinaryUnsupported);
                }

                DropLeadingSeparators(bytes);
                continue;
            }

            if (value == (byte)PcomAsciiCodec.Terminator)
            {
                return new PcomFrame(null, Encoding.ASCII.GetString([.. bytes]));
            }

            if (bytes.Count > maxLength)
            {
                throw new InvalidDataException(TextFormat.Format(CoreText.Pcom_FrameTooLong, maxLength));
            }
        }
    }

    /// <summary>Removes leading whitespace and a truncated fragment ending with CR (shorter than any command) from a raw frame.</summary>
    private static void DropLeadingSeparators(List<byte> bytes)
    {
        bytes.RemoveRange(0, bytes.LastIndexOf((byte)PcomAsciiCodec.Terminator) + 1);
        var start = bytes.FindIndex(value => !IsSeparator(value));
        bytes.RemoveRange(0, start < 0 ? bytes.Count : start);
    }

    private static bool IsSeparator(byte value) => value is (byte)'\r' or (byte)'\n' or (byte)' ';

    private static async Task<PcomFrame> ReadTcpFrameAsync(
        Stream stream, List<byte> firstBytes, int maxLength, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderLength];
        firstBytes.CopyTo(header);
        await stream.ReadExactlyAsync(header.AsMemory(4, 2), cancellationToken).ConfigureAwait(false);

        var length = header[4] | (header[5] << 8);
        if (length < 1 || length > maxLength)
        {
            throw new InvalidDataException(TextFormat.Format(CoreText.Pcom_LengthOutOfRange, length, maxLength));
        }

        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return new PcomFrame(header, Encoding.ASCII.GetString(payload));
    }
}
