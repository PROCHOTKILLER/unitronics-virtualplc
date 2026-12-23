using System.Globalization;
using System.IO;
using Microsoft.Extensions.Options;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.Services;

/// <summary>Keeps the retained memory of the loaded project in a file, like the battery in the controller.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A copy is written every 30 s, after RESET, on power failure, on project change and on program exit; unchanged content
/// is not written. A disk error goes to the log and does not stop the simulation.
/// [WARNINGS AND CONSEQUENCES]
/// Lock order: first <see cref="_gate"/>, then <see cref="PlcMemory.SyncRoot"/>. Methods of this class must not be called
/// while already holding <see cref="PlcMemory.SyncRoot"/>, because the periodic save would deadlock with the caller.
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

    /// <summary>Numbers of the current project's I inputs marked as NC contacts; saved together with the memory.</summary>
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
    /// Binds the memory to a project and writes the retained values into it. The memory must be cleared beforehand.
    /// Returns true when the values were restored from the file.
    /// </summary>
    public bool Attach(string projectPath, string projectName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        ArgumentNullException.ThrowIfNull(projectName);

        // [INTENT AND RATIONALE]
        // NC marks belong to the project, so they disappear when it changes, also when saving to a file is disabled.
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
                _log.Add(TextFormat.Format(AppText.Retain_Restored, savedAt));
                if (skipped > 0)
                {
                    _log.Add(TextFormat.Format(AppText.Retain_Skipped, skipped, _memory.Layout.Model));
                }

                return true;
            }
            catch (InvalidDataException ex)
            {
                _log.Add(TextFormat.Format(AppText.Retain_FileRejected, ex.Message));
                KeepRejectedFile(_path);
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // [ERROR HANDLING AND EDGE CASES]
                // The file could not be read (for example locked by another program), so its content may be good.
                // Detaching the path protects it from being overwritten with the cleared memory.
                _path = null;
                _log.Add(TextFormat.Format(AppText.Retain_FileUnreadable, ex.Message));
                return false;
            }
        }
    }

    /// <summary>Saves the memory of the current project and ends the binding to it (before a project change).</summary>
    public void Detach()
    {
        lock (_gate)
        {
            Save();
            _path = null;
            _savedJson = null;
        }
    }

    /// <summary>Saves the memory if a project is loaded and the content has changed. May be called from any thread.</summary>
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
                // [INTENT AND RATIONALE]
                // The save repeats every 30 s; one entry per series of errors does not hide the rest of the log.
                if (!_saveFailed)
                {
                    _log.Add(TextFormat.Format(AppText.Retain_NotSaved, ex.Message));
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
            _log.Add(TextFormat.Format(AppText.Retain_CopyNotKept, ex.Message));
        }
    }
}
