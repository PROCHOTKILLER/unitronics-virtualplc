using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Dzieli szczebel 2D na sieci i wyznacza kolejność porównań oraz akcji zgodną z kodem kompilatora VisiLogic.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Kolejność odtworzono z kodu wynikowego zapisanego w projektach VisiLogic dla V350:
/// 1. Sieć tworzą elementy połączone węzłami lub leżące w tym samym wierszu; wspólna lewa szyna nie łączy sieci.
/// 2. Sieci wykonywane są z góry na dół, a w sieci akcje według wiersza, potem kolumny.
/// 3. Sieć zaczynająca się od styku NO bitu SB 1 (zawsze 1) wykonywana jest przed pozostałymi.
/// 4. Porównanie liczone jest dopiero przed pierwszą akcją, która od niego zależy, więc widzi wyniki wcześniejszych akcji.
/// </remarks>
internal static class RungNetworkBuilder
{
    private const int NormallyOpenOpcode = 200;
    private static readonly OperandAddress AlwaysOnBit = new(OperandType.SB, 1);

    public static RungNetwork[] Build(CompiledElement[] elements, int nodeCount)
    {
        var parents = Enumerable.Range(0, nodeCount).ToArray();
        ConnectNodes(elements, parents);

        var feeders = BuildFeeders(elements, nodeCount);
        var scheduled = new bool[elements.Length];

        return
        [
            .. Enumerable.Range(0, elements.Length)
                .GroupBy(i => Find(parents, elements[i].InNode))
                .Select(group => group.ToArray())
                .OrderBy(members => StartsWithAlwaysOnBit(elements, members) ? 0 : 1)
                .ThenBy(members => TopRow(elements, members))
                .Select(members => new RungNetwork
                {
                    Members = members,
                    Steps = BuildSteps(elements, members, feeders, scheduled),
                }),
        ];
    }

    private static void ConnectNodes(CompiledElement[] elements, int[] parents)
    {
        var rowNodes = new Dictionary<int, int>();
        foreach (var element in elements)
        {
            if (element.OutNode >= 0)
            {
                Union(parents, element.InNode, element.OutNode);
            }

            foreach (var node in element.SpanNodes)
            {
                Union(parents, element.InNode, node);
            }

            if (element.Definition.Role != InstructionRole.VerticalWire && !rowNodes.TryAdd(element.Ys, element.InNode))
            {
                Union(parents, rowNodes[element.Ys], element.InNode);
            }
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Dla każdego węzła: skąd może do niego dopłynąć moc (węzeł źródłowy) i które porównanie leży na tym odcinku
    // (-1 = żadne). Kierunki są odwrotnością propagacji w RungSolver.
    private static List<(int Source, int Comparison)>[] BuildFeeders(CompiledElement[] elements, int nodeCount)
    {
        var feeders = new List<(int Source, int Comparison)>[nodeCount];
        for (var node = 0; node < nodeCount; node++)
        {
            feeders[node] = [];
        }

        for (var i = 0; i < elements.Length; i++)
        {
            var element = elements[i];
            switch (element.Definition.Role)
            {
                case InstructionRole.HorizontalWire:
                    foreach (var node in element.SpanNodes)
                    {
                        feeders[node].Add((element.InNode, -1));
                    }

                    break;
                case InstructionRole.VerticalWire:
                    foreach (var target in element.SpanNodes)
                    {
                        foreach (var source in element.SpanNodes)
                        {
                            feeders[target].Add((source, -1));
                        }
                    }

                    break;
                case InstructionRole.Condition:
                case InstructionRole.Action:
                    feeders[element.OutNode].Add((element.InNode, element.Definition.ReadsLive ? i : -1));
                    break;
            }
        }

        return feeders;
    }

    private static int[] BuildSteps(
        CompiledElement[] elements,
        int[] members,
        List<(int Source, int Comparison)>[] feeders,
        bool[] scheduled)
    {
        var steps = new List<int>();
        var actions = members
            .Where(i => elements[i].Definition.Role is InstructionRole.Action or InstructionRole.Return)
            .OrderBy(i => elements[i].Ys)
            .ThenBy(i => elements[i].Xs);
        foreach (var action in actions)
        {
            AddRequiredComparisons(elements[action].InNode, feeders, scheduled, steps);
            steps.Add(action);
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Porównanie bez zależnej akcji nie wpływa na program, ale widok drabinki pokazuje jego wynik.
        foreach (var i in members)
        {
            if (elements[i].Definition.ReadsLive && !scheduled[i])
            {
                scheduled[i] = true;
                steps.Add(i);
            }
        }

        return [.. steps];
    }

    private static void AddRequiredComparisons(
        int inNode,
        List<(int Source, int Comparison)>[] feeders,
        bool[] scheduled,
        List<int> steps)
    {
        var visited = new HashSet<int> { inNode };
        var pending = new Queue<int>(visited);
        while (pending.TryDequeue(out var node))
        {
            foreach (var (source, comparison) in feeders[node])
            {
                if (comparison >= 0 && !scheduled[comparison])
                {
                    scheduled[comparison] = true;
                    steps.Add(comparison);
                }

                if (visited.Add(source))
                {
                    pending.Enqueue(source);
                }
            }
        }
    }

    private static bool StartsWithAlwaysOnBit(CompiledElement[] elements, int[] members)
    {
        var first = members
            .Select(i => elements[i])
            .Where(e => !IsWire(e))
            .OrderBy(e => e.Xs)
            .ThenBy(e => e.Ys)
            .FirstOrDefault();
        return first is { Type: NormallyOpenOpcode, Operands: [{ Kind: ElementOperandKind.Memory } operand, ..] }
            && operand.Address == AlwaysOnBit;
    }

    private static int TopRow(CompiledElement[] elements, int[] members) =>
        members.Where(i => !IsWire(elements[i])).Select(i => elements[i].Ys).DefaultIfEmpty(int.MaxValue).Min();

    private static bool IsWire(CompiledElement element) =>
        element.Definition.Role is InstructionRole.HorizontalWire or InstructionRole.VerticalWire;

    private static int Find(int[] parents, int node)
    {
        while (parents[node] != node)
        {
            parents[node] = parents[parents[node]];
            node = parents[node];
        }

        return node;
    }

    private static void Union(int[] parents, int a, int b) => parents[Find(parents, a)] = Find(parents, b);
}
