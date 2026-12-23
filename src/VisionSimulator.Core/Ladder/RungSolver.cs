namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Solves one ladder rung: calculates the condition states, propagates power through the 2D grid (or a series
/// in linear mode) and executes actions network by network.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The topology (node numbering, wire spans) and the execution order (<see cref="RungNetworkBuilder"/>) are
/// determined once, when the program is compiled. In the scan the solver works only on flag arrays.
/// </remarks>
internal static class RungSolver
{
    private const int StackLimit = 128;
    private const int MinIterationBudget = 8;
    private const int IterationsPerElement = 4;

    /// <summary>
    /// Executes a rung; returns true when a powered RET element ends the current subroutine. An executed jump breaks
    /// the rung and stays in <see cref="LadderExecution.IsJumpPending"/>; it is checked before the result.
    /// </summary>
    public static bool Execute(CompiledRung rung, LadderExecution execution)
    {
        var elements = rung.Elements;
        if (elements.Length == 0)
        {
            return false;
        }

        // [PERFORMANCE]
        // Condition results live on the stack (a typical rung has a dozen or so elements): zero allocations per scan.
        Span<bool> conditions = elements.Length <= StackLimit
            ? stackalloc bool[StackLimit]
            : new bool[elements.Length];
        conditions = conditions[..elements.Length];

        // [INTENT AND RATIONALE]
        // Contacts are evaluated once per rung, before the actions: the controller evaluates them by the bit state from
        // before the rung, and P/N edges are deterministic. Comparisons in a 2D grid wait for their turn in the network.
        for (var i = 0; i < elements.Length; i++)
        {
            var definition = elements[i].Definition;
            if (definition.Role == InstructionRole.Condition && !(rung.Is2D && definition.ReadsLive))
            {
                conditions[i] = execution.EvaluateCondition(elements[i]);
            }
        }

        var trace = execution.TraceFor(rung);
        return rung.Is2D
            ? ExecuteGrid(rung, conditions, execution, trace)
            : ExecuteSeries(rung, conditions, execution, trace);
    }

    // [ARCHITECTURE AND ADR]
    // Linear mode (a rung without coordinates): all conditions in series (AND), the actions receive the result.
    private static bool ExecuteSeries(CompiledRung rung, ReadOnlySpan<bool> conditions, LadderExecution execution, RungTrace? trace)
    {
        var elements = rung.Elements;
        var power = true;
        for (var i = 0; i < elements.Length; i++)
        {
            if (elements[i].Definition.Role == InstructionRole.Condition && !conditions[i])
            {
                power = false;
                break;
            }
        }

        if (trace is not null)
        {
            TraceSeries(rung, conditions, power, execution.Stamp, trace);
        }

        foreach (var element in elements)
        {
            switch (element.Definition.Role)
            {
                case InstructionRole.Return:
                    if (power)
                    {
                        return true;
                    }

                    break;
                case InstructionRole.Action:
                    execution.ExecuteAction(element, power);
                    if (execution.IsJumpPending)
                    {
                        return false;
                    }

                    break;
            }
        }

        return false;
    }

    // [ALGORITHM AND MATH]
    // 2D grid: nodes (x, y) are numbered at compilation. The left rail (x = 0) is powered. Power passes:
    // through a horizontal wire to the next nodes to the right, through a vertical wire to all its nodes (when any of
    // them is powered), through a conducting contact/comparison and through an action block to its output node.
    private static bool ExecuteGrid(CompiledRung rung, Span<bool> conditions, LadderExecution execution, RungTrace? trace)
    {
        Span<bool> powered = rung.NodeCount <= StackLimit * 2
            ? stackalloc bool[StackLimit * 2]
            : new bool[rung.NodeCount];
        powered = powered[..rung.NodeCount];

        foreach (var seed in rung.SeedNodes)
        {
            powered[seed] = true;
        }

        var returned = false;
        foreach (var network in rung.Networks)
        {
            if (ExecuteNetwork(rung, network, conditions, powered, execution))
            {
                returned = true;
                break;
            }
        }

        // [INTENT AND RATIONALE]
        // The trace is made after the actions, because comparisons are calculated between them. Node power is only added,
        // so the final input state of an action is the one it was executed with. Networks after a powered RET stay unpowered.
        if (trace is not null)
        {
            TraceGrid(rung, conditions, powered, execution.Stamp, trace);
        }

        return returned;
    }

    // [ALGORITHM AND MATH]
    // The network plan puts a comparison before the first action it leads to, so before every action it is enough to
    // distribute power from the conditions known so far; the result at the input of that action is already final.
    private static bool ExecuteNetwork(
        CompiledRung rung,
        RungNetwork network,
        Span<bool> conditions,
        Span<bool> powered,
        LadderExecution execution)
    {
        var stale = true;
        foreach (var index in network.Steps)
        {
            var element = rung.Elements[index];
            if (element.Definition.Role == InstructionRole.Condition)
            {
                conditions[index] = execution.EvaluateCondition(element);
                stale |= conditions[index];
                continue;
            }

            if (stale)
            {
                PropagateNetwork(rung, network, conditions, powered);
                stale = false;
            }

            var nodePowered = powered[element.InNode];
            if (element.Definition.Role == InstructionRole.Action)
            {
                execution.ExecuteAction(element, nodePowered);
                if (execution.IsJumpPending)
                {
                    return true;
                }
            }
            else if (nodePowered && (element.Xs > 0 || rung.IsReturnStrip))
            {
                // RET at the start of a rung (X = 0) is executed only in the rung that closes the subroutine.
                return true;
            }
        }

        if (stale)
        {
            PropagateNetwork(rung, network, conditions, powered);
        }

        return false;
    }

    // [ALGORITHM AND MATH]
    // Relaxation repeats the pass until nothing changes; the iteration limit (4 per element + 8) protects against a loop
    // with damaged geometry.
    private static void PropagateNetwork(CompiledRung rung, RungNetwork network, ReadOnlySpan<bool> conditions, Span<bool> powered)
    {
        var budget = (network.Members.Length * IterationsPerElement) + MinIterationBudget;
        var changed = true;
        for (var iteration = 0; changed && iteration < budget; iteration++)
        {
            changed = false;
            foreach (var index in network.Members)
            {
                changed |= Propagate(rung.Elements[index], conditions[index], powered);
            }
        }
    }

    // [INTENT AND RATIONALE]
    // The trace of a linear rung is written before the actions: RET can end the rung earlier, and the power state is
    // already settled. Actions and RET get the input power (the same as they receive during execution).
    private static void TraceSeries(CompiledRung rung, ReadOnlySpan<bool> conditions, bool power, long stamp, RungTrace trace)
    {
        var elements = rung.Elements;
        var running = true;
        for (var i = 0; i < elements.Length; i++)
        {
            if (elements[i].Definition.Role == InstructionRole.Condition)
            {
                trace.Input[i] = running;
                trace.Conducts[i] = conditions[i];
                running = running && conditions[i];
                trace.Output[i] = running;
            }
            else
            {
                trace.Input[i] = power;
                trace.Output[i] = power;
                trace.Conducts[i] = true;
            }
        }

        trace.Stamp = stamp;
    }

    private static void TraceGrid(CompiledRung rung, ReadOnlySpan<bool> conditions, ReadOnlySpan<bool> powered, long stamp, RungTrace trace)
    {
        var elements = rung.Elements;
        for (var i = 0; i < elements.Length; i++)
        {
            var element = elements[i];
            var input = powered[element.InNode];
            switch (element.Definition.Role)
            {
                case InstructionRole.VerticalWire:
                    foreach (var node in element.SpanNodes)
                    {
                        input |= powered[node];
                    }

                    trace.Input[i] = input;
                    trace.Output[i] = input;
                    trace.Conducts[i] = true;
                    break;
                case InstructionRole.Condition:
                    trace.Input[i] = input;
                    trace.Conducts[i] = conditions[i];
                    trace.Output[i] = input && conditions[i];
                    break;
                default:
                    trace.Input[i] = input;
                    trace.Output[i] = input;
                    trace.Conducts[i] = true;
                    break;
            }
        }

        trace.Stamp = stamp;
    }

    private static bool Propagate(CompiledElement element, bool conducts, Span<bool> powered)
    {
        switch (element.Definition.Role)
        {
            case InstructionRole.HorizontalWire:
                return powered[element.InNode] && EnergizeAll(element.SpanNodes, powered);
            case InstructionRole.VerticalWire:
                foreach (var node in element.SpanNodes)
                {
                    if (powered[node])
                    {
                        return EnergizeAll(element.SpanNodes, powered);
                    }
                }

                return false;
            case InstructionRole.Condition:
                return conducts && powered[element.InNode] && Energize(element.OutNode, powered);
            case InstructionRole.Action:
                return powered[element.InNode] && Energize(element.OutNode, powered);
            default:
                return false;
        }
    }

    private static bool Energize(int node, Span<bool> powered)
    {
        if (powered[node])
        {
            return false;
        }

        powered[node] = true;
        return true;
    }

    private static bool EnergizeAll(int[] nodes, Span<bool> powered)
    {
        var changed = false;
        foreach (var node in nodes)
        {
            changed |= Energize(node, powered);
        }

        return changed;
    }
}
