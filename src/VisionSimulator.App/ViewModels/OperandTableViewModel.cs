using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Project operand table: all operands with description, use in LAD/HMI and live value.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The rows are created when the project is loaded (<see cref="SetProject"/>), and the filter replaces the whole
/// <see cref="Rows"/> list at once (one notification instead of thousands of collection events). Reading values is split
/// into <see cref="CaptureValues"/> (under the memory lock) and <see cref="ApplyValues"/> (outside of it).
/// [WARNINGS AND CONSEQUENCES]
/// A toggle of a forced bit is overwritten in the next scan; the row then shows a message.
/// An operand held in <see cref="VirtualInputs"/> is written through it, otherwise the scan would undo the change.
/// </remarks>
public sealed partial class OperandTableViewModel : ObservableObject
{
    private readonly PlcMemory _memory;
    private readonly ForceTable _force;
    private readonly VirtualInputs _inputs;
    private readonly Dispatcher _dispatcher;
    private OperandRow[] _all = [];

    [ObservableProperty]
    private IReadOnlyList<OperandRow> _rows = [];

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private string _typeFilter = AllTypes;

    [ObservableProperty]
    private bool _usedOnly;

    [ObservableProperty]
    private string _summary = AppText.Operand_NoProject;

    [ObservableProperty]
    private string _message = string.Empty;

    /// <summary>The tab is visible; only then the values are read on every tick of the UI timer.</summary>
    [ObservableProperty]
    private bool _isActive;

    public OperandTableViewModel(PlcMemory memory, ForceTable force, VirtualInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(force);
        ArgumentNullException.ThrowIfNull(inputs);
        _memory = memory;
        _force = force;
        _inputs = inputs;
        _dispatcher = Dispatcher.CurrentDispatcher;

        // [WARNINGS AND CONSEQUENCES]
        // Changed can come from any thread; rows are modified only on the UI thread.
        _force.Changed += (_, _) => _dispatcher.InvokeAsync(RefreshForced);
    }

    /// <summary>The type filter entry that shows every operand type.</summary>
    public static string AllTypes => AppText.Common_All;

    public ObservableCollection<string> Types { get; } = [AllTypes];

    /// <summary>Builds the rows from the project operands; <paramref name="layout"/> is the loaded ladder layout.</summary>
    public void SetProject(VisiLogicProject project, LadderLayout layout)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(layout);

        IReadOnlyList<ProjectOperand> operands;
        lock (_memory.SyncRoot)
        {
            operands = ProjectOperandCatalog.Build(project, layout, _memory);
        }

        _all = operands
            .Select(o => new OperandRow(o.Address, o.Description, ProjectOperandCatalog.FormatUsage(o), ProjectOperandCatalog.FormatUsageDetails(o)))
            .ToArray();

        Types.Clear();
        Types.Add(AllTypes);
        foreach (var type in _all.Select(r => r.Address.Type).Distinct().Order())
        {
            Types.Add(type.ToString());
        }

        if (!Types.Contains(TypeFilter))
        {
            TypeFilter = AllTypes;
        }

        Message = string.Empty;
        ApplyFilter();
        RefreshForced();
    }

    /// <summary>Reads the values of the visible rows; the caller holds <c>lock (memory.SyncRoot)</c>.</summary>
    public IReadOnlyList<KeyValuePair<OperandRow, string>>? CaptureValues()
    {
        if (!IsActive)
        {
            return null;
        }

        // [PERFORMANCE]
        // Only the rows left by the filter are read; formatting a few thousand values takes a fraction of a millisecond.
        var rows = Rows;
        var values = new List<KeyValuePair<OperandRow, string>>(rows.Count);
        foreach (var row in rows)
        {
            values.Add(new(row, HmiScreenBuilder.FormatValue(_memory, row.Address)));
        }

        return values;
    }

    /// <summary>Writes the read values to the rows; call outside the memory lock.</summary>
    public static void ApplyValues(IReadOnlyList<KeyValuePair<OperandRow, string>>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (row, value) in values)
        {
            row.Value = value;
        }
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    partial void OnTypeFilterChanged(string value) => ApplyFilter();

    partial void OnUsedOnlyChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private void ClearFilter()
    {
        FilterText = string.Empty;
        TypeFilter = AllTypes;
        UsedOnly = false;
    }

    [RelayCommand]
    private void Toggle(OperandRow? row)
    {
        if (row is null || !row.IsBit)
        {
            return;
        }

        bool value;
        lock (_memory.SyncRoot)
        {
            value = !_memory.GetBit(row.Address);
            if (_inputs.IsHeld(row.Address))
            {
                _inputs.Set(row.Address, value ? 1 : 0);
            }
            else
            {
                _memory.SetBit(row.Address, value);
            }
        }

        row.Message = _force.Snapshot().ContainsKey(row.Address)
            ? AppText.Operand_BitForced
            : string.Empty;
        Message = $"{row.Address} = {(value ? 1 : 0)}";
    }

    [RelayCommand]
    private void Force(OperandRow? row)
    {
        if (row is null || !row.IsBit)
        {
            return;
        }

        bool value;
        lock (_memory.SyncRoot)
        {
            value = _memory.GetBit(row.Address);
        }

        _force.Force(row.Address, value);
        Message = TextFormat.Format(AppText.Operand_Forced, row.Address, value ? 1 : 0);
    }

    [RelayCommand]
    private void Write(OperandRow? row)
    {
        if (row is null || !row.IsWritable)
        {
            return;
        }

        bool written;
        string error;
        lock (_memory.SyncRoot)
        {
            if (_inputs.IsHeld(row.Address))
            {
                written = HmiValueEntry.TryParseInteger(row.Address.Type, row.Input, out var number, out error)
                    && _inputs.Set(row.Address, number);
            }
            else
            {
                written = HmiValueEntry.TryWrite(_memory, row.Address, row.Input, out error);
            }
        }

        row.Message = written ? string.Empty : error;
        if (written)
        {
            Message = $"{row.Address} = {row.Input.Trim()}";
            row.Input = string.Empty;
        }
    }

    private void ApplyFilter()
    {
        var text = FilterText.Trim();
        var hasType = TypeFilter != AllTypes && Enum.TryParse<OperandType>(TypeFilter, out _);
        var type = hasType ? Enum.Parse<OperandType>(TypeFilter) : default;

        // [INTENT AND RATIONALE]
        // A typed address ("MB 10", "mb10") filters by the exact address; other text filters by a fragment of the address
        // or description.
        OperandAddress? exact = OperandAddress.TryParse(text, out var parsed) ? parsed : null;

        var rows = _all.Where(r =>
                (!hasType || r.Address.Type == type)
                && (!UsedOnly || r.Usage != "—")
                && (text.Length == 0
                    || (exact is { } address
                        ? r.Address == address
                        : r.AddressText.Contains(text, StringComparison.OrdinalIgnoreCase)
                          || r.Description.Contains(text, StringComparison.OrdinalIgnoreCase))))
            .ToArray();

        Rows = rows;
        Summary = _all.Length == 0
            ? AppText.Operand_NoOperands
            : string.Format(CultureInfo.CurrentCulture, AppText.Operand_Summary, _all.Length, rows.Length);
    }

    private void RefreshForced()
    {
        var forced = _force.Snapshot();
        foreach (var row in _all)
        {
            row.ForceText = forced.TryGetValue(row.Address, out var value)
                ? TextFormat.Format(AppText.Operand_ForcedState, value ? 1 : 0)
                : string.Empty;
        }
    }
}
