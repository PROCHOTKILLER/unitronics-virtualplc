using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Force table: list of forced bits with adding by address, changing the value and releasing.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// <see cref="ForceTable"/> is the source of truth; the rows are rebuilt from <see cref="ForceTable.Snapshot"/> after
/// every <see cref="ForceTable.Changed"/> event, so a force set in the operand table appears here automatically.
/// [WARNINGS AND CONSEQUENCES]
/// Forces are applied by the scan stages (before and after the ladder); in STOP the state in memory changes only after RUN.
/// </remarks>
public sealed partial class ForceTableViewModel : ObservableObject
{
    private readonly PlcMemory _memory;
    private readonly ForceTable _force;
    private readonly Dispatcher _dispatcher;
    private IReadOnlyDictionary<OperandAddress, string> _descriptions = new Dictionary<OperandAddress, string>();

    [ObservableProperty]
    private string _addressInput = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private string _summary = AppText.Force_None;

    /// <summary>The tab is visible; only then the bit states are read on every tick of the UI timer.</summary>
    [ObservableProperty]
    private bool _isActive;

    public ForceTableViewModel(PlcMemory memory, ForceTable force)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(force);
        _memory = memory;
        _force = force;
        _dispatcher = Dispatcher.CurrentDispatcher;

        // [WARNINGS AND CONSEQUENCES]
        // Changed can come from any thread (for example a PCOM command); rows are rebuilt only on the UI thread.
        _force.Changed += (_, _) => _dispatcher.InvokeAsync(Rebuild);
    }

    public ObservableCollection<ForceRow> Rows { get; } = [];

    /// <summary>Stores the project operand descriptions for the description column.</summary>
    public void SetProject(VisiLogicProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _descriptions = ProjectOperandCatalog.Descriptions(project);
        Rebuild();
    }

    /// <summary>Reads the state of the forced bits in memory; the caller holds <c>lock (memory.SyncRoot)</c>.</summary>
    public IReadOnlyList<KeyValuePair<ForceRow, string>>? CaptureValues()
    {
        if (!IsActive || Rows.Count == 0)
        {
            return null;
        }

        var values = new List<KeyValuePair<ForceRow, string>>(Rows.Count);
        foreach (var row in Rows)
        {
            var value = _memory.Contains(row.Address) ? (_memory.GetBit(row.Address) ? "1" : "0") : "—";
            values.Add(new(row, value));
        }

        return values;
    }

    /// <summary>Writes the read states to the rows; call outside the memory lock.</summary>
    public static void ApplyValues(IReadOnlyList<KeyValuePair<ForceRow, string>>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (row, value) in values)
        {
            row.MemoryValue = value;
        }
    }

    [RelayCommand]
    private void AddOn() => AddFromInput(true);

    [RelayCommand]
    private void AddOff() => AddFromInput(false);

    [RelayCommand]
    private void SetOn(ForceRow? row) => SetValue(row, true);

    [RelayCommand]
    private void SetOff(ForceRow? row) => SetValue(row, false);

    [RelayCommand]
    private void Release(ForceRow? row)
    {
        if (row is not null && _force.Release(row.Address))
        {
            Message = TextFormat.Format(AppText.Common_Released, row.Address);
        }
    }

    [RelayCommand]
    private void ReleaseAll()
    {
        if (Rows.Count > 0)
        {
            _force.ReleaseAll();
            Message = AppText.Force_AllReleased;
        }
    }

    private void AddFromInput(bool value)
    {
        if (!OperandAddress.TryParse(AddressInput, out var address))
        {
            Message = AppText.Force_InvalidAddress;
            return;
        }

        if (!address.Type.IsBit())
        {
            Message = TextFormat.Format(AppText.Force_NotBit, address);
            return;
        }

        bool exists;
        lock (_memory.SyncRoot)
        {
            exists = _memory.Contains(address);
        }

        if (!exists)
        {
            Message = TextFormat.Format(AppText.Force_OutsideMemory, address);
            return;
        }

        _force.Force(address, value);
        AddressInput = string.Empty;
        Message = TextFormat.Format(AppText.Common_Forced, address, value ? 1 : 0);
    }

    private void SetValue(ForceRow? row, bool value)
    {
        if (row is not null)
        {
            _force.Force(row.Address, value);
        }
    }

    private void Rebuild()
    {
        var forced = _force.Snapshot();
        var existing = Rows.ToDictionary(r => r.Address);

        // [INTENT AND RATIONALE]
        // Existing rows are updated in place, so that a 1/0 change does not lose the selection in the table.
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (!forced.ContainsKey(Rows[i].Address))
            {
                Rows.RemoveAt(i);
            }
        }

        foreach (var (address, value) in forced.OrderBy(p => p.Key.Type).ThenBy(p => p.Key.Index))
        {
            if (existing.TryGetValue(address, out var row))
            {
                row.ForcedValue = value;
                continue;
            }

            var description = _descriptions.TryGetValue(address, out var text) ? text : string.Empty;
            var insertAt = 0;
            while (insertAt < Rows.Count && Compare(Rows[insertAt].Address, address) < 0)
            {
                insertAt++;
            }

            Rows.Insert(insertAt, new ForceRow(address, description, value));
        }

        Summary = Rows.Count == 0
            ? AppText.Force_None
            : string.Format(CultureInfo.CurrentCulture, AppText.Force_Count, Rows.Count);
    }

    private static int Compare(OperandAddress left, OperandAddress right)
    {
        var byType = left.Type.CompareTo(right.Type);
        return byType != 0 ? byType : left.Index.CompareTo(right.Index);
    }
}
