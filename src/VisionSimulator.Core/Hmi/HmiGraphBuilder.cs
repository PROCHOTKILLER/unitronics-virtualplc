using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Converts bargraphs and trends from the project into data to draw.</summary>
internal static class HmiGraphBuilder
{
    private const int DirectionDown = 2;
    private const int DirectionRight = 3;

    /// <summary>Colors of the bargraph segments for the given value.</summary>
    /// <remarks>
    /// [ALGORITHM AND MATH]
    /// The range is divided into equal parts, one per segment. A segment is lit when the value has passed its start, so even a
    /// small value above the minimum lights the first one. A segment takes its colors from the zone that contains its start.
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

    /// <summary>Number of the front curve (from 1) read from the element register.</summary>
    public static int FrontCurve(long? selected, int curveCount) =>
        selected is { } number && number >= 1 && number <= curveCount ? (int)number : 1;

    /// <summary>
    /// Builds the trend graph. The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    public static HmiTrendView BuildTrend(
        HmiTrendSettings settings, int frontCurve, PlcMemory memory, HmiPalette palette, TrendRecorder? recorder)
    {
        var window = recorder?.Read(settings.TrendId, settings.PointCount);
        var lines = new List<HmiTrendLine>(settings.Curves.Count);

        // [INTENT AND RATIONALE]
        // The front curve must be drawn last, and the order of the others does not change when switching.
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

        // [ERROR HANDLING AND EDGE CASES]
        // The axis range may come from registers and be empty for a moment; the curve cannot be drawn then.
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
