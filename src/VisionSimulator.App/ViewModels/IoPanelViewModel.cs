using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisionSimulator.App.Services;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>State of the visible panel rows, read under the memory lock.</summary>
public sealed record IoPanelSnapshot(
    IReadOnlyList<KeyValuePair<IoRow, long>> Values,
    IReadOnlyDictionary<OperandAddress, long> Held,
    IReadOnlyDictionary<OperandAddress, bool> Forced);

/// <summary>Input and output panel: module I/O points with manual setting of inputs and forcing of outputs.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// <see cref="VirtualInputs"/> holds the inputs and <see cref="ForceTable"/> forces the outputs; the rows only show
/// the state read by <see cref="CaptureValues"/> (under the memory lock) and <see cref="Apply"/> (outside of it).
/// The row order and the input resolution also define the Modbus register map (<see cref="ModbusIoMap"/>).
/// </remarks>
public sealed partial class IoPanelViewModel : ObservableObject
{
    private const string Unused = "—";

    private readonly PlcEngine _engine;
    private readonly PlcMemory _memory;
    private readonly VirtualInputs _inputs;
    private readonly ForceTable _force;
    private readonly ModbusInputs _modbus;
    private readonly RetainedMemoryService _retainedMemory;
    private IoRow[] _all = [];
    private HashSet<OperandAddress> _addresses = [];

    [ObservableProperty]
    private IReadOnlyList<IoRow> _rows = [];

    [ObservableProperty]
    private string? _groupFilter = AllGroups;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _usedOnly;

    [ObservableProperty]
    private string _summary = AppText.Io_NoProject;

    [ObservableProperty]
    private string _message = string.Empty;

    /// <summary>The tab is visible; only then the values are read on every tick of the UI timer.</summary>
    [ObservableProperty]
    private bool _isActive;

    public IoPanelViewModel(
        PlcEngine engine,
        VirtualInputs inputs,
        ForceTable force,
        ModbusInputs modbus,
        RetainedMemoryService retainedMemory)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(force);
        ArgumentNullException.ThrowIfNull(modbus);
        ArgumentNullException.ThrowIfNull(retainedMemory);
        _retainedMemory = retainedMemory;
        _engine = engine;
        _memory = engine.Memory;
        _inputs = inputs;
        _force = force;
        _modbus = modbus;
    }

    /// <summary>The module filter entry that shows every module.</summary>
    public static string AllGroups => AppText.Common_All;

    public ObservableCollection<string> Groups { get; } = [AllGroups];

    /// <summary>Builds the rows from the hardware configuration and project operands; releases the previous inputs.</summary>
    public void SetProject(VisiLogicProject project, LadderLayout layout)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(layout);

        _inputs.ReleaseAll();

        IReadOnlyList<ProjectOperand> operands;
        lock (_memory.SyncRoot)
        {
            operands = ProjectOperandCatalog.Build(project, layout, _memory);
        }

        var byAddress = operands.ToDictionary(o => o.Address);
        var rows = new List<IoRow>();
        var skipped = new HashSet<OperandAddress>();
        foreach (var group in IoCatalog.Build(project, operands.Select(o => o.Address)))
        {
            foreach (var point in group.Points)
            {
                if (!_memory.Contains(point.Address))
                {
                    skipped.Add(point.Address);
                    continue;
                }

                rows.Add(CreateRow(point, group.Title, byAddress.GetValueOrDefault(point.Address)));
            }
        }

        _all = rows.ToArray();
        _addresses = _all.Select(r => r.Address).ToHashSet();
        UpdateModbusMap();

        // [INTENT AND RATIONALE]
        // The marks are restored before subscribing to changes, so that restoring does not save the list again per row.
        RestoreNormallyClosed();
        var normallyClosed = CloseNormallyClosedInputs();
        foreach (var row in _all)
        {
            row.PropertyChanged += OnRowPropertyChanged;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // Clearing the list makes the ComboBox write null to the filter, so the selection is remembered before the rebuild.
        var selected = GroupFilter;
        Groups.Clear();
        Groups.Add(AllGroups);
        foreach (var title in _all.Select(r => r.GroupTitle).Distinct())
        {
            Groups.Add(title);
        }

        GroupFilter = selected is not null && Groups.Contains(selected) ? selected : AllGroups;

        var messages = new List<string>();
        if (normallyClosed > 0)
        {
            messages.Add(string.Format(CultureInfo.CurrentCulture, AppText.Io_NormallyClosedSet, normallyClosed));
        }

        if (skipped.Count > 0)
        {
            messages.Add(string.Format(CultureInfo.CurrentCulture, AppText.Io_SkippedAddresses, skipped.Count));
        }

        Message = string.Join(" ", messages);
        ApplyFilter();
    }

    /// <summary>Reads the state of the visible rows; the caller holds <c>lock (memory.SyncRoot)</c>.</summary>
    public IoPanelSnapshot? CaptureValues()
    {
        if (!IsActive)
        {
            return null;
        }

        var rows = Rows;
        var values = new List<KeyValuePair<IoRow, long>>(rows.Count);
        foreach (var row in rows)
        {
            var value = row.IsBit ? (_memory.GetBit(row.Address) ? 1 : 0) : _memory.GetNumber(row.Address);
            values.Add(new(row, value));
        }

        return new IoPanelSnapshot(values, _inputs.Snapshot(), _force.Snapshot());
    }

    /// <summary>Writes the read state to the rows; call outside the memory lock.</summary>
    public void Apply(IoPanelSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        foreach (var (row, memoryValue) in snapshot.Values)
        {
            var isHeld = snapshot.Held.TryGetValue(row.Address, out var held);
            bool? forced = snapshot.Forced.TryGetValue(row.Address, out var forcedValue) ? forcedValue : null;

            // [INTENT AND RATIONALE]
            // A held register shows the set value, not a momentary write of the profile or LAD, so the slider does not jump.
            row.Apply(isHeld && !row.IsBit ? held : memoryValue, isHeld, forced);
        }

        UpdateSummary(snapshot.Held, snapshot.Forced);
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    partial void OnGroupFilterChanged(string? value) => ApplyFilter();

    partial void OnUsedOnlyChanged(bool value) => ApplyFilter();

    partial void OnIsActiveChanged(bool value) => Refresh();

    [RelayCommand]
    private void ClearFilter()
    {
        FilterText = string.Empty;
        GroupFilter = AllGroups;
        UsedOnly = false;
    }

    [RelayCommand]
    private void Toggle(IoRow? row)
    {
        if (row is null || !row.IsDigitalInput || row.IsForced)
        {
            return;
        }

        bool value;
        lock (_memory.SyncRoot)
        {
            value = !_memory.GetBit(row.Address);
            _inputs.Set(row.Address, value ? 1 : 0);
        }

        Message = TextFormat.Format(AppText.Io_SetManually, row.Address, value ? 1 : 0);
        Refresh();
    }

    [RelayCommand]
    private void Press(IoRow? row)
    {
        if (row is null || !row.IsDigitalInput || row.IsForced)
        {
            return;
        }

        _inputs.BeginPulse(row.Address);
        Message = TextFormat.Format(AppText.Io_Held, row.Address);
        Refresh();
    }

    [RelayCommand]
    private void ReleasePress(IoRow? row)
    {
        // [WARNINGS AND CONSEQUENCES]
        // No condition on forcing: a row forced while it was held must also end the pulse.
        if (row is null || !row.IsDigitalInput)
        {
            return;
        }

        lock (_memory.SyncRoot)
        {
            _inputs.EndPulse(row.Address, _engine.State == PlcRunState.Run);
        }

        Message = TextFormat.Format(AppText.Io_ButtonReleased, row.Address);
        Refresh();
    }

    [RelayCommand]
    private void WriteValue(IoRow? row)
    {
        if (row is null || !row.IsWritableRegister)
        {
            return;
        }

        if (!HmiValueEntry.TryParseInteger(row.Address.Type, row.Input, out var number, out var error))
        {
            row.Message = error;
            return;
        }

        if (row.IsHoldableRegister)
        {
            _inputs.Set(row.Address, number);
            Message = TextFormat.Format(AppText.Io_SetManually, row.Address, number.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            // [INTENT AND RATIONALE]
            // A counter is written once: the hardware and the program keep changing its register.
            lock (_memory.SyncRoot)
            {
                _memory.SetNumber(row.Address, number);
            }

            Message = $"{row.Address} = {number.ToString(CultureInfo.InvariantCulture)}";
        }

        row.Input = string.Empty;
        row.Message = string.Empty;
        Refresh();
    }

    [RelayCommand]
    private void Release(IoRow? row)
    {
        if (row is null || !_inputs.Release(row.Address))
        {
            return;
        }

        // [INTENT AND RATIONALE]
        // The Modbus client takes over a released input at once, also in STOP, when no scan would refresh it.
        _modbus.Reapply();
        row.Message = string.Empty;
        Message = TextFormat.Format(AppText.Common_Released, row.Address);
        Refresh();
    }

    [RelayCommand]
    private void ReleaseAll()
    {
        _inputs.ReleaseAll();
        _modbus.Reapply();
        Message = AppText.Io_AllReleased;
        Refresh();
    }

    /// <summary>Sets 1 on all inputs marked as NC, for example after all inputs have been released.</summary>
    [RelayCommand]
    private void SetNormallyClosed()
    {
        var count = CloseNormallyClosedInputs();
        Message = count == 0
            ? AppText.Io_NoNormallyClosed
            : string.Format(CultureInfo.CurrentCulture, AppText.Io_NormallyClosedSet, count);
        Refresh();
    }

    [RelayCommand]
    private void ForceOn(IoRow? row) => ForceOutput(row, true);

    [RelayCommand]
    private void ForceOff(IoRow? row) => ForceOutput(row, false);

    [RelayCommand]
    private void ReleaseForce(IoRow? row)
    {
        if (row is null || !row.IsBit || !_force.Release(row.Address))
        {
            return;
        }

        Message = TextFormat.Format(AppText.Io_ForceReleased, row.Address);
        Refresh();
    }

    private IoRow CreateRow(IoPoint point, string groupTitle, ProjectOperand? operand) =>
        operand is null
            ? new IoRow(point, groupTitle, string.Empty, Unused, AppText.Io_Unused, SetHeldValue)
            : new IoRow(
                point,
                groupTitle,
                operand.Description,
                ProjectOperandCatalog.FormatUsage(operand),
                ProjectOperandCatalog.FormatUsageDetails(operand),
                SetHeldValue);

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IoRow.Resolution))
        {
            UpdateModbusMap();
        }
        else if (e.PropertyName == nameof(IoRow.IsNormallyClosed) && sender is IoRow row)
        {
            ChangeNormallyClosed(row);
        }
    }

    private void ChangeNormallyClosed(IoRow row)
    {
        _retainedMemory.NcInputs = NormallyClosedRows().Select(r => r.Address.Index).Order().ToArray();
        if (row.IsNormallyClosed)
        {
            _inputs.Set(row.Address, 1);
            Message = TextFormat.Format(AppText.Io_MarkedNormallyClosed, row.Address);
        }
        else
        {
            // [INTENT AND RATIONALE]
            // A release alone keeps the last value, so without the zero the input would still look like a closed NC contact.
            lock (_memory.SyncRoot)
            {
                _inputs.Set(row.Address, 0);
                _inputs.Release(row.Address);
            }

            _modbus.Reapply();
            Message = TextFormat.Format(AppText.Io_BackToNormal, row.Address);
        }

        Refresh();
    }

    // [ARCHITECTURE AND ADR]
    // The user gives the list of NC contacts: neither the hardware configuration nor the ladder says which contact is
    // wired to a terminal.
    private void RestoreNormallyClosed()
    {
        var saved = _retainedMemory.NcInputs.ToHashSet();
        foreach (var row in _all)
        {
            row.IsNormallyClosed = row.IsDigitalInput && saved.Contains(row.Address.Index);
        }
    }

    private IEnumerable<IoRow> NormallyClosedRows() => _all.Where(r => r.IsNormallyClosed);

    private int CloseNormallyClosedInputs()
    {
        var count = 0;
        lock (_memory.SyncRoot)
        {
            foreach (var row in NormallyClosedRows())
            {
                _inputs.Set(row.Address, 1);
                count++;
            }
        }

        return count;
    }

    // [INTENT AND RATIONALE]
    // The register number follows from the order of the points, not from the MI address, so the panel shows it to the
    // user; the addresses are copied from this column into the client configuration.
    private void UpdateModbusMap()
    {
        var map = ModbusIoMap.Build(_all.Select(r => (r.Point, r.Scale)));
        _modbus.SetMap(map);

        var registers = new Dictionary<OperandAddress, string>();
        AddRegisters(map.Inputs, "Holding Reg");
        AddRegisters(map.Outputs, "Input Reg");
        foreach (var row in _all)
        {
            row.ModbusText = row.Address.Type switch
            {
                OperandType.I => string.Create(CultureInfo.InvariantCulture, $"Coil {row.Address.Index}"),
                OperandType.O => string.Create(CultureInfo.InvariantCulture, $"Input {row.Address.Index}"),
                _ => registers.GetValueOrDefault(row.Address, Unused),
            };
        }

        void AddRegisters(IReadOnlyList<ModbusRegister> source, string name)
        {
            for (var i = 0; i < Math.Min(source.Count, ModbusInputs.RegisterCount); i++)
            {
                registers[source[i].Address] = string.Create(CultureInfo.InvariantCulture, $"{name} {i}");
            }
        }
    }

    private void SetHeldValue(IoRow row, long value)
    {
        _inputs.Set(row.Address, value);
        Message = TextFormat.Format(AppText.Io_SetManually, row.Address, value.ToString(CultureInfo.InvariantCulture));
        Refresh();
    }

    private void ForceOutput(IoRow? row, bool value)
    {
        if (row is null || !row.IsDigitalOutput)
        {
            return;
        }

        _force.Force(row.Address, value);
        Message = TextFormat.Format(AppText.Common_Forced, row.Address, value ? 1 : 0);
        Refresh();
    }

    private void Refresh()
    {
        IoPanelSnapshot? snapshot;
        lock (_memory.SyncRoot)
        {
            snapshot = CaptureValues();
        }

        Apply(snapshot);
    }

    private void ApplyFilter()
    {
        var text = FilterText.Trim();
        var group = GroupFilter is null || GroupFilter == AllGroups ? null : GroupFilter;

        // [INTENT AND RATIONALE]
        // A typed address ("I 3", "mi10") filters by the exact address; other text filters by a fragment of the address,
        // description or signal.
        OperandAddress? exact = OperandAddress.TryParse(text, out var parsed) ? parsed : null;

        var rows = _all.Where(r =>
                (group is null || r.GroupTitle == group)
                && (!UsedOnly || r.Usage != Unused)
                && (text.Length == 0
                    || (exact is { } address
                        ? r.Address == address
                        : r.AddressText.Contains(text, StringComparison.OrdinalIgnoreCase)
                          || r.Description.Contains(text, StringComparison.OrdinalIgnoreCase)
                          || r.SignalText.Contains(text, StringComparison.OrdinalIgnoreCase))))
            .ToArray();

        Rows = rows;
        UpdateSummary(_inputs.Snapshot(), _force.Snapshot());
        Refresh();
    }

    private void UpdateSummary(IReadOnlyDictionary<OperandAddress, long> held, IReadOnlyDictionary<OperandAddress, bool> forced)
    {
        Summary = _all.Length == 0
            ? AppText.Io_NoPoints
            : string.Format(
                CultureInfo.CurrentCulture,
                AppText.Io_Summary,
                _all.Length,
                Rows.Count,
                held.Keys.Count(_addresses.Contains),
                forced.Keys.Count(_addresses.Contains));
    }
}
