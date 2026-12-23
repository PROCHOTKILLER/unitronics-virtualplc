using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VisionSimulator.Tests;

/// <summary>
/// Every resource set must have the same keys in en, de and pl, the same placeholder indices per key and no empty values.
/// </summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// The .resx files are parsed as XML, because ResourceManager hides a missing translation behind the English fallback.
/// </remarks>
public sealed partial class ResourceParityTests
{
    private static readonly string[] Languages = ["de", "pl"];

    public static TheoryData<string> ResourceSets => ["AppText", "CoreText"];

    [Theory]
    [MemberData(nameof(ResourceSets))]
    public void Satellites_HaveSameKeysAsNeutralResource(string baseName)
    {
        var neutral = Load(baseName, null);
        Assert.NotEmpty(neutral);

        foreach (var language in Languages)
        {
            var translated = Load(baseName, language);

            Assert.Empty(neutral.Keys.Except(translated.Keys, StringComparer.Ordinal));
            Assert.Empty(translated.Keys.Except(neutral.Keys, StringComparer.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(ResourceSets))]
    public void Satellites_HaveSamePlaceholderIndicesPerKey(string baseName)
    {
        var neutral = Load(baseName, null);

        foreach (var language in Languages)
        {
            var translated = Load(baseName, language);
            foreach (var (key, value) in neutral)
            {
                if (translated.TryGetValue(key, out var other))
                {
                    Assert.True(
                        Placeholders(value).SetEquals(Placeholders(other)),
                        $"Key '{key}' has different placeholder indices in '{language}'.");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(ResourceSets))]
    public void AllLanguages_HaveNoEmptyValues(string baseName)
    {
        foreach (var language in new string?[] { null, "de", "pl" })
        {
            foreach (var (key, value) in Load(baseName, language))
            {
                Assert.False(string.IsNullOrWhiteSpace(value), $"Key '{key}' is empty in '{language ?? "en"}'.");
            }
        }
    }

    private static HashSet<int> Placeholders(string value) =>
        [.. PlaceholderPattern().Matches(value).Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))];

    private static Dictionary<string, string> Load(string baseName, string? language)
    {
        var fileName = language is null ? $"{baseName}.resx" : $"{baseName}.{language}.resx";
        var document = XDocument.Load(Path.Combine(RepositoryRoot.Find(), "src", "VisionSimulator.Core", "Resources", fileName));
        return document.Root!
            .Elements("data")
            .ToDictionary(
                element => (string)element.Attribute("name")!,
                element => element.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderPattern();
}
