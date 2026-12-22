using System.Globalization;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Grupa punktów I/O jednego modułu.</summary>
public sealed record IoGroup(string Title, IReadOnlyList<IoPoint> Points);

/// <summary>Grupuje punkty I/O projektu według modułów i dokłada wejścia oraz wyjścia spoza konfiguracji sprzętu.</summary>
public static class IoCatalog
{
    public const string UnconfiguredTitle = "Poza konfiguracją sprzętu";

    /// <param name="project">Projekt z punktami I/O.</param>
    /// <param name="usedAddresses">Operandy projektu (opisane oraz użyte w LAD i na ekranach HMI); brane są tylko I oraz O.</param>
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

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Program może używać I/O, których nie ma w konfiguracji (podprogram .vlx, starszy format projektu, moduł
        // usunięty z szyny). Bez tej grupy takich wejść nie dałoby się ustawić z panelu.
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
            return $"Jednostka centralna: {model}";
        }

        return rail > 1
            ? string.Create(CultureInfo.InvariantCulture, $"Szyna {rail}, moduł {position}: {model}")
            : string.Create(CultureInfo.InvariantCulture, $"Moduł {position}: {model}");
    }
}
