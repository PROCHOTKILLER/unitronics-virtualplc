using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>A group of I/O points of one module.</summary>
public sealed record IoGroup(string Title, IReadOnlyList<IoPoint> Points);

/// <summary>Groups the project I/O points by module and adds inputs and outputs outside the hardware configuration.</summary>
public static class IoCatalog
{
    public static string UnconfiguredTitle => CoreText.Io_Unconfigured;

    /// <param name="project">Project with I/O points.</param>
    /// <param name="usedAddresses">Project operands (described and used in LAD and on HMI displays); only I and O are taken.</param>
    public static IReadOnlyList<IoGroup> Build(VisiLogicProject project, IEnumerable<OperandAddress> usedAddresses)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(usedAddresses);

        var groups = project.IoPoints
            .GroupBy(p => (p.RailIndex, p.ModulePosition, p.ModuleModel))
            .OrderBy(g => g.Key.RailIndex)
            .ThenBy(g => g.Key.ModulePosition)
            .Select(g => new IoGroup(FormatTitle(g.Key.RailIndex, g.Key.ModulePosition, g.Key.ModuleModel), Sort(g)))
            .ToList();

        // [INTENT AND RATIONALE]
        // The program may use I/O that is not in the configuration (a .vlx subroutine, an older project format, a module
        // removed from the rail). Without this group such inputs could not be set from the panel.
        var configured = project.IoPoints.Select(p => p.Address).ToHashSet();
        var unconfigured = usedAddresses
            .Where(a => a.Type is OperandType.I or OperandType.O && !configured.Contains(a))
            .Distinct()
            .Select(a => new IoPoint(
                -1,
                -1,
                string.Empty,
                a.Type == OperandType.I ? IoPointKind.DigitalInput : IoPointKind.DigitalOutput,
                0,
                false,
                a))
            .ToList();
        if (unconfigured.Count > 0)
        {
            groups.Add(new IoGroup(UnconfiguredTitle, Sort(unconfigured)));
        }

        return groups;
    }

    private static IoPoint[] Sort(IEnumerable<IoPoint> points) =>
        points.OrderBy(p => p.Kind).ThenBy(p => p.Address.Type).ThenBy(p => p.Address.Index).ToArray();

    private static string FormatTitle(int rail, int position, string model)
    {
        if (position < 0)
        {
            return TextFormat.Format(CoreText.Io_CentralUnit, model);
        }

        return rail > 1
            ? TextFormat.Format(CoreText.Io_RailModule, rail, position, model)
            : TextFormat.Format(CoreText.Io_Module, position, model);
    }
}
