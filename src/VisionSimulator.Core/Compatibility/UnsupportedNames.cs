using System.Globalization;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Compatibility;

/// <summary>Nazwy elementów VisiLogic, których symulator nie wykonuje lub rysuje w uproszczeniu.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Tabele zawierają tylko kody potwierdzone przykładami i pomocą VisiLogic. Kod bez potwierdzonej nazwy jest pokazywany
/// jako numer, żeby lista braków nie podawała nazwy domniemanej.
/// </remarks>
internal static class UnsupportedNames
{
    private const int BlockFamilySize = 100;
    private const int HmiTypeVariable = 5;

    private static readonly Dictionary<int, string> LadderElements = new()
    {
        [213] = "Store Direct/Reset",
        [600] = "etykieta skoku (Label)",
        [1205] = "Vector Fill",
        [1210] = "Vector Get Min",
        [1212] = "Vector Find",
        [1213] = "Vector Copy",
        [1219] = "Vector Compare",
        [1220] = "Vector Offset Fill",
        [1221] = "Vector Offset Copy",
        [1226] = "Vector Offset Copy (pamięć)",
        [1400] = "COM Init",
        [1402] = "Data Tables",
        [1403] = "Data Tables",
        [1405] = "Ethernet",
        [1406] = "Ethernet",
        [1407] = "Ethernet",
        [1408] = "Ethernet",
        [1417] = "Ethernet",
        [1636] = "formuła",
        [1640] = "Struct",
        [1641] = "UniCAN",
        [1644] = "UniCAN",
        [1646] = "UniCAN",
        [1669] = "e-mail",
    };

    // Kod bloku FB = numer rodziny (pełna setka) + numer funkcji w rodzinie.
    private static readonly Dictionary<int, string> BlockFamilies = new()
    {
        [120100] = "blok Events",
        [120200] = "blok Trends",
        [120300] = "blok Draw Axis",
        [120400] = "blok PID",
        [120500] = "blok PID",
        [120600] = "blok Accelerate",
        [130100] = "blok MB as PWM",
        [130200] = "blok Loadcell",
        [130300] = "blok Fast Response",
        [140100] = "blok GPRS",
        [140200] = "blok rysowania na ekranie",
        [140300] = "blok Servo",
        [150100] = "blok Filter",
        [150200] = "blok Remote PLC DataCom",
        [150400] = "blok Drum Sequencer",
        [160100] = "blok MODBUS",
        [160200] = "blok SMS",
        [160300] = "blok MODBUS IP",
        [170100] = "blok Protocol",
        [170200] = "blok Protocol TCP/IP",
    };

    /// <summary>Nazwa elementu drabinki z kodem, np. „blok MODBUS (160101)”.</summary>
    public static string DescribeLadderElement(int opcode)
    {
        var code = opcode.ToString(CultureInfo.InvariantCulture);
        if (LadderElements.TryGetValue(opcode, out var name)
            || BlockFamilies.TryGetValue(opcode - (opcode % BlockFamilySize), out name))
        {
            return $"{name} ({code})";
        }

        return $"element nr {code}";
    }

    /// <summary>Nazwa elementu ekranu i skutek dla jego wyglądu.</summary>
    public static (string Name, string Effect) DescribeHmiElement(HmiElement element)
    {
        if (element.Type != HmiTypeVariable)
        {
            var name = element.Type switch
            {
                2 => "linia",
                3 => "obraz",
                _ => $"element typu {element.Type.ToString(CultureInfo.InvariantCulture)}",
            };

            return (name, "Widoczne jest najwyżej tło i tekst elementu.");
        }

        return element.VarType switch
        {
            1 => ("obraz zależny od bitu", "Zamiast obrazu widać stan bitu."),
            4 => ("lista obrazów", "Zamiast obrazu widać numer z rejestru."),
            5 => ("zegar sterownika (RTC)", "Zamiast daty lub godziny widać zwykłą liczbę."),
            7 => ("wartość timera", "Czas jest pokazany bez formatu z projektu."),
            13 => ("pole hasła", "Działa jak pole liczbowe, więc wpisane cyfry są widoczne."),
            16 => ("wartość licznika", "Liczba jest pokazana bez formatu z projektu."),
            19 => ("czas UTC", "Zamiast daty lub godziny widać zwykłą liczbę."),
            27 => ("trend z karty SD", "Zamiast wykresu widać zwykłą wartość."),
            _ => ($"zmienna typu {element.VarType.ToString(CultureInfo.InvariantCulture)}", "Pokazana w uproszczeniu jako liczba albo stan bitu."),
        };
    }
}
