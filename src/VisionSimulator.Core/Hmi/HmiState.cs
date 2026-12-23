using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>HMI panel state shared between the LAD interpreter (jump to a display) and the user interface.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A display has two numbers: the identifier in the project (Pages.Id), used by LAD and HMIJumps, and the number in the
/// controller (Pages.GUID), visible in SI 252/251 and in registers with a display number. The display table is immutable and
/// replaced atomically from the UI thread; without it both numbers are identical.
/// </remarks>
public sealed class HmiState
{
    private int _currentDisplayId;
    private int _previousDisplayId;
    private DisplayTable? _displays;

    /// <summary>Identifier of the currently shown display; 0 means that no display has been selected yet.</summary>
    public int CurrentDisplayId => Volatile.Read(ref _currentDisplayId);

    /// <summary>Identifier of the display shown before the last change; 0 before the first change.</summary>
    public int PreviousDisplayId => Volatile.Read(ref _previousDisplayId);

    /// <summary>Number of the current display in the controller (SI 252).</summary>
    public int CurrentDisplayNumber => NumberOf(CurrentDisplayId);

    /// <summary>Number of the previous display in the controller (SI 251).</summary>
    public int PreviousDisplayNumber => NumberOf(PreviousDisplayId);

    /// <summary>Loads the project displays; an empty list turns off number conversion and the display existence check.</summary>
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

    /// <summary>Whether the display exists in the project (always true when no displays are loaded).</summary>
    public bool IsKnownDisplay(int id) => Volatile.Read(ref _displays)?.NumberById.ContainsKey(id) ?? true;

    /// <summary>Finds a display identifier by the controller number.</summary>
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
    /// Display change event.
    /// [WARNINGS AND CONSEQUENCES]
    /// Raised on the thread that changed the display (usually the scan thread); a handler in the UI must switch to the
    /// interface thread and must not block.
    /// </summary>
    public event EventHandler? DisplayChanged;

    /// <summary>Switches the display; the event is raised only when the identifier actually changes.</summary>
    public void ShowDisplay(int id)
    {
        var previous = Interlocked.Exchange(ref _currentDisplayId, id);
        if (previous != id)
        {
            Volatile.Write(ref _previousDisplayId, previous);
            DisplayChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // [ERROR HANDLING AND EDGE CASES]
    // An identifier outside the project (e.g. 0 before the first display, or a display of the previous project) is returned
    // unchanged.
    private int NumberOf(int id) =>
        Volatile.Read(ref _displays) is { } displays && displays.NumberById.TryGetValue(id, out var number) ? number : id;

    private sealed record DisplayTable(IReadOnlyDictionary<int, int> NumberById, IReadOnlyDictionary<int, int> IdByNumber);
}
