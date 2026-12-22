namespace VisionSimulator.Core.Hmi;

/// <summary>Zamienia kody kolorów projektu VisiLogic na ARGB: przez paletę projektu albo wprost.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Panele kolorowe zapisują w ekranach indeks tabeli <c>HMI_Palettes</c> (0 = czerwony, 6 = biały, 7 = czarny).
/// Panele monochromatyczne nie mają palety i zapisują kolor wprost jako 0x00BBGGRR (<see cref="Direct"/>).
/// </remarks>
public sealed class HmiPalette
{
    private const int EntryLength = 4;
    private readonly uint[]? _entries;

    private HmiPalette(uint[]? entries) => _entries = entries;

    /// <summary>Kolory zapisane wprost, bez palety.</summary>
    public static HmiPalette Direct { get; } = new(null);

    /// <summary>Czy kody kolorów są indeksami palety.</summary>
    public bool IsIndexed => _entries is not null;

    /// <summary>Czyta paletę (4 B na wpis: niebieski, zielony, czerwony, numer wpisu); puste dane dają <see cref="Direct"/>.</summary>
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

    /// <summary>Kolor kodu; kod ujemny (przezroczysty) lub spoza palety zwraca <paramref name="fallbackArgb"/>.</summary>
    /// <remarks>
    /// [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    /// Bez palety zero oznacza „kolor nieustawiony”: zmienne paneli monochromatycznych mają zero jednocześnie jako kolor
    /// tekstu i tła. W palecie zero jest zwykłym wpisem (czerwony).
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
