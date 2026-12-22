using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>Jeden etap cyklu skanu (timery, drabinka, symulacja I/O).</summary>
public interface IScanStep
{
    void Execute(PlcMemory memory, ScanContext context);
}

/// <summary>Dane bieżącego cyklu skanu przekazywane do każdego etapu.</summary>
/// <param name="Elapsed">Czas od poprzedniego skanu.</param>
/// <param name="ScanNumber">Numer skanu od ostatniego włączenia zasilania lub RESET.</param>
/// <param name="IsFirstScan">Pierwszy skan po włączeniu zasilania lub RESET (SB 2 = 1).</param>
/// <param name="MemoryRetained">Pamięć podtrzymywana przetrwała ostatnie wyłączenie; po RESET jest wyzerowana.</param>
public sealed record ScanContext(TimeSpan Elapsed, long ScanNumber, bool IsFirstScan, bool MemoryRetained = false)
{
    /// <summary>Pierwszy skan z wyzerowaną pamięcią, czyli po RESET albo po pierwszym wczytaniu projektu.</summary>
    public bool IsColdStart => IsFirstScan && !MemoryRetained;
}
