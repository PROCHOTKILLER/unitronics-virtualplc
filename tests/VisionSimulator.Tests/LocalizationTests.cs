using System.Globalization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Tests;

/// <summary>Selection of the interface language and its effect on the texts.</summary>
[Collection("UiLanguage")]
public sealed class LocalizationTests
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Theory]
    [InlineData("de-DE", "de")]
    [InlineData("de-AT", "de")]
    [InlineData("pl-PL", "pl")]
    [InlineData("en-US", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    public void Resolve_SystemCultureOnly_MapsToSupportedLanguageOrEnglish(string systemCulture, string expected)
    {
        var selection = UiLanguage.Resolve([], CultureInfo.GetCultureInfo(systemCulture));

        Assert.Equal(expected, selection.Code);
        Assert.Empty(selection.Rejected);
    }

    [Fact]
    public void Resolve_FirstSourceWithValueWins()
    {
        var selection = UiLanguage.Resolve([new("first", null), new("second", "pl"), new("third", "en")], German);

        Assert.Equal("pl", selection.Code);
    }

    [Fact]
    public void Resolve_UnsupportedValue_IsSkippedAndReported()
    {
        var selection = UiLanguage.Resolve([new("first", "xx"), new("second", "pl")], German);

        Assert.Equal("pl", selection.Code);
        Assert.Equal(new UiLanguageSource("first", "xx"), Assert.Single(selection.Rejected));
    }

    [Fact]
    public void Resolve_OnlyUnsupportedValue_FallsBackToSystemLanguage()
    {
        var selection = UiLanguage.Resolve([new("first", "en_US.UTF-8")], German);

        Assert.Equal("de", selection.Code);
        Assert.Single(selection.Rejected);
    }

    [Theory]
    [InlineData("DE", "de")]
    [InlineData(" pl ", "pl")]
    public void Resolve_Value_IsCaseInsensitiveAndTrimmed(string value, string expected)
    {
        Assert.Equal(expected, UiLanguage.Resolve([new("first", value)], CultureInfo.InvariantCulture).Code);
    }

    [Fact]
    public void Apply_SetsUiCultureButNotFormattingCulture()
    {
        var formattingBefore = CultureInfo.CurrentCulture;
        try
        {
            var applied = UiLanguage.Apply("de");

            Assert.Equal("de", applied);
            Assert.Equal("de", UiLanguage.Current);
            Assert.Equal("de", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            Assert.Same(formattingBefore, CultureInfo.CurrentCulture);
        }
        finally
        {
            UiLanguage.Apply("en");
        }
    }

    [Theory]
    [InlineData("en", "Load project…", "digital output")]
    [InlineData("de", "Projekt laden…", "Digitalausgang")]
    [InlineData("pl", "Wczytaj projekt…", "wyjście cyfrowe")]
    public void Texts_FollowTheActiveLanguage(string language, string appText, string coreText)
    {
        try
        {
            UiLanguage.Apply(language);

            Assert.Equal(appText, AppText.Toolbar_LoadProject);
            Assert.Equal(coreText, CoreText.Io_DigitalOutput);
        }
        finally
        {
            UiLanguage.Apply("en");
        }
    }
}

/// <summary>Switching the UI language is process-wide state, so these tests must not run in parallel with other tests.</summary>
[CollectionDefinition("UiLanguage", DisableParallelization = true)]
public sealed class UiLanguageSerialGroup;
