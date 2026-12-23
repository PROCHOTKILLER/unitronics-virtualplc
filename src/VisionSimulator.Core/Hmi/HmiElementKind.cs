using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Kind of an HMI display element, recognized from the raw project fields.</summary>
public enum HmiElementKind
{
    /// <summary>Unrecognized type; drawn as plain text.</summary>
    Unknown,
    TouchButton,
    BitIndicator,
    Bargraph,
    BinaryIndicator,
    NumericVariable,

    /// <summary>Register variable that shows a text from a list instead of a number.</summary>
    TextList,

    /// <summary>ASCII text read from a register vector; the variable operand is the refresh bit.</summary>
    AsciiText,

    /// <summary>Trend graph; the variable operand is the register with the number of the front curve.</summary>
    Trend,
    Frame,
    StaticText,
}

public static class HmiElementKindResolver
{
    private const int TypeFrame = 1;
    private const int TypeStaticText = 4;
    private const int TypeVariable = 5;
    private const int TypeBitIndicator = 6;
    private const int TypeTouchButton = 11;
    private const int VarTypeBargraph = 24;
    private const int VarTypeBit = 2;
    private const int VarTypeTextList = 3;
    private const int VarTypeNumber = 8;
    private const int VarTypeAscii = 15;
    private const int VarTypeTrend = 23;

    /// <summary>Whether the simulator reproduces this element kind completely; the others are drawn in a simplified form.</summary>
    public static bool IsFullySupported(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Type switch
        {
            TypeFrame or TypeStaticText or TypeBitIndicator or TypeTouchButton => true,
            TypeVariable => element.VarType
                is VarTypeBit or VarTypeTextList or VarTypeNumber or VarTypeAscii or VarTypeTrend or VarTypeBargraph,
            _ => false,
        };
    }

    /// <summary>Whether the element shows the variable operand (other kinds have a default value in this field).</summary>
    public static bool HasVariable(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Type is TypeVariable or TypeBitIndicator;
    }

    /// <summary>Classifies an element only by the <c>Type</c> and <c>VarType</c> fields and the variable operand type.</summary>
    /// <remarks>
    /// [ARCHITECTURE AND ADR]
    /// Order: button, bit indicator, variable (bargraph, ASCII text, trend, binary indicator, text list, number), frame, text.
    /// ASCII text has a bit operand (the refresh bit), so it must be recognized before the binary indicator. There are no rules
    /// that depend on the element text or the address number; project-specific behavior belongs in the profile (stage 5).
    /// </remarks>
    public static HmiElementKind Resolve(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        switch (element.Type)
        {
            case TypeTouchButton:
                return HmiElementKind.TouchButton;
            case TypeBitIndicator:
                return HmiElementKind.BitIndicator;
            case TypeVariable:
                switch (element.VarType)
                {
                    case VarTypeBargraph:
                        return HmiElementKind.Bargraph;
                    case VarTypeAscii:
                        return HmiElementKind.AsciiText;
                    case VarTypeTrend:
                        return HmiElementKind.Trend;
                }

                var isBitOperand = VisiLogicOperandCodes.TryGetOperandType(element.VarOperandType, out var type) && type.IsBit();
                if (element.VarType == VarTypeBit || isBitOperand)
                {
                    return HmiElementKind.BinaryIndicator;
                }

                return element.VarType == VarTypeTextList ? HmiElementKind.TextList : HmiElementKind.NumericVariable;
            case TypeFrame:
                return HmiElementKind.Frame;
            case TypeStaticText:
                return HmiElementKind.StaticText;
            default:
                return HmiElementKind.Unknown;
        }
    }
}
