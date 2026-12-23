namespace VisionSimulator.App;

/// <summary>Settings of the simulation loop (section <c>Simulation</c> in appsettings.json).</summary>
public sealed class SimulationOptions
{
    public const string SectionName = "Simulation";

    /// <summary>
    /// Interface language: <c>en</c>, <c>de</c> or <c>pl</c>. Empty = language of the system, English for any other one.
    /// The <c>--lang</c> argument and the <c>VIRTUALPLC_LANG</c> variable have priority.
    /// </summary>
    public string? Language { get; set; }

    public int ScanIntervalMs { get; set; } = 25;

    /// <summary>
    /// Project profile JSON loaded at startup (absolute path or relative to the program folder).
    /// Empty = V350 model without plant simulation. The memory layout of the profile is applied only at startup.
    /// </summary>
    public string? ProfilePath { get; set; }

    /// <summary>
    /// VisiLogic project (.vlp or .udb) loaded at startup (absolute path or relative to the program folder).
    /// Empty = the program starts without a project.
    /// </summary>
    public string? ProjectPath { get; set; }

    /// <summary>Switches to RUN after <see cref="ProjectPath"/> has loaded successfully. No effect without a project.</summary>
    public bool RunOnStart { get; set; }

    /// <summary>Saves the retained memory (MB, MI, ML, DW, MF, T, C) to a file and restores it with the project.</summary>
    public bool RetainMemory { get; set; } = true;

    /// <summary>
    /// Folder of the memory files (absolute path or relative to the program folder).
    /// Empty = <c>%LOCALAPPDATA%\virtualplc\memory</c>.
    /// </summary>
    public string? RetainedMemoryPath { get; set; }
}
