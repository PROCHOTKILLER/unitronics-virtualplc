using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>Formula block (1636): expression from the binary element parameters; operand 0 is the result, the next ones are parameters.</summary>
internal static class FormulaInstructions
{
    public const int FormulaOpcode = 1636;

    private const int BlockWidth = 13;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(FormulaOpcode, "FORMULA", InstructionRole.Action, BlockWidth, Action: Run);
    }

    /// <summary>Reads the element formula and checks that the number of names matches the number of parameter operands.</summary>
    public static bool TryCompile(LadderElement element, out FormulaExpression? formula, out string error)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!FormulaExpression.TryRead(element.MoreParams.Span, out formula, out error))
        {
            return false;
        }

        if (element.Operands.Count != formula!.ParameterNames.Count + 1)
        {
            formula = null;
            error = CoreText.Formula_NameCount;
            return false;
        }

        return true;
    }

    // [ARCHITECTURE AND ADR]
    // The calculation is done with integers (like registers), and in double when any operand (also the result) is
    // floating-point or the formula itself requires it. A data error writes no result.
    private static void Run(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        var operands = element.Operands;
        if (element.Formula is not { } formula || operands.Length != formula.ParameterNames.Count + 1)
        {
            execution.ReportAnomaly(element, CoreText.Formula_Unreadable);
            return;
        }

        var real = formula.RequiresReal;
        foreach (var operand in operands)
        {
            real |= operand.IsReal;
        }

        if (real)
        {
            RunReal(element, execution, formula);
        }
        else
        {
            RunInteger(element, execution, formula);
        }
    }

    private static void RunInteger(CompiledElement element, LadderExecution execution, FormulaExpression formula)
    {
        Span<long> values = stackalloc long[formula.ParameterNames.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = execution.ReadLong(element.Operands[i + 1]);
        }

        if (formula.TryEvaluate(values, out var result, out var error))
        {
            execution.WriteLong(element, element.Operands[0], result);
        }
        else
        {
            execution.ReportAnomaly(element, error);
        }
    }

    private static void RunReal(CompiledElement element, LadderExecution execution, FormulaExpression formula)
    {
        Span<double> values = stackalloc double[formula.ParameterNames.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = execution.ReadDouble(element.Operands[i + 1]);
        }

        var destination = element.Operands[0];
        if (!formula.TryEvaluate(values, out var result, out var error))
        {
            execution.ReportAnomaly(element, error);
        }
        else if (destination.IsFloat && !float.IsFinite((float)result))
        {
            execution.ReportAnomaly(element, CoreText.Formula_ResultOutOfRange);
        }
        else
        {
            execution.WriteDouble(element, destination, result);
        }
    }
}
