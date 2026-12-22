namespace VisionSimulator.App;

/// <summary>Ustawienia pętli symulacji (sekcja <c>Simulation</c> w appsettings.json).</summary>
public sealed class SimulationOptions
{
    public const string SectionName = "Simulation";

    public int ScanIntervalMs { get; set; } = 25;

    /// <summary>
    /// Profil projektu JSON wczytywany przy starcie (ścieżka bezwzględna albo względna do katalogu programu).
    /// Pusty = model V350 bez symulacji obiektu. Układ pamięci z profilu działa tylko przy starcie.
    /// </summary>
    public string? ProfilePath { get; set; }

    /// <summary>
    /// Projekt VisiLogic (.vlp lub .udb) wczytywany przy starcie (ścieżka bezwzględna albo względna do katalogu
    /// programu). Pusty = program startuje bez projektu.
    /// </summary>
    public string? ProjectPath { get; set; }

    /// <summary>Przejście w RUN po udanym wczytaniu <see cref="ProjectPath"/>. Bez projektu nie ma znaczenia.</summary>
    public bool RunOnStart { get; set; }

    /// <summary>Zapis pamięci podtrzymywanej (MB, MI, ML, DW, MF, T, C) do pliku i odtwarzanie jej z projektem.</summary>
    public bool RetainMemory { get; set; } = true;

    /// <summary>
    /// Katalog plików pamięci (ścieżka bezwzględna albo względna do katalogu programu).
    /// Pusty = <c>%LOCALAPPDATA%\virtualplc\memory</c>.
    /// </summary>
    public string? RetainedMemoryPath { get; set; }
}
