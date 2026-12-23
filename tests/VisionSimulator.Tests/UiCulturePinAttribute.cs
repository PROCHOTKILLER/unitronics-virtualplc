using System.Reflection;
using VisionSimulator.Core.Localization;
using Xunit.Sdk;

[assembly: VisionSimulator.Tests.UiCulturePin]

namespace VisionSimulator.Tests;

/// <summary>Pins the UI language to English before every test of the assembly.</summary>
/// <remarks>
/// [INTENT AND RATIONALE]
/// Tests assert message text produced by Core; without the pin the result would depend on the language of the machine
/// that runs them. An assembly-level <see cref="BeforeAfterTestAttribute"/> is used instead of a module initializer
/// (which would trigger CA2255 in a library) and also repairs the culture after a test that changed it.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class UiCulturePinAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc />
    public override void Before(MethodInfo methodUnderTest)
    {
        UiLanguage.Apply("en");
    }
}
