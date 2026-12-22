using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Przelicza bargrafy i trendy z projektu na dane do narysowania.</summary>
internal static class HmiGraphBuilder
{
    private const int DirectionDown = 2;
    private const int DirectionRight = 3;

    /// <summary>Kolory diod bargrafu dla podanej wartości.</summary>
    /// <remarks>
    /// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    /// Zakres jest dzielony na równe części, po jednej na diodę. Dioda świeci, gdy wartość przekroczyła jej początek, więc
    /// już niewielka wartość powyżej minimum zapala pierwszą. Kolory bierze ze strefy, w której leży jej początek.
    /// </remarks>
    public static HmiBargraphView BuildBargraph(HmiBargraphSettings settings, decimal value, HmiPalette palette, uint onArgb, uint offArgb)
    {
        var step = (settings.Maximum - settings.Minimum) / settings.SegmentCount;
        var segments = new uint[settings.SegmentCount];
        for (var n = 0; n < segments.Length; n++)
        {
            var start = settings.Minimum + (n * step);
            var isOn = value > start;
            var zone = settings.Zones.LastOrDefault(z => z.From <= start) ?? (settings.Zones.Count > 0 ? settings.Zones[0] : null);
            segments[n] = (zone, isOn) switch
            {
                (null, true) => onArgb,
                (null, false) => offArgb,
                (_, true) => palette.Decode(zone.ColorOn, onArgb),
                _ => palette.Decode(zone.ColorOff, offArgb),
            };
        }

        var direction = settings.Direction switch
        {
            DirectionDown => HmiBargraphDirection.Down,
            DirectionRight => HmiBargraphDirection.Right,
            _ => HmiBargraphDirection.Up,
        };
        return new HmiBargraphView(direction, new EquatableCollection<uint>(segments));
    }

    /// <summary>Numer krzywej na wierzchu (od 1) odczytany z rejestru elementu.</summary>
    public static int FrontCurve(long? selected, int curveCount) =>
        selected is { } number && number >= 1 && number <= curveCount ? (int)number : 1;

    /// <summary>
    /// Buduje wykres trendu. Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    public static HmiTrendView BuildTrend(
        HmiTrendSettings settings, int frontCurve, PlcMemory memory, HmiPalette palette, TrendRecorder? recorder)
    {
        var window = recorder?.Read(settings.TrendId, settings.PointCount);
        var lines = new List<HmiTrendLine>(settings.Curves.Count);

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Krzywa na wierzchu musi być narysowana ostatnia, a kolejność pozostałych nie zmienia się przy przełączaniu.
        HmiTrendLine? frontLine = null;
        for (var n = 0; n < settings.Curves.Count; n++)
        {
            var style = settings.Curves[n];
            if (style.HideTypeCode != 0 && ReadBit(memory, style.HideTypeCode, style.HideAddress))
            {
                continue;
            }

            var line = new HmiTrendLine(CurveColor(style, palette), new EquatableCollection<double?>(ReadPoints(window, style.CurveId, memory)));
            if (n + 1 == frontCurve)
            {
                frontLine = line;
            }
            else
            {
                lines.Add(line);
            }
        }

        if (frontLine is not null)
        {
            lines.Add(frontLine);
        }

        var front = frontCurve <= settings.Curves.Count ? settings.Curves[frontCurve - 1] : null;
        var definition = front is null ? null : window?.Trend.Curves.FirstOrDefault(c => c.Id == front.CurveId);
        return new HmiTrendView(
            window?.IsRunning ?? false,
            settings.PointCount,
            settings.PointDistance,
            settings.TicksX,
            settings.TicksY,
            settings.GridTypeCode == 0 || ReadBit(memory, settings.GridTypeCode, settings.GridAddress),
            settings.DrawLines,
            palette.Decode(settings.ColorGrid, HmiColor.DefaultForeground),
            palette.Decode(settings.ColorText, HmiColor.DefaultForeground),
            palette.Decode(settings.ColorAxis, HmiColor.DefaultForeground),
            front?.Name ?? string.Empty,
            FormatLimit(memory, definition?.Minimum),
            FormatLimit(memory, definition?.Maximum),
            front is null ? HmiColor.DefaultForeground : CurveColor(front, palette),
            new EquatableCollection<HmiTrendLine>(lines),
            settings.Curves.Count);
    }

    private static List<double?> ReadPoints(TrendWindow? window, int curveId, PlcMemory memory)
    {
        var points = new List<double?>();
        if (window is null)
        {
            return points;
        }

        var index = -1;
        for (var n = 0; n < window.Trend.Curves.Count && index < 0; n++)
        {
            index = window.Trend.Curves[n].Id == curveId ? n : -1;
        }

        if (index < 0)
        {
            return points;
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Zakres osi może pochodzić z rejestrów i być chwilowo pusty; krzywej nie da się wtedy narysować.
        var curve = window.Trend.Curves[index];
        if (HmiLimitReader.Read(memory, curve.Minimum) is not { } minimum
            || HmiLimitReader.Read(memory, curve.Maximum) is not { } maximum
            || maximum <= minimum)
        {
            return points;
        }

        var range = (double)maximum - minimum;
        foreach (var sample in window.Samples)
        {
            points.Add(sample[index] is { } value ? Math.Clamp((value - (double)minimum) / range, 0.0, 1.0) : null);
        }

        return points;
    }

    private static uint CurveColor(HmiTrendCurveStyle style, HmiPalette palette) =>
        palette.Decode(style.Color, HmiColor.DefaultForeground);

    private static string FormatLimit(PlcMemory memory, HmiLimit? limit) =>
        limit is null ? string.Empty : HmiLimitReader.Read(memory, limit)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static bool ReadBit(PlcMemory memory, int typeCode, int index)
    {
        if (index < 0 || !VisiLogicOperandCodes.TryGetOperandType(typeCode, out var type) || !type.IsBit())
        {
            return false;
        }

        var address = new OperandAddress(type, index);
        return memory.Contains(address) && memory.GetBit(address);
    }
}
