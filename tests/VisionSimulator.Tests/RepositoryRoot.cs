namespace VisionSimulator.Tests;

/// <summary>Finds the source tree for tests that read source files (resources, comments).</summary>
internal static class RepositoryRoot
{
    private static readonly string ResourcePath = Path.Combine("src", "VisionSimulator.Core", "Resources");

    public static string Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ResourcePath)))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"Directory {ResourcePath} not found above {AppContext.BaseDirectory}.");
    }
}
