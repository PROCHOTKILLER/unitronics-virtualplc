using System.IO;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Profile;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.Services;

/// <summary>Project profile determined at startup: memory layout, plant model and messages for the log.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The memory layout must be known before the DI container is built (<see cref="PlcMemory"/> singleton), so the profile
/// from <c>Simulation:ProfilePath</c> is loaded before <c>Build()</c>. A profile loaded later from the UI can change only
/// the plant behavior, not the memory layout.
/// [ERROR HANDLING AND EDGE CASES]
/// A wrong or missing profile does not block startup: the program runs on the V350 layout without plant simulation,
/// and the cause goes to the log.
/// </remarks>
public sealed record StartupProfile(PlcMemoryLayout Layout, PlantModel? Plant, string? Path, IReadOnlyList<string> Messages)
{
    public static StartupProfile Resolve(string? configuredPath, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return new StartupProfile(PlcMemoryLayout.V350, null, null, [AppText.Profile_NotConfigured]);
        }

        var path = System.IO.Path.GetFullPath(configuredPath.Trim(), baseDirectory);
        try
        {
            var profile = SimulatorProfileLoader.Load(path);
            var plant = SimulatorProfileLoader.Compile(profile);
            return new StartupProfile(
                plant.Layout,
                plant,
                path,
                [TextFormat.Format(AppText.Profile_Loaded, System.IO.Path.GetFileName(path), Describe(plant))]);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new StartupProfile(
                PlcMemoryLayout.V350,
                null,
                path,
                [TextFormat.Format(AppText.Profile_StartupError, System.IO.Path.GetFileName(path), ex.Message)]);
        }
    }

    /// <summary>One-line description of the model for the status bar and the log.</summary>
    public static string Describe(PlantModel plant)
    {
        ArgumentNullException.ThrowIfNull(plant);
        var name = plant.Name.Length == 0 ? AppText.Profile_Unnamed : plant.Name;
        return TextFormat.Format(
            AppText.Profile_Description,
            name,
            plant.Layout.Model,
            plant.InitialValues.Count,
            plant.DigitalFeedback.Count,
            plant.AnalogFollowers.Count);
    }
}
