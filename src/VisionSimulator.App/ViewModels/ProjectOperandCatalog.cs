using System.Globalization;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Project operand with description and places of use in the ladder and on the HMI displays.</summary>
public sealed record ProjectOperand(
    OperandAddress Address,
    string Description,
    IReadOnlyList<LadderOperandUsage> LadderUsages,
    IReadOnlyList<int> HmiDisplays);

/// <summary>Operand catalog of the loaded project: union of operands from the operand table, ladder and displays.</summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// The VisiLogic operand table (LdrOperands) contains only operands with a description or an initial value, so the
/// addresses used in the ladder and on the displays are added; otherwise the table would skip button bits without a
/// description.
/// </remarks>
public static class ProjectOperandCatalog
{
    private const int BitCode = 1;
    private const int IntegerCode = 3;

    public static IReadOnlyList<ProjectOperand> Build(VisiLogicProject project, LadderLayout layout, PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(memory);

        var descriptions = Descriptions(project);
        var displays = new Dictionary<OperandAddress, SortedSet<int>>();
        foreach (var display in project.Displays)
        {
            foreach (var element in display.Elements)
            {
                AddDisplay(displays, element.VarOperandType, element.VarOperandAddress, display.Id);
                AddDisplay(displays, element.TouchOperandType, element.TouchOperandAddress, display.Id);
                AddDisplay(displays, element.VisibleOperandType, element.VisibleOperandAddress, display.Id);
                AddStyleOperands(displays, element.Style, project, display.Id);
            }
        }

        var addresses = new HashSet<OperandAddress>(descriptions.Keys);
        addresses.UnionWith(layout.UsedAddresses);
        addresses.UnionWith(displays.Keys);

        // [ERROR HANDLING AND EDGE CASES]
        // Addresses outside the memory layout (for example a profile with fewer registers) have no value and are skipped.
        return addresses
            .Where(memory.Contains)
            .OrderBy(a => a.Type)
            .ThenBy(a => a.Index)
            .Select(a => new ProjectOperand(
                a,
                descriptions.TryGetValue(a, out var description) ? description : string.Empty,
                layout.FindUsages(a),
                displays.TryGetValue(a, out var ids) ? ids.ToArray() : []))
            .ToArray();
    }

    /// <summary>Operand descriptions from the project operand table.</summary>
    public static IReadOnlyDictionary<OperandAddress, string> Descriptions(VisiLogicProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var descriptions = new Dictionary<OperandAddress, string>();
        foreach (var info in project.Operands)
        {
            if (info.Memory is { } address)
            {
                // [ERROR HANDLING AND EDGE CASES]
                // The first non-empty description wins; an operand without a description also goes into the catalog.
                if (!descriptions.TryGetValue(address, out var existing) || existing.Length == 0)
                {
                    descriptions[address] = info.Description;
                }
            }
        }

        return descriptions;
    }

    /// <summary>Short summary of uses for the table column.</summary>
    public static string FormatUsage(ProjectOperand operand)
    {
        ArgumentNullException.ThrowIfNull(operand);

        var parts = new List<string>(2);
        if (operand.LadderUsages.Count > 0)
        {
            parts.Add(string.Create(CultureInfo.CurrentCulture, $"LAD {operand.LadderUsages.Count}"));
        }

        if (operand.HmiDisplays.Count > 0)
        {
            parts.Add(string.Create(CultureInfo.CurrentCulture, $"HMI {operand.HmiDisplays.Count}"));
        }

        return parts.Count == 0 ? "—" : string.Join(" | ", parts);
    }

    /// <summary>Full list of uses for the tooltip.</summary>
    public static string FormatUsageDetails(ProjectOperand operand)
    {
        ArgumentNullException.ThrowIfNull(operand);

        var lines = operand.LadderUsages.Select(u => $"LAD: {u}").ToList();
        if (operand.HmiDisplays.Count > 0)
        {
            lines.Add(TextFormat.Format(AppText.Operand_UsageDisplays, string.Join(", ", operand.HmiDisplays)));
        }

        return lines.Count == 0 ? AppText.Operand_Unused : string.Join(Environment.NewLine, lines);
    }

    // [INTENT AND RATIONALE]
    // ASCII text registers and trend curve registers are not element operands, only element settings. Without them the
    // table would not show where a display takes its text and chart from.
    private static void AddStyleOperands(
        Dictionary<OperandAddress, SortedSet<int>> displays, HmiElementStyle? style, VisiLogicProject project, int displayId)
    {
        if (style?.Ascii is { } ascii && VisiLogicOperandCodes.TryGetOperandType(ascii.VectorTypeCode, out var vectorType))
        {
            var perRegister = vectorType == OperandType.MI ? 2 : 4;
            for (var n = 0; n * perRegister < ascii.Length; n++)
            {
                AddDisplay(displays, ascii.VectorTypeCode, ascii.VectorAddress + n, displayId);
            }
        }

        if (style?.Trend is { } settings && project.HmiTrends.FirstOrDefault(t => t.Id == settings.TrendId) is { } trend)
        {
            AddDisplay(displays, BitCode, trend.RunAddress, displayId);
            foreach (var curve in trend.Curves)
            {
                AddDisplay(displays, IntegerCode, curve.Address, displayId);
            }
        }
    }

    private static void AddDisplay(Dictionary<OperandAddress, SortedSet<int>> displays, int typeCode, int index, int displayId)
    {
        if (index < 0 || !VisiLogicOperandCodes.TryGetOperandType(typeCode, out var type))
        {
            return;
        }

        var address = new OperandAddress(type, index);
        if (!displays.TryGetValue(address, out var ids))
        {
            ids = [];
            displays[address] = ids;
        }

        ids.Add(displayId);
    }
}
