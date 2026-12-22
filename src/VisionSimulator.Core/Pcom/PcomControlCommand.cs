namespace VisionSimulator.Core.Pcom;

/// <summary>Żądanie sterowania pracą symulowanego sterownika, zgłaszane przez polecenia ST i CC*.</summary>
public enum PcomControlCommand
{
    /// <summary>Zatrzymanie programu.</summary>
    Stop = 0,

    /// <summary>Uruchomienie programu.</summary>
    Run = 1,

    /// <summary>Inicjalizacja (<c>CCI</c>): zeruje także pamięć podtrzymywaną.</summary>
    Reset = 2,

    /// <summary>Restart (<c>CCE</c>): program od początku, pamięć podtrzymywana zostaje.</summary>
    Restart = 3,
}
