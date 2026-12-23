using System.Globalization;

namespace VisionSimulator.Core.Localization;

/// <summary>One place that may name the interface language, with the name shown to the user when the value is wrong.</summary>
public sealed record UiLanguageSource(string Name, string? Value);

/// <summary>Resolved language code and the sources that held an unsupported value.</summary>
public sealed record UiLanguageSelection(string Code, IReadOnlyList<UiLanguageSource> Rejected);

/// <summary>
/// Selects and applies the language of user-facing text (en, de, pl).
/// </summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// Only the UI culture (resource lookup) is switched. <see cref="CultureInfo.CurrentCulture"/> stays untouched, so number
/// and date formats follow the regional settings of Windows, not the interface language.
/// Priority of the source: <c>--lang</c> > environment variable <c>VIRTUALPLC_LANG</c> > <c>Simulation:Language</c> >
/// system UI language > English.
/// </remarks>
public static class UiLanguage
{
    /// <summary>Name of the environment variable that selects the interface language.</summary>
    public const string EnvironmentVariable = "VIRTUALPLC_LANG";

    /// <summary>Fallback language, also the language of the neutral resources.</summary>
    public const string Default = "en";

    private static readonly string[] SupportedCodes = ["en", "de", "pl"];

    /// <summary>Supported language codes (ISO 639-1), in display order.</summary>
    public static IReadOnlyList<string> Supported => SupportedCodes;

    /// <summary>Code of the language applied last by <see cref="Apply"/> (English until then).</summary>
    public static string Current { get; private set; } = Default;

    /// <summary>Returns the supported code for <paramref name="code"/> or <c>null</c> when it is not supported.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var trimmed = code.Trim();
        return Array.Find(SupportedCodes, supported => string.Equals(supported, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolves the language code: the first source with a supported value, then the system UI culture, then English.
    /// </summary>
    /// <remarks>
    /// [ERROR HANDLING AND EDGE CASES]
    /// A wrong value must not stop a windowed program, so it is skipped and returned in
    /// <see cref="UiLanguageSelection.Rejected"/> for the log. Empty values count as "not set".
    /// </remarks>
    public static UiLanguageSelection Resolve(IEnumerable<UiLanguageSource> sources, CultureInfo systemUiCulture)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(systemUiCulture);

        var rejected = new List<UiLanguageSource>();
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.Value))
            {
                continue;
            }

            if (Normalize(source.Value) is { } code)
            {
                return new UiLanguageSelection(code, rejected);
            }

            rejected.Add(source);
        }

        return new UiLanguageSelection(Normalize(systemUiCulture.TwoLetterISOLanguageName) ?? Default, rejected);
    }

    /// <summary>
    /// Applies the language to the current thread and to threads created later (UI culture only).
    /// Returns the code actually applied; an unsupported code means English.
    /// </summary>
    public static string Apply(string code)
    {
        var normalized = Normalize(code) ?? Default;
        var culture = CultureInfo.GetCultureInfo(normalized);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Current = normalized;
        return normalized;
    }
}
