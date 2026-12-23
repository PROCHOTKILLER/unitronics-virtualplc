using System.Globalization;

namespace VisionSimulator.Core.Localization;

/// <summary>Fills the placeholders of a localized template with culture-independent values.</summary>
public static class TextFormat
{
    /// <summary>
    /// Formats <paramref name="template"/> with the invariant culture, so operand values and addresses look the same
    /// in every interface language.
    /// </summary>
    public static string Format(string template, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, template, args);
}
