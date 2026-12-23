using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Text position in an element; values as in the HMI_Elements.Alignment column (column = n % 3, row = n / 3).</summary>
public enum HmiTextAlignment
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    MiddleLeft = 3,
    MiddleCenter = 4,
    MiddleRight = 5,
    BottomLeft = 6,
    BottomCenter = 7,
    BottomRight = 8,
}

/// <summary>HMI display element ready to be drawn (coordinates in controller screen pixels).</summary>
/// <param name="ElementId">Element identifier in the project.</param>
/// <param name="Kind">Element kind.</param>
/// <param name="X">Left edge after clipping to the display.</param>
/// <param name="Y">Top edge after clipping to the display.</param>
/// <param name="Width">Width after clipping (min. 1).</param>
/// <param name="Height">Height after clipping (min. 1).</param>
/// <param name="FillArgb">ARGB fill color (alpha 0 = none).</param>
/// <param name="ForegroundArgb">ARGB text and outline color.</param>
/// <param name="Text">Text to show.</param>
/// <param name="OperandText">Address of the variable operand, e.g. "MI 5", or null.</param>
/// <param name="TouchAddress">Bit set by touch (type from HMI_Operands, MB by default) or null.</param>
/// <param name="IsActive">Bit state for indicators and buttons.</param>
/// <param name="Ratio">Bargraph fill 0..1, or null when not applicable.</param>
/// <param name="EditAddress">Register of a numeric variable that accepts an entered value, or null.</param>
/// <param name="IsKeypadEntry">Variable with keypad entry enabled in the project (single click).</param>
/// <param name="HasStateStyle">Text and colors come from a state stored in the project; the view adds no state marks of its own.</param>
/// <param name="EditDecimals">Decimal places in the variable format; value entry uses the same scale as the display.</param>
/// <param name="Font">Font from the project, or null when the project gives none.</param>
/// <param name="Alignment">Text position in the element.</param>
/// <param name="EditLimits">Entry limits from the project or null.</param>
/// <param name="AsciiVector">ASCII text vector; entry then writes text instead of a number.</param>
/// <param name="Bargraph">Bargraph segments according to the project, or null (the view then draws <paramref name="Ratio"/>).</param>
/// <param name="Trend">Trend graph or null.</param>
public sealed record HmiRenderItem(
    int ElementId,
    HmiElementKind Kind,
    int X,
    int Y,
    int Width,
    int Height,
    uint FillArgb,
    uint ForegroundArgb,
    string Text,
    string? OperandText,
    OperandAddress? TouchAddress,
    bool IsActive,
    double? Ratio,
    OperandAddress? EditAddress = null,
    bool IsKeypadEntry = false,
    bool HasStateStyle = false,
    int EditDecimals = 0,
    HmiFont? Font = null,
    HmiTextAlignment Alignment = HmiTextAlignment.MiddleCenter,
    HmiEntryLimits? EditLimits = null,
    HmiAsciiSettings? AsciiVector = null,
    HmiBargraphView? Bargraph = null,
    HmiTrendView? Trend = null);

/// <summary>Snapshot of an HMI display to be shown.</summary>
public sealed record HmiScreen(
    int DisplayId,
    string Name,
    uint BackgroundArgb,
    IReadOnlyList<HmiRenderItem> Items,
    HmiScreenSize Size);
