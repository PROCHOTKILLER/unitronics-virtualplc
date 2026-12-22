namespace VisionSimulator.Core.Compatibility;

/// <summary>Rodzaj braku wykrytego w projekcie po wczytaniu.</summary>
public enum ProjectIssueKind
{
    /// <summary>Element drabinki, którego symulator nie wykonuje.</summary>
    LadderElement,

    /// <summary>Operand drabinki o nieznanym typie albo spoza pamięci sterownika.</summary>
    LadderOperand,

    /// <summary>Wywołanie podprogramu lub skok do ekranu, którego nie ma w projekcie.</summary>
    MissingTarget,

    /// <summary>Element ekranu pomijany albo rysowany w uproszczeniu.</summary>
    HmiElement,

    /// <summary>Operand ekranu o nieznanym typie albo spoza pamięci sterownika.</summary>
    HmiOperand,
}

/// <summary>Brak zgodności projektu z symulatorem: miejsce, opis i skutek dla działania programu lub ekranu.</summary>
/// <param name="Kind">Rodzaj braku.</param>
/// <param name="Location">Podprogram i szczebel albo ekran.</param>
/// <param name="Description">Czego brakuje.</param>
/// <param name="Effect">Co symulator robi w tym miejscu.</param>
/// <param name="Count">Liczba takich samych braków w jednym miejscu.</param>
/// <param name="SubroutineIndex">Pozycja podprogramu w projekcie; null dla ekranów.</param>
/// <param name="RungNumber">Numer szczebla liczony od 1; null dla ekranów.</param>
public sealed record ProjectIssue(
    ProjectIssueKind Kind,
    string Location,
    string Description,
    string Effect,
    int Count = 1,
    int? SubroutineIndex = null,
    int? RungNumber = null)
{
    /// <summary>Nazwa rodzaju braku do wyświetlenia.</summary>
    public string Category => Kind switch
    {
        ProjectIssueKind.LadderElement => "Element LAD",
        ProjectIssueKind.LadderOperand => "Operand LAD",
        ProjectIssueKind.MissingTarget => "Brak celu",
        ProjectIssueKind.HmiElement => "Element HMI",
        _ => "Operand HMI",
    };

    /// <summary>Czy brak wskazuje szczebel, który można pokazać w widoku drabinki.</summary>
    public bool HasRung => SubroutineIndex is not null && RungNumber is not null;
}
