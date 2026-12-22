using System.Globalization;

namespace VisionSimulator.Core.Hmi;

/// <summary>Stałoprzecinkowy zapis rejestrów całkowitych na ekranie HMI (format zmiennej, np. <c>999.9</c>).</summary>
/// <remarks>
/// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
/// Rejestr trzyma liczbę całkowitą, a format zmiennej wskazuje tylko położenie kropki: 1200 w formacie 999.9 to 120.0.
/// Liczba cyfr przed kropką nie ogranicza tekstu — wartość dłuższa niż format jest pokazywana w całości.
/// </remarks>
public static class HmiNumberFormat
{
    /// <summary>Rejestr 32-bitowy ma najwyżej 10 cyfr, więc więcej miejsc po kropce nie ma znaczenia.</summary>
    public const int MaxDecimals = 9;

    /// <summary>Liczba miejsc po kropce w formacie zmiennej; 0 dla braku formatu lub formatu bez kropki.</summary>
    public static int CountDecimals(string? format)
    {
        var dot = format?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (dot < 0)
        {
            return 0;
        }

        var count = 0;
        while (dot + 1 + count < format!.Length && char.IsAsciiDigit(format[dot + 1 + count]))
        {
            count++;
        }

        return Math.Min(count, MaxDecimals);
    }

    /// <summary>Mnożnik między wartością na ekranie a rejestrem (10 do potęgi liczby miejsc po kropce).</summary>
    public static decimal Scale(int decimals)
    {
        var scale = 1m;
        for (var i = Math.Clamp(decimals, 0, MaxDecimals); i > 0; i--)
        {
            scale *= 10m;
        }

        return scale;
    }

    /// <summary>Tekst wartości rejestru z podaną liczbą miejsc po kropce (<c>InvariantCulture</c>).</summary>
    public static string Format(long value, int decimals) =>
        decimals <= 0
            ? value.ToString(CultureInfo.InvariantCulture)
            : (value / Scale(decimals)).ToString($"F{Math.Min(decimals, MaxDecimals)}", CultureInfo.InvariantCulture);
}
