using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Blok formuły (1636): wyrażenie z parametrów binarnych elementu; operand 0 to wynik, kolejne to parametry.</summary>
internal static class FormulaInstructions
{
    public const int FormulaOpcode = 1636;

    private const int BlockWidth = 13;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(FormulaOpcode, "FORMULA", InstructionRole.Action, BlockWidth, Action: Run);
    }

    /// <summary>Czyta formułę elementu i sprawdza, czy liczba nazw zgadza się z liczbą operandów parametrów.</summary>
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
            error = "liczba nazw w formule różni się od liczby operandów";
            return false;
        }

        return true;
    }

    // [ARCHITEKTURA I ADR]
    // Liczymy na liczbach całkowitych (jak rejestry), a w double, gdy którykolwiek operand (także wynik) jest
    // zmiennoprzecinkowy albo sama formuła tego wymaga. Błąd danych nie zapisuje wyniku.
    private static void Run(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        var operands = element.Operands;
        if (element.Formula is not { } formula || operands.Length != formula.ParameterNames.Count + 1)
        {
            execution.ReportAnomaly(element, "formuły nie udało się odczytać z projektu");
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
            execution.ReportAnomaly(element, "wynik formuły poza zakresem rejestru zmiennoprzecinkowego");
        }
        else
        {
            execution.WriteDouble(element, destination, result);
        }
    }
}
