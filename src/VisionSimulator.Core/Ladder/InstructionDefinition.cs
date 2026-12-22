namespace VisionSimulator.Core.Ladder;

/// <summary>Rola elementu w rozwiązywaniu szczebla.</summary>
internal enum InstructionRole
{
    HorizontalWire,
    VerticalWire,
    Condition,
    Action,
    Return,
}

/// <summary>Warunek (styk, porównanie): zwraca, czy element przewodzi.</summary>
internal delegate bool ConditionHandler(CompiledElement element, LadderExecution execution);

/// <summary>Akcja (cewka, blok funkcyjny): <paramref name="power"/> to stan zasilenia wejścia elementu.</summary>
internal delegate void ActionHandler(CompiledElement element, LadderExecution execution, bool power);

/// <summary>Wpis rejestru instrukcji: opcode, rola, domyślna szerokość w siatce i procedura obsługi.</summary>
/// <param name="Opcode">Kod instrukcji w projekcie VisiLogic.</param>
/// <param name="Name">Skrót nazwy.</param>
/// <param name="Role">Rola w rozwiązywaniu szczebla.</param>
/// <param name="DefaultWidth">Szerokość w siatce, gdy projekt jej nie podaje.</param>
/// <param name="Condition">Procedura warunku.</param>
/// <param name="Action">Procedura akcji.</param>
/// <param name="ReadsLive">
/// Warunek czyta operandy w chwili użycia (porównania), a nie stan sprzed szczebla (styki).
/// </param>
internal sealed record InstructionDefinition(
    int Opcode,
    string Name,
    InstructionRole Role,
    int DefaultWidth,
    ConditionHandler? Condition = null,
    ActionHandler? Action = null,
    bool ReadsLive = false);
