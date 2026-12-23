namespace VisionSimulator.Core.Project;

/// <summary>Value limit given in the project: a constant or an operand read from memory.</summary>
/// <param name="TypeCode">VisiLogic operand type code (37/38 = constant, 3 = MI, 16 = DW).</param>
/// <param name="Address">Operand address, and for a constant the LdrOperands row number.</param>
/// <param name="ConstantValue">Constant value; null for an operand in memory and for a constant that the project does not contain.</param>
public sealed record HmiLimit(int TypeCode, int Address, long? ConstantValue = null);

/// <summary>Keypad entry limits (<c>useentrylimits</c>) in raw register units.</summary>
public sealed record HmiEntryLimits(HmiLimit Minimum, HmiLimit Maximum);

/// <summary>ASCII text variable: a vector of registers with text, one character per byte.</summary>
/// <param name="VectorTypeCode">Type code of the vector registers (MI, ML or DW).</param>
/// <param name="VectorAddress">Address of the first register.</param>
/// <param name="Length">Maximum number of characters.</param>
public sealed record HmiAsciiSettings(int VectorTypeCode, int VectorAddress, int Length)
{
    /// <summary>Upper length limit accepted from the project file; a larger value means corrupted data.</summary>
    public const int MaxLength = 1024;
}

/// <summary>LED bargraph: direction, number of LEDs, range and color zones.</summary>
/// <param name="Direction">Direction from the project: 1 = up, 2 = down, 3 = right.</param>
/// <param name="SegmentCount">Number of LEDs.</param>
/// <param name="Minimum">Value of the empty bargraph, in raw units.</param>
/// <param name="Maximum">Value of the full bargraph, in raw units.</param>
/// <param name="Zones">Zones in project order.</param>
public sealed record HmiBargraphSettings(
    int Direction, int SegmentCount, decimal Minimum, decimal Maximum, IReadOnlyList<HmiBargraphZone> Zones)
{
    /// <summary>Maximum number of bargraph LEDs in VisiLogic.</summary>
    public const int MaxSegments = 32;
}

/// <summary>Bargraph zone: from the value <paramref name="From"/> the LEDs have the given off and on colors.</summary>
public sealed record HmiBargraphZone(decimal From, int ColorOff, int ColorOn);

/// <summary>Appearance of a trend chart on a display; samples and curve ranges are described by <see cref="HmiTrend"/>.</summary>
/// <param name="TrendId">Trend number (Trends.TrendID).</param>
/// <param name="PointCount">Number of points visible on the chart.</param>
/// <param name="PointDistance">Point spacing in pixels.</param>
/// <param name="TicksX">Number of time axis divisions.</param>
/// <param name="TicksY">Number of value axis divisions.</param>
/// <param name="DrawLines">Whether points are joined with lines.</param>
/// <param name="CyclicTouch">Whether a touch switches the curve on top.</param>
/// <param name="ColorBack">Background color code.</param>
/// <param name="ColorGrid">Grid color code.</param>
/// <param name="ColorText">Label color code.</param>
/// <param name="ColorAxis">Time axis color code.</param>
/// <param name="GridTypeCode">Type code of the grid bit; 0 = grid always visible.</param>
/// <param name="GridAddress">Grid bit address.</param>
/// <param name="Curves">Curves in the order of numbers 1..n.</param>
public sealed record HmiTrendSettings(
    int TrendId,
    int PointCount,
    int PointDistance,
    int TicksX,
    int TicksY,
    bool DrawLines,
    bool CyclicTouch,
    int ColorBack,
    int ColorGrid,
    int ColorText,
    int ColorAxis,
    int GridTypeCode,
    int GridAddress,
    IReadOnlyList<HmiTrendCurveStyle> Curves);

/// <summary>A curve on the chart; a bit with a type code other than 0 hides the curve when it is 1.</summary>
public sealed record HmiTrendCurveStyle(int CurveId, string Name, int Color, int HideTypeCode, int HideAddress);

/// <summary>Project trend (the Trends table): how often and where the controller stores curve samples.</summary>
/// <param name="Id">Trend number (TrendID).</param>
/// <param name="Name">Name from the project.</param>
/// <param name="SamplingInterval">Sample interval.</param>
/// <param name="HistoryPoints">Number of samples kept in history.</param>
/// <param name="RunAddress">Address of the Run/Stop MB bit (EraseHistoryOpAddress column); negative = the trend runs always.</param>
/// <param name="Curves">Trend curves.</param>
public sealed record HmiTrend(
    int Id, string Name, TimeSpan SamplingInterval, int HistoryPoints, int RunAddress, IReadOnlyList<HmiTrendCurve> Curves)
{
    /// <summary>Maximum number of curves of one trend; curve number = (trend − 1) · 8 + position.</summary>
    public const int CurvesPerTrend = 8;

    /// <summary>Number of the trend that the curve belongs to.</summary>
    public static int TrendOf(int curveId) => ((curveId - 1) / CurvesPerTrend) + 1;
}

/// <summary>Trend curve (the Curves table): the sampled MI register and the axis range in raw units.</summary>
public sealed record HmiTrendCurve(int Id, int Address, HmiLimit Minimum, HmiLimit Maximum, string Name, int Color);
