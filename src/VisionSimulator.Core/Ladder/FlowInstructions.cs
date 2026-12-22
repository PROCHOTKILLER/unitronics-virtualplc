using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Sterowanie przebiegiem i transfer danych: skok (600), CALL (601), Load HMI Display (603), MOV (900), LIN/timer (1300).</summary>
internal static class FlowInstructions
{
    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Bloki mogą stykać się bez przewodu, więc szerokość domyślna musi być rzeczywistą szerokością w siatce:
    // od niej zależy węzeł wyjściowy, do którego dochodzi następny element.
    private const int FlowWidth = 6;
    private const int DataWidth = 19;

    public const int JumpOpcode = 600;
    public const int CallOpcode = 601;
    public const int LoadDisplayOpcode = 603;
    public const int StoreOpcode = 900;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(JumpOpcode, "JUMP", InstructionRole.Action, FlowWidth, Action: Jump);
        yield return new(CallOpcode, "CALL", InstructionRole.Action, FlowWidth, Action: CallOrStore);
        yield return new(LoadDisplayOpcode, "LOAD-HMI", InstructionRole.Action, FlowWidth, Action: ShowDisplay);
        yield return new(StoreOpcode, "MOV", InstructionRole.Action, DataWidth, Action: StoreOrCall);
        yield return new(1300, "LIN/TMR", InstructionRole.Action, DataWidth, Action: LinearizeOrTimer);
    }

    private static void Jump(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands is [{ Kind: ElementOperandKind.Label } label, ..])
        {
            execution.RequestJump(element, label.RawAddress);
        }
        else
        {
            execution.ReportAnomaly(element, "skok bez wskazanej etykiety");
        }
    }

    /// <summary>Czy element wywołuje podprogram (z operandu albo z parametru MoreParamsLng); używane do wyboru programu głównego.</summary>
    public static bool IsSubroutineCall(int opcode, int operandCount, int moreParamsLng) =>
        (opcode == CallOpcode && (operandCount == 1 || moreParamsLng > 0))
        || (opcode == StoreOpcode && operandCount < 2 && moreParamsLng > 0);

    /// <summary>Numer wywoływanego podprogramu; null, gdy element nie jest wywołaniem.</summary>
    public static int? FindSubroutineTarget(LadderElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!IsSubroutineCall(element.Type, element.Operands.Count, element.MoreParamsLng))
        {
            return null;
        }

        if (element.Type == CallOpcode && element.Operands.Count == 1)
        {
            var operand = element.Operands[0];
            return operand.Kind == ElementOperandKind.Constant ? (int)(operand.ConstantValue ?? 0) : operand.Address;
        }

        return element.Type == CallOpcode && element.Operands.Count >= 2 ? null : element.MoreParamsLng;
    }

    /// <summary>
    /// Identyfikator ekranu wskazany przez skok; null, gdy element nie jest skokiem albo numer pochodzi z rejestru.
    /// Wartość niedodatnia oznacza skok bez wskazanego ekranu.
    /// </summary>
    public static int? FindDisplayTarget(LadderElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Type != LoadDisplayOpcode)
        {
            return null;
        }

        if (element.Operands.Count == 0)
        {
            return element.MoreParamsLng;
        }

        var operand = element.Operands[0];
        return operand.Kind == ElementOperandKind.HmiPage ? operand.Address : null;
    }

    // [ARCHITEKTURA I ADR]
    // VisiLogic zapisuje wywołanie podprogramu raz z operandem typu „podprogram” (jeden operand), raz z numerem
    // w parametrze elementu (MoreParamsLng, zero operandów). Dwa operandy to przypisanie wartości.
    private static void CallOrStore(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands.Length >= 2)
        {
            Move(element, execution);
        }
        else
        {
            CallFromElement(element, execution);
        }
    }

    private static void StoreOrCall(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands.Length >= 2)
        {
            Move(element, execution);
        }
        else if (element.MoreParamsLng > 0)
        {
            execution.Call(element, element.MoreParamsLng);
        }
    }

    private static void CallFromElement(CompiledElement element, LadderExecution execution)
    {
        if (element.Operands.Length == 1)
        {
            var operand = element.Operands[0];
            var id = operand.Kind == ElementOperandKind.Constant ? (int)operand.Constant : operand.RawAddress;
            execution.Call(element, id);
        }
        else if (element.MoreParamsLng > 0)
        {
            execution.Call(element, element.MoreParamsLng);
        }
    }

    private static void Move(CompiledElement element, LadderExecution execution) =>
        execution.Copy(element, element.Operands[0], element.Operands[1]);

    private static void ShowDisplay(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        // [ARCHITEKTURA I ADR]
        // Operand typu „ekran” niesie identyfikator projektu (Pages.Id) w adresie, inny operand — numer ekranu ze sterownika
        // w wartości. Element bez operandu ma identyfikator w parametrze MoreParamsLng (tak jak wywołanie podprogramu).
        var id = element.MoreParamsLng;
        if (element.Operands.Length >= 1)
        {
            var operand = element.Operands[0];
            if (operand.Kind == ElementOperandKind.HmiPage)
            {
                id = operand.RawAddress;
            }
            else
            {
                var number = execution.ReadLong(operand);
                if (number is <= 0 or > int.MaxValue || !execution.Hmi.TryFindByNumber((int)number, out id))
                {
                    execution.ReportAnomaly(element, "skok do ekranu o nieznanym numerze");
                    return;
                }
            }
        }

        if (id <= 0)
        {
            execution.ReportAnomaly(element, "skok do ekranu bez numeru ekranu");
        }
        else if (!execution.Hmi.IsKnownDisplay(id))
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Ekran usunięty z projektu: zostajemy na bieżącym, żeby panel nie został pusty.
            execution.ReportAnomaly(element, "skok do ekranu, którego nie ma w projekcie");
        }
        else
        {
            execution.Hmi.ShowDisplay(id);
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Sześć operandów: linearyzacja Y = Y1 + (X - X1) * (Y2 - Y1) / (X2 - X1) z dzieleniem całkowitym;
    // X2 = X1 oznacza dzielenie przez zero (brak zapisu, anomalia). Mniej operandów: blok timera,
    // gdzie operand 0 to T, a opcjonalny operand 1 to nastawa w jednostkach 10 ms.
    private static void LinearizeOrTimer(CompiledElement element, LadderExecution execution, bool power)
    {
        var operands = element.Operands;
        if (operands.Length >= 6)
        {
            if (!power)
            {
                return;
            }

            var x1 = execution.ReadLong(operands[0]);
            var y1 = execution.ReadLong(operands[1]);
            var x2 = execution.ReadLong(operands[2]);
            var y2 = execution.ReadLong(operands[3]);
            var x = execution.ReadLong(operands[4]);
            if (x2 == x1)
            {
                execution.ReportAnomaly(element, "linearyzacja z X1 równym X2");
                return;
            }

            execution.WriteLong(element, operands[5], y1 + ((x - x1) * (y2 - y1) / (x2 - x1)));
        }
        else if (operands.Length >= 1 && operands[0].IsTimer)
        {
            var timer = execution.Memory.GetTimer(operands[0].Address.Index);
            if (operands.Length >= 2)
            {
                timer.Preset = Math.Max(0, execution.ReadLong(operands[1]));
            }

            timer.Update(power, execution.Elapsed);
        }
    }
}
