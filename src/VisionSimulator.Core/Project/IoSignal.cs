using System.Globalization;

namespace VisionSimulator.Core.Project;

/// <summary>Liniowe przeliczenie wartości rejestru na wielkość fizyczną oraz zakres suwaka.</summary>
/// <param name="RawMinimum">Najmniejsza wartość rejestru w zakresie sygnału.</param>
/// <param name="RawMaximum">Największa wartość rejestru w zakresie sygnału.</param>
/// <param name="UnitsPerCount">Wielkość fizyczna przypadająca na jedną jednostkę rejestru.</param>
/// <param name="Unit">Jednostka wielkości fizycznej.</param>
public sealed record IoScale(long RawMinimum, long RawMaximum, double UnitsPerCount, string Unit)
{
    /// <summary>Wielkość fizyczna z jednostką, np. „12,5 mA”.</summary>
    public string Format(long raw, IFormatProvider culture) =>
        string.Create(culture, $"{raw * UnitsPerCount:0.0##} {Unit}");
}

/// <summary>Opis i skalowanie sygnałów I/O według kodu VisiLogic oraz modelu modułu.</summary>
public static class IoSignal
{
    /// <summary>Rozdzielczości wejść analogowych spotykane w modułach Vision i Samba (bity).</summary>
    public static IReadOnlyList<int> InputResolutions { get; } = [10, 12, 14];

    private const int VoltageInput = 12;
    private const int CurrentInput = 13;
    private const int LiveZeroCurrentInput = 14;
    private const int BipolarVoltageOutput = 15;
    private const int CurrentOutput = 16;
    private const int LiveZeroCurrentOutput = 17;
    private const int VoltageOutput = 42;
    private const int OutputFullScale = 4095;

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Nazwy fragmentów modelu z wejściami 14- i 12-bitowymi; pozostałe konfiguracje i moduły mają 10 bitów.
    private static readonly string[] FourteenBitModels = ["RA22", "TA24", "TU24", "IO-ATC8", "IO-AI8"];
    private static readonly string[] TwelveBitModels = ["IO-AI4-AO2", "IO-AI1X-AO3X"];

    /// <summary>Krótki opis sygnału do kolumny panelu.</summary>
    public static string Describe(IoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);

        return point.Kind switch
        {
            IoPointKind.DigitalInput => "wejście cyfrowe",
            IoPointKind.DigitalOutput => "wyjście cyfrowe",
            IoPointKind.AnalogInput => point.SignalCode switch
            {
                VoltageInput => "0–10 V",
                CurrentInput => "0–20 mA",
                LiveZeroCurrentInput => "4–20 mA",
                _ => WithCode("wejście analogowe", point.SignalCode),
            },
            IoPointKind.AnalogOutput => point.SignalCode switch
            {
                BipolarVoltageOutput => "±10 V",
                CurrentOutput => "0–20 mA",
                LiveZeroCurrentOutput => "4–20 mA",
                VoltageOutput => "0–10 V",
                _ => WithCode("wyjście analogowe", point.SignalCode),
            },
            IoPointKind.Temperature => point.SignalCode switch
            {
                32 => "termopara J",
                39 => "PT100",
                _ => WithCode("temperatura", point.SignalCode),
            },
            IoPointKind.Counter => WithCode("licznik szybki", point.SignalCode),
            IoPointKind.LoadCell => "tensometr",
            _ => WithCode("sygnał", point.SignalCode),
        };
    }

    /// <summary>Domyślna rozdzielczość wejścia analogowego według modelu; użytkownik może ją zmienić w panelu.</summary>
    public static int DefaultInputResolution(IoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);

        if (point.IsFastMode || ContainsAny(point.ModuleModel, TwelveBitModels))
        {
            return 12;
        }

        return ContainsAny(point.ModuleModel, FourteenBitModels) ? 14 : 10;
    }

    /// <summary>Skala punktu albo null, gdy sygnał nie ma znanego zakresu (licznik, tensometr, nieznany kod).</summary>
    /// <param name="point">Punkt I/O.</param>
    /// <param name="inputResolution">Rozdzielczość wejścia analogowego w bitach; dla innych punktów bez znaczenia.</param>
    public static IoScale? GetScale(IoPoint point, int inputResolution)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentOutOfRangeException.ThrowIfLessThan(inputResolution, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputResolution, 15);

        var fullScale = (1 << inputResolution) - 1;
        return point.Kind switch
        {
            IoPointKind.AnalogInput => point.SignalCode switch
            {
                VoltageInput => new IoScale(0, fullScale, 10.0 / fullScale, "V"),
                CurrentInput => new IoScale(0, fullScale, 20.0 / fullScale, "mA"),

                // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
                // 4–20 mA korzysta ze skali 0–20 mA, więc 4 mA to 20% pełnego zakresu (3277, 819 lub 205).
                LiveZeroCurrentInput => new IoScale((long)Math.Round(fullScale * 0.2), fullScale, 20.0 / fullScale, "mA"),
                _ => null,
            },

            // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
            // Temperatura w rejestrze jest w dziesiątych częściach stopnia; zakres suwaka odpowiada czujnikowi PT100.
            // Wartości spoza zakresu (inne czujniki, kody błędu) wpisuje się w polu wartości.
            IoPointKind.Temperature => new IoScale(-2000, 6000, 0.1, "°"),
            IoPointKind.AnalogOutput => point.SignalCode switch
            {
                BipolarVoltageOutput => new IoScale(-OutputFullScale, OutputFullScale, 10.0 / OutputFullScale, "V"),
                VoltageOutput => new IoScale(0, OutputFullScale, 10.0 / OutputFullScale, "V"),
                CurrentOutput or LiveZeroCurrentOutput => new IoScale(0, OutputFullScale, 20.0 / OutputFullScale, "mA"),
                _ => null,
            },
            _ => null,
        };
    }

    private static bool ContainsAny(string model, string[] fragments) =>
        Array.Exists(fragments, f => model.Contains(f, StringComparison.OrdinalIgnoreCase));

    private static string WithCode(string name, int code) =>
        string.Create(CultureInfo.InvariantCulture, $"{name} (kod {code})");
}
