using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Stan panelu HMI współdzielony między interpreterem LAD (skok do ekranu) a interfejsem użytkownika.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Ekran ma dwa numery: identyfikator w projekcie (Pages.Id), którym posługują się LAD i HMIJumps, oraz numer w sterowniku
/// (Pages.GUID), widoczny w SI 252/251 i w rejestrach z numerem ekranu. Tablica ekranów jest niezmienna i podmieniana
/// atomowo z wątku UI; bez niej oba numery są tożsame.
/// </remarks>
public sealed class HmiState
{
    private int _currentDisplayId;
    private int _previousDisplayId;
    private DisplayTable? _displays;

    /// <summary>Identyfikator aktualnie wyświetlanego ekranu; 0 oznacza, że żaden ekran nie został jeszcze wybrany.</summary>
    public int CurrentDisplayId => Volatile.Read(ref _currentDisplayId);

    /// <summary>Identyfikator ekranu wyświetlanego przed ostatnią zmianą; 0 przed pierwszą zmianą.</summary>
    public int PreviousDisplayId => Volatile.Read(ref _previousDisplayId);

    /// <summary>Numer bieżącego ekranu w sterowniku (SI 252).</summary>
    public int CurrentDisplayNumber => NumberOf(CurrentDisplayId);

    /// <summary>Numer poprzedniego ekranu w sterowniku (SI 251).</summary>
    public int PreviousDisplayNumber => NumberOf(PreviousDisplayId);

    /// <summary>Wczytuje ekrany projektu; pusta lista wyłącza przeliczanie numerów i kontrolę istnienia ekranu.</summary>
    public void LoadDisplays(IReadOnlyList<HmiDisplay> displays)
    {
        ArgumentNullException.ThrowIfNull(displays);

        var numbers = new Dictionary<int, int>();
        var ids = new Dictionary<int, int>();
        foreach (var display in displays)
        {
            if (numbers.TryAdd(display.Id, display.Number))
            {
                ids.TryAdd(display.Number, display.Id);
            }
        }

        Volatile.Write(ref _displays, numbers.Count == 0 ? null : new DisplayTable(numbers, ids));
    }

    /// <summary>Czy ekran istnieje w projekcie (bez wczytanych ekranów zawsze tak).</summary>
    public bool IsKnownDisplay(int id) => Volatile.Read(ref _displays)?.NumberById.ContainsKey(id) ?? true;

    /// <summary>Szuka identyfikatora ekranu po numerze ze sterownika.</summary>
    public bool TryFindByNumber(int number, out int id)
    {
        if (Volatile.Read(ref _displays) is { } displays)
        {
            return displays.IdByNumber.TryGetValue(number, out id);
        }

        id = number;
        return true;
    }

    /// <summary>
    /// Zdarzenie zmiany ekranu.
    /// [OSTRZEŻENIA I KONSEKWENCJE]
    /// Wywoływane w wątku, który zmienił ekran (zwykle wątek skanu) — obsługa w UI musi przejść na wątek interfejsu
    /// i nie może blokować.
    /// </summary>
    public event EventHandler? DisplayChanged;

    /// <summary>Przełącza ekran; zdarzenie jest zgłaszane tylko przy faktycznej zmianie identyfikatora.</summary>
    public void ShowDisplay(int id)
    {
        var previous = Interlocked.Exchange(ref _currentDisplayId, id);
        if (previous != id)
        {
            Volatile.Write(ref _previousDisplayId, previous);
            DisplayChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // Identyfikator spoza projektu (np. 0 przed pierwszym ekranem albo ekran poprzedniego projektu) wraca bez zmian.
    private int NumberOf(int id) =>
        Volatile.Read(ref _displays) is { } displays && displays.NumberById.TryGetValue(id, out var number) ? number : id;

    private sealed record DisplayTable(IReadOnlyDictionary<int, int> NumberById, IReadOnlyDictionary<int, int> IdByNumber);
}
