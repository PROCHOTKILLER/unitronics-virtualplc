using System.Globalization;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Codec of PCOM ASCII frames: <c>/UUCCdata KK\r</c>, where UU is the unit identifier (2 hex digits), CC is the command
/// (2 or 3 letters), KK is the checksum (2 hex digits). A response has the <c>/A</c> prefix, and an error <c>/E</c>.
/// </summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// The checksum is the sum of the character codes between "/" and the checksum (excluding both) modulo 256, in uppercase hex.
/// [WARNINGS AND CONSEQUENCES]
/// Agreement of the checksum algorithm with the Unitronics documentation was confirmed only on the sample frame from the tests.
/// </remarks>
public static class PcomAsciiCodec
{
    public const char StartMarker = '/';
    public const char Terminator = '\r';

    private const int MinimumFrameLength = 7;

    /// <summary>Checksum (2 hex characters, uppercase) of the content between "/" and the checksum.</summary>
    public static string Checksum(ReadOnlySpan<char> body)
    {
        var sum = 0;
        foreach (var character in body)
        {
            sum += character;
        }

        return (sum & 0xFF).ToString("X2", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Three-letter PCOM ASCII commands. They are recognized before two-letter ones, because the hex address after a command
    /// may start with a letter A–F (e.g. <c>SNL</c> vs <c>SN</c> + address), so letters alone do not give the command length.
    /// </summary>
    public static readonly IReadOnlySet<string> ThreeLetterCommands = new HashSet<string>(StringComparer.Ordinal)
    {
        "RNL", "RNH", "RND", "RNJ", "RNF", "SNL", "SNH", "SND", "SNJ", "SNF", "CCR", "CCS", "CCI", "CCE",
    };

    /// <summary>
    /// Builds an <c>/A</c> response frame ending with CR; the checksum covers the identifier, the command and the data
    /// (without the <c>A</c> character).
    /// </summary>
    /// <remarks>
    /// [WARNINGS AND CONSEQUENCES]
    /// The response repeats only the first two characters of the command (<c>RNL</c> → <c>RN</c>), as a V350 controller does.
    /// The checksum range in a response follows the PCOM ASCII protocol description; to be confirmed with a Unitronics client
    /// (Remote Operator / UniDownloader) or a PCOM library.
    /// </remarks>
    public static string BuildResponse(string unitId, string command, string data)
    {
        ArgumentNullException.ThrowIfNull(command);

        var body = $"{unitId}{command[..Math.Min(command.Length, 2)]}{data}";
        return $"{StartMarker}A{body}{Checksum(body)}{Terminator}";
    }

    /// <summary>Builds an <c>/E</c> error frame with the code in two hex digits.</summary>
    public static string BuildError(string unitId, PcomErrorCode code) =>
        Seal($"E{unitId}{((byte)code).ToString("X2", CultureInfo.InvariantCulture)}");

    /// <summary>Builds a request frame (used by clients and tests).</summary>
    public static string BuildRequest(string unitId, string command, string data) =>
        Seal($"{unitId}{command}{data}");

    /// <summary>Writes a number as hex with a fixed number of digits (uppercase).</summary>
    public static string FormatHex(uint value, int digits) =>
        value.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>Reads a hex number; rejects characters other than hex digits (spaces, signs, prefixes).</summary>
    public static bool TryParseHex(ReadOnlySpan<char> text, out uint value)
    {
        value = 0;
        if (text.IsEmpty || text.Length > 8)
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Parses a request frame (with or without a trailing CR/LF). On a checksum error <paramref name="request"/>
    /// contains the recognized fields, so that the server can answer to the correct unit identifier.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> frame, out PcomRequest request, out PcomErrorCode error)
    {
        request = new PcomRequest("00", string.Empty, string.Empty);
        error = PcomErrorCode.BadFrame;

        var text = frame.TrimEnd("\r\n");
        if (text.Length < MinimumFrameLength || text[0] != StartMarker)
        {
            return false;
        }

        var body = text[1..^2];
        foreach (var character in body)
        {
            if (character is < ' ' or > '~')
            {
                return false;
            }
        }

        var unit = body[..2];
        var commandLength = body.Length >= 5 && ThreeLetterCommands.Contains(body.Slice(2, 3).ToString()) ? 3 : 2;
        var command = body.Slice(2, commandLength);
        if (!TryParseHex(unit, out _) || !char.IsAsciiLetterUpper(command[0]) || !char.IsAsciiLetterUpper(command[1]))
        {
            return false;
        }

        request = new PcomRequest(unit.ToString(), command.ToString(), body[(2 + commandLength)..].ToString());
        if (!MemoryExtensions.Equals(text[^2..], Checksum(body), StringComparison.OrdinalIgnoreCase))
        {
            error = PcomErrorCode.BadChecksum;
            return false;
        }

        error = PcomErrorCode.None;
        return true;
    }

    private static string Seal(string body) => $"{StartMarker}{body}{Checksum(body)}{Terminator}";
}
