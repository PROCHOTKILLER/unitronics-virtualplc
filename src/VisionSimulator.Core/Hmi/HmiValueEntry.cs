using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Wpis wartości do zmiennej liczbowej ekranu HMI (odpowiednik klawiatury ekranowej sterownika).</summary>
public static class HmiValueEntry
{
    /// <summary>
    /// Parsuje tekst (kropka lub przecinek dziesiętny) i zapisuje wartość do rejestru.
    /// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Pamięć sterownika.</param>
    /// <param name="address">Rejestr docelowy.</param>
    /// <param name="text">Tekst wpisany przez operatora.</param>
    /// <param name="error">Opis błędu albo pusty tekst.</param>
    /// <param name="decimals">Miejsca po kropce rejestru całkowitego w skali ekranu: przy 1 tekst „55.5” zapisuje 555, a „55” — 550.</param>
    /// <param name="limits">Limity wpisu z projektu w jednostkach surowych; nie dotyczą rejestrów MF.</param>
    /// <returns>True po zapisie; false z opisem błędu w <paramref name="error"/>.</returns>
    public static bool TryWrite(
        PlcMemory memory, OperandAddress address, string? text, out string error, int decimals = 0, HmiEntryLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(memory);

        var normalized = (text ?? string.Empty).Trim().Replace(',', '.');
        if (address.Type.IsBit() || address.Type.IsTimerOrCounter())
        {
            error = $"{address} nie jest rejestrem liczbowym.";
            return false;
        }

        if (!memory.Contains(address))
        {
            error = $"{address} jest poza układem pamięci.";
            return false;
        }

        if (address.Type == OperandType.MF)
        {
            if (!float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) || !float.IsFinite(real))
            {
                error = "Niepoprawna liczba (np. 12.5).";
                return false;
            }

            memory.SetFloat(address.Index, real);
            error = string.Empty;
            return true;
        }

        var parsed = decimals > 0
            ? TryParseScaled(address.Type, normalized, Math.Min(decimals, HmiNumberFormat.MaxDecimals), out var number, out error)
            : TryParseInteger(address.Type, normalized, out number, out error);
        if (!parsed)
        {
            return false;
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Limit bywa rejestrem, więc sprawdzamy go w chwili zapisu, a nie przy budowie ekranu.
        if (limits is not null)
        {
            var minimum = HmiLimitReader.Read(memory, limits.Minimum);
            var maximum = HmiLimitReader.Read(memory, limits.Maximum);
            if (number < minimum || number > maximum)
            {
                error = $"Limit wpisu: {FormatLimit(minimum, decimals)}..{FormatLimit(maximum, decimals)}.";
                return false;
            }
        }

        memory.SetNumber(address, number);
        return true;
    }

    private static string FormatLimit(long? value, int decimals) =>
        value is { } known ? HmiNumberFormat.Format(known, decimals) : string.Empty;

    private static bool TryParseScaled(OperandType type, string text, int decimals, out long number, out string error)
    {
        number = 0;
        const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(text, Style, CultureInfo.InvariantCulture, out var value))
        {
            error = "Niepoprawna liczba (np. 12.5).";
            return false;
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Zakres sprawdzamy przed mnożeniem: bardzo długa liczba przepełniłaby typ decimal.
        var scale = HmiNumberFormat.Scale(decimals);
        var (min, max) = Range(type);
        if (value < min / scale || value > max / scale)
        {
            error = $"Zakres {type}: {HmiNumberFormat.Format(min, decimals)}..{HmiNumberFormat.Format(max, decimals)}.";
            return false;
        }

        var scaled = value * scale;
        if (scaled != decimal.Truncate(scaled))
        {
            error = string.Create(CultureInfo.InvariantCulture, $"Za dużo cyfr po kropce (dozwolone: {decimals}).");
            return false;
        }

        number = (long)scaled;
        error = string.Empty;
        return true;
    }

    /// <summary>Parsuje wartość rejestru całkowitego i sprawdza zakres typu, bez zapisu do pamięci.</summary>
    public static bool TryParseInteger(OperandType type, string? text, out long number, out string error)
    {
        if (!long.TryParse((text ?? string.Empty).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
        {
            error = "Niepoprawna liczba całkowita.";
            return false;
        }

        var (min, max) = Range(type);
        if (number < min || number > max)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Wartość spoza zakresu typu odrzucamy zamiast obcinać bitowo — operator HMI dostaje czytelny komunikat.
            error = string.Create(CultureInfo.InvariantCulture, $"Zakres {type}: {min}..{max}.");
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static (long Min, long Max) Range(OperandType type) => type switch
    {
        OperandType.MI or OperandType.SI or OperandType.XI => (short.MinValue, short.MaxValue),
        OperandType.ML or OperandType.SL or OperandType.XL => (int.MinValue, int.MaxValue),
        OperandType.DW or OperandType.SDW or OperandType.XDW => (uint.MinValue, uint.MaxValue),
        _ => (long.MinValue, long.MaxValue),
    };
}
