using System.Globalization;
using System.IO;
using Microsoft.Extensions.Options;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.App.Services;

/// <summary>Przechowuje pamięć podtrzymywaną wczytanego projektu w pliku, tak jak bateria w sterowniku.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Kopia powstaje co 30 s, po RESET, przy zaniku zasilania, zmianie projektu i zamknięciu programu; niezmieniona
/// treść nie jest zapisywana. Błąd dysku trafia do dziennika i nie zatrzymuje symulacji.
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Kolejność blokad: najpierw <see cref="_gate"/>, potem <see cref="PlcMemory.SyncRoot"/>. Metod tej klasy nie wolno
/// wołać, trzymając już <see cref="PlcMemory.SyncRoot"/>, bo zapis okresowy zakleszczyłby się z wywołującym.
/// </remarks>
public sealed class RetainedMemoryService : IDisposable
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(30);

    private readonly PlcMemory _memory;
    private readonly SimulatorLog _log;
    private readonly string? _directory;
    private readonly Timer _timer;
    private readonly Lock _gate = new();
    private string? _path;
    private string _projectName = string.Empty;
    private string? _savedJson;
    private bool _saveFailed;
    private IReadOnlyList<int> _ncInputs = [];

    public RetainedMemoryService(PlcMemory memory, IOptions<SimulationOptions> options, SimulatorLog log)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);
        _memory = memory;
        _log = log;
        _directory = options.Value.RetainMemory ? ResolveDirectory(options.Value.RetainedMemoryPath) : null;
        _timer = new Timer(_ => Save(), state: null, SaveInterval, SaveInterval);
    }

    /// <summary>Numery wejść I bieżącego projektu oznaczonych jako styki NC; zapisywane razem z pamięcią.</summary>
    public IReadOnlyList<int> NcInputs
    {
        get
        {
            lock (_gate)
            {
                return _ncInputs;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                _ncInputs = value;
            }
        }
    }

    /// <summary>
    /// Wiąże pamięć z projektem i wpisuje zachowane wartości. Pamięć musi być wcześniej wyzerowana.
    /// Zwraca true, gdy wartości odtworzono z pliku.
    /// </summary>
    public bool Attach(string projectPath, string projectName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        ArgumentNullException.ThrowIfNull(projectName);

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Znaczniki NC należą do projektu, więc znikają przy jego zmianie także przy wyłączonym zapisie do pliku.
        NcInputs = [];
        if (_directory is null)
        {
            return false;
        }

        lock (_gate)
        {
            _path = RetainedMemoryStore.GetFilePath(_directory, projectPath);
            _projectName = projectName;
            _savedJson = null;
            _saveFailed = false;

            try
            {
                if (RetainedMemoryStore.Load(_path) is not { } snapshot)
                {
                    return false;
                }

                _ncInputs = snapshot.NcInputs;
                var skipped = snapshot.Restore(_memory);
                var savedAt = File.GetLastWriteTime(_path).ToString("g", CultureInfo.CurrentCulture);
                _log.Add($"Pamięć: odtworzono wartości zapisane {savedAt} (RESET zeruje pamięć).");
                if (skipped > 0)
                {
                    _log.Add($"Pamięć: pominięto {skipped} adresów spoza układu {_memory.Layout.Model}.");
                }

                return true;
            }
            catch (InvalidDataException ex)
            {
                _log.Add($"Pamięć: plik pominięty, sterownik startuje z wyzerowaną pamięcią — {ex.Message}");
                KeepRejectedFile(_path);
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                // Pliku nie udało się odczytać (np. blokada przez inny program), więc jego treść może być dobra.
                // Odłączenie ścieżki chroni ją przed nadpisaniem wyzerowaną pamięcią.
                _path = null;
                _log.Add($"Pamięć: nie odczytano pliku, wartości tej sesji nie będą zapisane — {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>Zapisuje pamięć bieżącego projektu i kończy powiązanie z nim (przed zmianą projektu).</summary>
    public void Detach()
    {
        lock (_gate)
        {
            Save();
            _path = null;
            _savedJson = null;
        }
    }

    /// <summary>Zapisuje pamięć, jeśli projekt jest wczytany, a treść się zmieniła. Można wołać z dowolnego wątku.</summary>
    public void Save()
    {
        lock (_gate)
        {
            if (_path is null)
            {
                return;
            }

            try
            {
                var snapshot = RetainedMemorySnapshot.Capture(_memory, _projectName) with { NcInputs = _ncInputs };
                var json = RetainedMemoryStore.Serialize(snapshot);
                if (json == _savedJson)
                {
                    return;
                }

                RetainedMemoryStore.Save(_path, json);
                _savedJson = json;
                _saveFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // [INTENCJA I POWÓD DZIAŁANIA]
                // Zapis powtarza się co 30 s; jeden wpis na serię błędów nie zasłania reszty dziennika.
                if (!_saveFailed)
                {
                    _log.Add($"Pamięć: nie zapisano pliku — {ex.Message}");
                }

                _saveFailed = true;
            }
        }
    }

    public void Dispose() => _timer.Dispose();

    private static string ResolveDirectory(string? configured) =>
        string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "virtualplc", "memory")
            : Path.GetFullPath(configured.Trim(), AppContext.BaseDirectory);

    private void KeepRejectedFile(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add($"Pamięć: nie zachowano kopii odrzuconego pliku — {ex.Message}");
        }
    }
}
