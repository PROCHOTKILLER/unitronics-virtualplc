using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

// [WARNINGS AND CONSEQUENCES]
// EndIfEngineLoaded is not called here: with ACE loaded by another test it would end the test process.
public class AceProcessExitTests
{
    [Theory]
    [InlineData("kernel32.dll", true)]
    [InlineData("KERNEL32.DLL", true)]
    [InlineData("no-such-library.dll", false)]
    public void IsLibraryLoaded_ChecksTheCurrentProcess(string fileName, bool expected) =>
        Assert.Equal(expected, AceProcessExit.IsLibraryLoaded(fileName));
}
