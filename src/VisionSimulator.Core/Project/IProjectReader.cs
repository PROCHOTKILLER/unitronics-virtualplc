namespace VisionSimulator.Core.Project;

/// <summary>Loads a VisiLogic project (.vlp = ZIP with Current_OPLC.udb, or directly a .udb / .vlx database).</summary>
public interface IProjectReader
{
    Task<VisiLogicProject> ReadAsync(string path, CancellationToken cancellationToken = default);
}
