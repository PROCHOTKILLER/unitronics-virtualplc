using System.Globalization;
using System.Text;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Tekst ASCII trzymany w wektorze rejestrów sterownika.</summary>
/// <remarks>
/// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
/// Każdy bajt rejestru to jeden znak (strona kodowa 1250), najmłodszy bajt pierwszy: MI mieści 2 znaki, ML i DW po 4.
/// Tekst kończy się po podanej liczbie znaków albo na bajcie zerowym.
/// </remarks>
public static class HmiAsciiText
{
    private const int BitsPerByte = 8;

    private static readonly Encoding TextEncoding =
        CodePagesEncodingProvider.Instance.GetEncoding(1250, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)
        ?? Encoding.Latin1;

    /// <summary>
    /// Czyta tekst z wektora. Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>Tekst albo null, gdy wektor nie leży w pamięci lub nie składa się z rejestrów MI, ML albo DW.</returns>
    public static string? Read(PlcMemory memory, HmiAsciiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryGetVector(memory, settings, out var type, out var bytesPerRegister))
        {
            return null;
        }

        var bytes = new List<byte>();
        for (var n = 0; n < settings.Length; n++)
        {
            var value = memory.GetNumber(new OperandAddress(type, settings.VectorAddress + (n / bytesPerRegister)));
            var character = (byte)(value >> (BitsPerByte * (n % bytesPerRegister)));
            if (character == 0)
            {
                break;
            }

            bytes.Add(character);
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Wektor może zawierać zwykłe liczby zamiast tekstu; znaki sterujące zepsułyby układ wiersza.
        return string.Concat(TextEncoding.GetString([.. bytes]).Select(c => char.IsControl(c) ? ' ' : c));
    }

    /// <summary>
    /// Zapisuje tekst do wektora i zeruje pozostałe znaki. Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <returns>True po zapisie; false z opisem w <paramref name="error"/>, wtedy pamięć pozostaje bez zmian.</returns>
    public static bool TryWrite(PlcMemory memory, HmiAsciiSettings settings, string? text, out string error)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryGetVector(memory, settings, out var type, out var bytesPerRegister))
        {
            error = "Wektor tekstu jest poza układem pamięci.";
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = TextEncoding.GetBytes(text ?? string.Empty);
        }
        catch (EncoderFallbackException)
        {
            error = "Tekst zawiera znak, którego nie ma w stronie kodowej sterownika (CP1250).";
            return false;
        }

        if (bytes.Length > settings.Length)
        {
            error = string.Create(CultureInfo.InvariantCulture, $"Za długi tekst: {bytes.Length} znaków, dozwolone {settings.Length}.");
            return false;
        }

        for (var first = 0; first < settings.Length; first += bytesPerRegister)
        {
            // [OSTRZEŻENIA I KONSEKWENCJE]
            // Przy długości niepodzielnej przez rozmiar rejestru ostatni rejestr tylko częściowo należy do tekstu;
            // jego pozostałe bajty muszą przetrwać zapis.
            var address = new OperandAddress(type, settings.VectorAddress + (first / bytesPerRegister));
            var value = memory.GetNumber(address);
            for (var n = 0; n < bytesPerRegister && first + n < settings.Length; n++)
            {
                var shift = BitsPerByte * n;
                var character = first + n < bytes.Length ? bytes[first + n] : (byte)0;
                value = (value & ~(0xFFL << shift)) | ((long)character << shift);
            }

            memory.SetNumber(address, value);
        }

        error = string.Empty;
        return true;
    }

    private static bool TryGetVector(PlcMemory memory, HmiAsciiSettings settings, out OperandType type, out int bytesPerRegister)
    {
        bytesPerRegister = 0;
        if (!VisiLogicOperandCodes.TryGetOperandType(settings.VectorTypeCode, out type))
        {
            return false;
        }

        bytesPerRegister = type switch
        {
            OperandType.MI => 2,
            OperandType.ML or OperandType.DW => 4,
            _ => 0,
        };
        if (bytesPerRegister == 0 || settings.VectorAddress < 0 || settings.Length <= 0)
        {
            return false;
        }

        var last = settings.VectorAddress + (((long)settings.Length - 1) / bytesPerRegister);
        return last < memory.GetCapacity(type);
    }
}
