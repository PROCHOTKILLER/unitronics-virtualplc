namespace VisionSimulator.Core.Hmi;

/// <summary>Converts VisiLogic project color codes to ARGB: through the project palette or directly.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Color panels store in the displays an index into the <c>HMI_Palettes</c> table (0 = red, 6 = white, 7 = black).
/// Monochrome panels have no palette and store the color directly as 0x00BBGGRR (<see cref="Direct"/>).
/// </remarks>
public sealed class HmiPalette
{
    private const int EntryLength = 4;
    private readonly uint[]? _entries;

    private HmiPalette(uint[]? entries) => _entries = entries;

    /// <summary>Colors stored directly, without a palette.</summary>
    public static HmiPalette Direct { get; } = new(null);

    /// <summary>Whether color codes are palette indexes.</summary>
    public bool IsIndexed => _entries is not null;

    /// <summary>Reads a palette (4 B per entry: blue, green, red, entry number); empty data gives <see cref="Direct"/>.</summary>
    public static HmiPalette Parse(ReadOnlySpan<byte> data)
    {
        var count = data.Length / EntryLength;
        if (count == 0)
        {
            return Direct;
        }

        var entries = new uint[count];
        for (var i = 0; i < count; i++)
        {
            var entry = data.Slice(i * EntryLength, EntryLength);
            entries[i] = Opaque(entry[2], entry[1], entry[0]);
        }

        return new HmiPalette(entries);
    }

    /// <summary>Color of a code; a negative (transparent) code or one outside the palette gives <paramref name="fallbackArgb"/>.</summary>
    /// <remarks>
    /// [ERROR HANDLING AND EDGE CASES]
    /// Without a palette zero means "color not set": variables of monochrome panels have zero as both the text color and the
    /// background color. In a palette zero is an ordinary entry (red).
    /// </remarks>
    public uint Decode(int code, uint fallbackArgb)
    {
        if (_entries is not null)
        {
            return code >= 0 && code < _entries.Length ? _entries[code] : fallbackArgb;
        }

        return code > 0 ? Opaque((byte)code, (byte)(code >> 8), (byte)(code >> 16)) : fallbackArgb;
    }

    private static uint Opaque(byte red, byte green, byte blue) =>
        0xFF000000u | ((uint)red << 16) | ((uint)green << 8) | blue;
}
