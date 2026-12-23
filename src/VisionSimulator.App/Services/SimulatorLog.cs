using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;

namespace VisionSimulator.App.Services;

/// <summary>Event log for the user interface: the latest entries, newest on top.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// <see cref="Add"/> may be called from any thread (PCOM, scan loop); the collection is modified only on the UI thread
/// through the Dispatcher, so <see cref="Entries"/> may be bound in XAML.
/// </remarks>
public sealed class SimulatorLog
{
    public const int Capacity = 200;

    public ObservableCollection<string> Entries { get; } = [];

    public void Add(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var line = $"{DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  {message}";
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Insert(line);
            return;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // No waiting for the UI: the scan thread and PCOM threads must not be blocked by a busy interface.
        dispatcher.InvokeAsync(() => Insert(line));
    }

    private void Insert(string line)
    {
        Entries.Insert(0, line);
        while (Entries.Count > Capacity)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }
}
