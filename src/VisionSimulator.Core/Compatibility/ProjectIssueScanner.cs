using System.Globalization;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Compatibility;

/// <summary>Porównuje projekt z możliwościami symulatora i podaje miejsca, które zadziałają inaczej niż w sterowniku.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Skan czyta wyłącznie definicję projektu i układ pamięci, bez uruchamiania programu, więc wykrywa też szczeble,
/// które w symulacji nigdy nie dostaną zasilenia. Takie same braki w jednym szczeblu lub na jednym ekranie to jeden wpis.
/// </remarks>
public static class ProjectIssueScanner
{
    private const string SkippedElement = "Pomijany: przepuszcza zasilenie szczebla i nic nie zapisuje.";
    private const string UnknownOperand = "Odczyt daje 0, a zapis jest pomijany.";
    private const string OutsideMemory = "Element z tym operandem nie działa, a warunek nie przewodzi.";
    private const string HmiOperandEffect = "Wartość jest niewidoczna albo pokazana jako „?”, a wpis i dotyk nie działają.";

    /// <summary>Buduje listę braków: najpierw drabinka (w kolejności programu), potem ekrany.</summary>
    /// <param name="project">Wczytany projekt.</param>
    /// <param name="memory">Pamięć sterownika; używany jest tylko jej układ.</param>
    public static IReadOnlyList<ProjectIssue> Scan(VisiLogicProject project, PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(memory);

        var displayIds = project.Displays.Select(d => d.Id).ToHashSet();
        var issues = new List<ProjectIssue>();
        ScanLadder(project, memory, displayIds, issues);
        foreach (var display in project.Displays)
        {
            ScanDisplay(display, memory, displayIds, issues);
        }

        return issues;
    }

    private static void ScanLadder(VisiLogicProject project, PlcMemory memory, HashSet<int> displayIds, List<ProjectIssue> issues)
    {
        var subroutineIds = project.Subroutines.Select(s => s.Id).ToHashSet();
        for (var s = 0; s < project.Subroutines.Count; s++)
        {
            var subroutine = project.Subroutines[s];
            for (var r = 0; r < subroutine.Rungs.Count; r++)
            {
                var place = new IssueGroup();
                foreach (var element in subroutine.Rungs[r].Elements)
                {
                    // [INTENCJA I POWÓD DZIAŁANIA]
                    // Operandy pomijanego elementu nie mają wpływu na symulację, więc nie zaśmiecają listy.
                    if (!InstructionRegistry.TryGet(element.Type, out _))
                    {
                        place.Add(ProjectIssueKind.LadderElement, UnsupportedNames.DescribeLadderElement(element.Type), SkippedElement);
                        continue;
                    }

                    CheckFormula(element, place);
                    foreach (var operand in element.Operands)
                    {
                        CheckLadderOperand(operand, memory, place);
                    }

                    CheckTarget(element, subroutineIds, displayIds, place);
                }

                var rungNumber = r + 1;
                place.AppendTo(
                    issues,
                    string.Create(CultureInfo.InvariantCulture, $"{subroutine.Name}, szczebel {rungNumber}"),
                    s,
                    rungNumber);
            }
        }
    }

    private static void CheckFormula(LadderElement element, IssueGroup place)
    {
        if (element.Type == FormulaInstructions.FormulaOpcode && !FormulaInstructions.TryCompile(element, out _, out var error))
        {
            place.Add(
                ProjectIssueKind.LadderElement,
                "formuła, której nie udało się odczytać: " + error,
                "Blok nie działa i nie zapisuje wyniku.");
        }
    }

    private static void CheckLadderOperand(ElementOperand operand, PlcMemory memory, IssueGroup place)
    {
        if (operand.Kind == ElementOperandKind.Unknown || (operand.Kind == ElementOperandKind.Memory && operand.Memory is null))
        {
            place.Add(ProjectIssueKind.LadderOperand, DescribeUnknownOperand(operand.TypeCode, operand.Address), UnknownOperand);
        }
        else if (operand is { Kind: ElementOperandKind.Memory, Memory: { } address } && !memory.Contains(address))
        {
            place.Add(ProjectIssueKind.LadderOperand, DescribeOutside(address, memory), OutsideMemory);
        }
    }

    private static void CheckTarget(LadderElement element, HashSet<int> subroutineIds, HashSet<int> displayIds, IssueGroup place)
    {
        if (FlowInstructions.FindSubroutineTarget(element) is { } subroutineId && !subroutineIds.Contains(subroutineId))
        {
            place.Add(
                ProjectIssueKind.MissingTarget,
                string.Create(CultureInfo.InvariantCulture, $"podprogram o numerze {subroutineId}"),
                "Wywołanie jest pomijane.");
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Projekt bez wczytanych ekranów (np. sam eksport drabinki) nie pozwala ocenić, czy ekran istnieje.
        if (displayIds.Count > 0
            && FlowInstructions.FindDisplayTarget(element) is { } displayId
            && !displayIds.Contains(displayId))
        {
            place.Add(ProjectIssueKind.MissingTarget, DescribeDisplay(displayId), "Panel zostaje na bieżącym ekranie.");
        }
    }

    private static void ScanDisplay(HmiDisplay display, PlcMemory memory, HashSet<int> displayIds, List<ProjectIssue> issues)
    {
        var place = new IssueGroup();
        foreach (var element in display.Elements)
        {
            if (!HmiElementKindResolver.IsFullySupported(element))
            {
                var (name, effect) = UnsupportedNames.DescribeHmiElement(element);
                place.Add(ProjectIssueKind.HmiElement, name, effect);
            }

            if (HmiElementKindResolver.HasVariable(element))
            {
                CheckHmiOperand(element.VarOperandType, element.VarOperandAddress, memory, HmiOperandEffect, place);
            }

            CheckHmiOperand(element.TouchOperandType, element.TouchOperandAddress, memory, "Dotyk elementu nie działa.", place);
            CheckHmiOperand(element.VisibleOperandType, element.VisibleOperandAddress, memory, "Element jest zawsze widoczny.", place);
        }

        foreach (var jump in display.Jumps)
        {
            CheckHmiOperand(jump.OperandTypeCode, jump.OperandAddress, memory, "Skok ekranu nie działa.", place);
            if (jump.TargetTypeCode != HmiJump.DisplayTargetCode)
            {
                CheckHmiOperand(jump.TargetTypeCode, jump.TargetAddress, memory, "Skok ekranu nie działa.", place);
            }
            else if (!displayIds.Contains(jump.TargetAddress))
            {
                place.Add(ProjectIssueKind.MissingTarget, DescribeDisplay(jump.TargetAddress), "Panel zostaje na bieżącym ekranie.");
            }
        }

        place.AppendTo(
            issues,
            string.Create(CultureInfo.InvariantCulture, $"Ekran {display.Number}: {display.Name}"),
            subroutineIndex: null,
            rungNumber: null);
    }

    private static void CheckHmiOperand(int typeCode, int address, PlcMemory memory, string effect, IssueGroup place)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // VisiLogic zapisuje adres ujemny, gdy element nie ma operandu albo dotyk otwiera tylko klawiaturę.
        if (address < 0)
        {
            return;
        }

        if (!VisiLogicOperandCodes.TryGetOperandType(typeCode, out var type))
        {
            place.Add(ProjectIssueKind.HmiOperand, DescribeUnknownOperand(typeCode, address), effect);
            return;
        }

        var operand = new OperandAddress(type, address);
        if (!memory.Contains(operand))
        {
            place.Add(ProjectIssueKind.HmiOperand, DescribeOutside(operand, memory), effect);
        }
    }

    private static string DescribeUnknownOperand(int typeCode, int address) =>
        string.Create(CultureInfo.InvariantCulture, $"operand nieznanego typu (kod {typeCode}, adres {address})");

    private static string DescribeOutside(OperandAddress address, PlcMemory memory) =>
        $"{address} poza pamięcią układu {memory.Layout.Model}";

    private static string DescribeDisplay(int id) =>
        id <= 0
            ? "skok bez wskazanego ekranu"
            : string.Create(CultureInfo.InvariantCulture, $"ekran o identyfikatorze {id}");

    /// <summary>Braki z jednego szczebla lub ekranu; powtórzenia zwiększają licznik zamiast tworzyć nowe wpisy.</summary>
    private sealed class IssueGroup
    {
        private readonly List<(ProjectIssueKind Kind, string Description, string Effect)> _order = [];
        private readonly Dictionary<(ProjectIssueKind Kind, string Description, string Effect), int> _counts = [];

        public void Add(ProjectIssueKind kind, string description, string effect)
        {
            var key = (kind, description, effect);
            if (_counts.TryGetValue(key, out var count))
            {
                _counts[key] = count + 1;
                return;
            }

            _counts[key] = 1;
            _order.Add(key);
        }

        public void AppendTo(List<ProjectIssue> issues, string location, int? subroutineIndex, int? rungNumber)
        {
            foreach (var key in _order)
            {
                issues.Add(new ProjectIssue(
                    key.Kind, location, key.Description, key.Effect, _counts[key], subroutineIndex, rungNumber));
            }
        }
    }
}
