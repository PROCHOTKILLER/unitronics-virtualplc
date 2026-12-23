using System.Globalization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Compatibility;

/// <summary>Names of VisiLogic elements that the simulator does not execute or draws in a simplified way.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The tables contain only codes confirmed by examples and VisiLogic help. A code without a confirmed name is shown
/// as a number, so that the gap list does not give a guessed name.
/// </remarks>
internal static class UnsupportedNames
{
    private const int BlockFamilySize = 100;
    private const int HmiTypeVariable = 5;
    private const int EmailOpcode = 1669;
    private const int DrawBlockFamily = 140200;

    private static readonly Dictionary<int, string> LadderElements = new()
    {
        [1635] = "RFC 1305",
        [1640] = "Struct",
        [1641] = "UniCAN",
        [1644] = "UniCAN",
        [1646] = "UniCAN",
        [1657] = "UDP Raw",
        [1658] = "UDP Raw",
        [1671] = "TCP Raw",
        [1672] = "TCP Raw",
        [1688] = "Ping",
        [1816] = "DNS Resolver",
        [160118] = "MODBUS Read/Write Mix",
        [160120] = "MODBUS Read/Write Multiple Registers",
        [160318] = "MODBUS IP Read/Write Mix",
        [160320] = "MODBUS IP Read/Write Multiple Registers",
    };

    // FB block code = family number (full hundred) + function number within the family.
    private static readonly Dictionary<int, string> BlockFamilies = new()
    {
        [120100] = "Events",
        [120200] = "Trends",
        [120300] = "Draw Axis",
        [120400] = "PID",
        [120500] = "PID",
        [120600] = "Accelerate",
        [130100] = "MB as PWM",
        [130200] = "Loadcell",
        [130300] = "Fast Response",
        [140100] = "GPRS",
        [140300] = "Servo",
        [150100] = "Filter",
        [150200] = "Remote PLC DataCom",
        [150400] = "Drum Sequencer",
        [160100] = "MODBUS",
        [160200] = "SMS",
        [160300] = "MODBUS IP",
        [170100] = "Protocol",
        [170200] = "Protocol TCP/IP",
    };

    /// <summary>Name of the ladder element with its code, e.g. “MODBUS block (160101)”.</summary>
    public static string DescribeLadderElement(int opcode)
    {
        var code = opcode.ToString(CultureInfo.InvariantCulture);
        if (opcode == EmailOpcode)
        {
            return $"{CoreText.Unsupported_Email} ({code})";
        }

        if (LadderElements.TryGetValue(opcode, out var name))
        {
            return $"{name} ({code})";
        }

        var family = opcode - (opcode % BlockFamilySize);
        if (family == DrawBlockFamily)
        {
            return $"{CoreText.Unsupported_DrawBlock} ({code})";
        }

        if (BlockFamilies.TryGetValue(family, out var block))
        {
            return $"{TextFormat.Format(CoreText.Unsupported_Block, block)} ({code})";
        }

        return TextFormat.Format(CoreText.Unsupported_ElementNumber, code);
    }

    /// <summary>Name of the display element and the effect on its appearance.</summary>
    public static (string Name, string Effect) DescribeHmiElement(HmiElement element)
    {
        if (element.Type != HmiTypeVariable)
        {
            var name = element.Type switch
            {
                2 => CoreText.Unsupported_HmiLine,
                3 => CoreText.Unsupported_HmiImage,
                _ => TextFormat.Format(CoreText.Unsupported_ElementType, element.Type),
            };

            return (name, CoreText.Unsupported_EffectBackgroundOnly);
        }

        return element.VarType switch
        {
            1 => (CoreText.Unsupported_HmiBitImage, CoreText.Unsupported_EffectBitState),
            4 => (CoreText.Unsupported_HmiImageList, CoreText.Unsupported_EffectImageNumber),
            5 => (CoreText.Unsupported_HmiClock, CoreText.Unsupported_EffectDateAsNumber),
            7 => (CoreText.Unsupported_HmiTimer, CoreText.Unsupported_EffectTimerFormat),
            13 => (CoreText.Unsupported_HmiPassword, CoreText.Unsupported_EffectPasswordVisible),
            16 => (CoreText.Unsupported_HmiCounter, CoreText.Unsupported_EffectCounterFormat),
            19 => (CoreText.Unsupported_HmiUtc, CoreText.Unsupported_EffectDateAsNumber),
            27 => (CoreText.Unsupported_HmiSdTrend, CoreText.Unsupported_EffectTrendAsValue),
            _ => (TextFormat.Format(CoreText.Unsupported_HmiVariableType, element.VarType), CoreText.Unsupported_EffectSimplified),
        };
    }
}
