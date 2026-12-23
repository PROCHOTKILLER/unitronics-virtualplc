namespace VisionSimulator.Core.Hmi;

/// <summary>Fill direction of a bargraph.</summary>
public enum HmiBargraphDirection
{
    Up,
    Down,
    Right,
}

/// <summary>Segmented bargraph ready to be drawn.</summary>
/// <param name="Direction">Fill direction.</param>
/// <param name="SegmentArgb">Segment colors from the lowest value to the highest.</param>
public sealed record HmiBargraphView(HmiBargraphDirection Direction, EquatableCollection<uint> SegmentArgb);

/// <summary>Trend graph ready to be drawn.</summary>
/// <param name="IsRunning">Whether the trend is collecting samples (the Run/Stop label).</param>
/// <param name="PointCount">Number of points across the full width of the graph.</param>
/// <param name="PointDistance">Distance between points in pixels.</param>
/// <param name="TicksX">Number of divisions of the time axis.</param>
/// <param name="TicksY">Number of divisions of the value axis.</param>
/// <param name="ShowGrid">Whether to draw the grid.</param>
/// <param name="DrawLines">Whether to connect the points with lines.</param>
/// <param name="GridArgb">Grid color.</param>
/// <param name="TextArgb">Label color.</param>
/// <param name="AxisArgb">Time axis color.</param>
/// <param name="FrontName">Name of the front curve.</param>
/// <param name="FrontMinimum">Lower axis limit of the front curve.</param>
/// <param name="FrontMaximum">Upper axis limit of the front curve.</param>
/// <param name="FrontArgb">Color of the front curve; the value axis uses this color.</param>
/// <param name="Lines">Curves in drawing order; the last one is on top.</param>
/// <param name="CurveCount">Number of curves in the project, including hidden ones; the range of switching by touch.</param>
public sealed record HmiTrendView(
    bool IsRunning,
    int PointCount,
    int PointDistance,
    int TicksX,
    int TicksY,
    bool ShowGrid,
    bool DrawLines,
    uint GridArgb,
    uint TextArgb,
    uint AxisArgb,
    string FrontName,
    string FrontMinimum,
    string FrontMaximum,
    uint FrontArgb,
    EquatableCollection<HmiTrendLine> Lines,
    int CurveCount);

/// <summary>Trend curve: points from the oldest, 0 = bottom of the axis, 1 = top, null = no value.</summary>
public sealed record HmiTrendLine(uint Argb, EquatableCollection<double?> Points);
