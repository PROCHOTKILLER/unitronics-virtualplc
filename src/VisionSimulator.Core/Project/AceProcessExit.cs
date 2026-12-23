using System.Runtime.InteropServices;

namespace VisionSimulator.Core.Project;

/// <summary>Ends the process without unloading the libraries of the ACE database engine.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// ACE from an installed Office loads the shared Office libraries into the process. Now and then their unloading never
/// ends: the window is closed, but the process stays in the background and locks the program file. A process that has
/// loaded ACE therefore ends without notifying the libraries. Everything must be saved before the call.
/// </remarks>
public static class AceProcessExit
{
    private const string EngineLibrary = "aceoledb.dll";

    /// <summary>Whether this process has loaded the ACE provider (never in the x86 version, which uses Jet).</summary>
    public static bool IsEngineLoaded => IsLibraryLoaded(EngineLibrary);

    /// <summary>Ends the process at once if ACE is loaded; otherwise returns, and the process ends in the normal way.</summary>
    public static void EndIfEngineLoaded(int exitCode)
    {
        if (IsEngineLoaded)
        {
            TerminateProcess(GetCurrentProcess(), unchecked((uint)exitCode));
        }
    }

    internal static bool IsLibraryLoaded(string fileName) => GetModuleHandle(fileName) != IntPtr.Zero;

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandle(string moduleName);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
}
