using System.Buffers;

namespace VisionSimulator.Tests;

/// <summary>Keeps the sources in English: Polish letters belong to the Polish resources and to selected test data.</summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// A user-facing text typed into the code would be shown in one language only. Polish letters are an easy sign of it.
/// The letters are written as escapes, so that this file passes its own check.
/// </remarks>
public sealed class SourceLanguageTests
{
    private static readonly SearchValues<char> PolishLetters = SearchValues.Create(
        "\u0105\u0107\u0119\u0142\u0144\u00F3\u015B\u017A\u017C\u0104\u0106\u0118\u0141\u0143\u00D3\u015A\u0179\u017B");

    private static readonly string[] CheckedDirectories = ["src", "tests", "examples", ".github"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "redist"];

    private static readonly string[] CheckedExtensions =
        [".cs", ".csproj", ".editorconfig", ".gitignore", ".json", ".manifest", ".md", ".props", ".resx", ".slnx", ".xaml", ".yml"];

    /// <summary>Test files that need Polish letters as input data, with the reason.</summary>
    private static readonly Dictionary<string, string> TestData = new(StringComparer.Ordinal)
    {
        ["HmiAsciiTextTests.cs"] = "CP1250 characters in ASCII string registers",
        ["HmiStyleTests.cs"] = "CP1250 texts in element property bags",
        ["LocalizationTests.cs"] = "expected Polish interface texts",
        ["RetainedMemoryTests.cs"] = "project file names with letters outside ASCII",
    };

    [Fact]
    public void Sources_HavePolishLettersOnlyInPolishResourcesAndTestData()
    {
        var root = RepositoryRoot.Find();
        var files = CheckedDirectories
            .Select(directory => Path.Combine(root, directory))
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root))
            .Where(file => IsChecked(Path.GetRelativePath(root, file)))
            .ToList();
        Assert.NotEmpty(files);

        var found = files
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (File: file, Line: index + 1, Text: line)))
            .Where(entry => entry.Text.AsSpan().ContainsAny(PolishLetters))
            .Select(entry => $"{Path.GetRelativePath(root, entry.File)}:{entry.Line}");

        Assert.Empty(found);
    }

    private static bool IsChecked(string relativePath)
    {
        var name = Path.GetFileName(relativePath);
        return CheckedExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)
            && !name.EndsWith(".pl.resx", StringComparison.OrdinalIgnoreCase)
            && !TestData.ContainsKey(name)
            && !relativePath.Split(Path.DirectorySeparatorChar).Intersect(SkippedDirectories, StringComparer.OrdinalIgnoreCase).Any();
    }
}
