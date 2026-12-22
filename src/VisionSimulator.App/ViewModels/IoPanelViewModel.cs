using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisionSimulator.App.Services;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.App.ViewModels;

/// <summary>Stan widocznych wierszy panelu odczytany pod blokadą pamięci.</summary>
public sealed record IoPanelSnapshot(
    IReadOnlyList<KeyValuePair<IoRow, long>> Values,
    IReadOnlyDictionary<OperandAddress, long> Held,
    IReadOnlyDictionary<OperandAddress, bool> Forced);

/// <summary>Panel wejść i wyjść: punkty I/O modułów z ręcznym ustawianiem wejść i wymuszaniem wyjść.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Wejścia trzyma <see cref="VirtualInputs"/>, a wyjścia wymusza <see cref="ForceTable"/>; wiersze pokazują tylko
/// stan odczytany przez <see cref="CaptureValues"/> (pod blokadą pamięci) i <see cref="Apply"/> (poza nią).
/// Kolejność wierszy i rozdzielczość wejść wyznaczają też mapę rejestrów Modbus (<see cref="ModbusIoMap"/>).
/// </remarks>
public sealed partial class IoPanelViewModel : ObservableObject
{
    public const string AllGroups = "Wszystkie";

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
    private string _summary = "Wczytaj projekt, aby zobaczyć wejścia i wyjścia.";

    [ObservableProperty]
    private string _message = string.Empty;

    /// <summary>Zakładka widoczna — tylko wtedy wartości są odczytywane co tick timera UI.</summary>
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

    public ObservableCollection<string> Groups { get; } = [AllGroups];

    /// <summary>Buduje wiersze z konfiguracji sprzętu i operandów projektu; zwalnia wejścia poprzedniego projektu.</summary>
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

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Znaczniki wracają przed subskrypcją zmian, żeby odtworzenie nie zapisywało listy od nowa dla każdego wiersza.
        RestoreNormallyClosed();
        var normallyClosed = CloseNormallyClosedInputs();
        foreach (var row in _all)
        {
            row.PropertyChanged += OnRowPropertyChanged;
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Czyszczenie listy sprawia, że ComboBox zapisuje do filtra null — wybór zapamiętujemy przed przebudową.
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
            messages.Add(string.Create(CultureInfo.CurrentCulture, $"Wejścia NC ustawione na 1: {normallyClosed:N0}."));
        }

        if (skipped.Count > 0)
        {
            messages.Add(string.Create(
                CultureInfo.CurrentCulture, $"Pominięte adresy spoza układu pamięci sterownika: {skipped.Count:N0}."));
        }

        Message = string.Join(" ", messages);
        ApplyFilter();
    }

    /// <summary>Odczytuje stan widocznych wierszy; wywołujący trzyma <c>lock (memory.SyncRoot)</c>.</summary>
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

    /// <summary>Zapisuje odczytany stan w wierszach; wołać poza blokadą pamięci.</summary>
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

            // [INTENCJA I POWÓD DZIAŁANIA]
            // Trzymany rejestr pokazuje ustawioną wartość, a nie chwilowy zapis profilu lub LAD — suwak nie skacze.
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

        Message = $"{row.Address} = {(value ? 1 : 0)} (ustawione ręcznie)";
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
        Message = $"{row.Address}: przytrzymane";
        Refresh();
    }

    [RelayCommand]
    private void ReleasePress(IoRow? row)
    {
        // [OSTRZEŻENIA I KONSEKWENCJE]
        // Bez warunku na wymuszenie: wiersz wymuszony w trakcie trzymania też musi zakończyć impuls.
        if (row is null || !row.IsDigitalInput)
        {
            return;
        }

        lock (_memory.SyncRoot)
        {
            _inputs.EndPulse(row.Address, _engine.State == PlcRunState.Run);
        }

        Message = $"{row.Address}: zwolniony przycisk";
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
            Message = $"{row.Address} = {number.ToString(CultureInfo.InvariantCulture)} (ustawione ręcznie)";
        }
        else
        {
            // [INTENCJA I POWÓD DZIAŁANIA]
            // Licznik zapisujemy jednorazowo: sprzęt i program nadal zmieniają jego rejestr.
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

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Zwolnione wejście przejmuje klient Modbus od razu, także w STOP, gdy nie ma skanu, który by je odświeżył.
        _modbus.Reapply();
        row.Message = string.Empty;
        Message = $"Zwolniono {row.Address}.";
        Refresh();
    }

    [RelayCommand]
    private void ReleaseAll()
    {
        _inputs.ReleaseAll();
        _modbus.Reapply();
        Message = "Zwolniono wszystkie wejścia.";
        Refresh();
    }

    /// <summary>Ustawia 1 na wszystkich wejściach oznaczonych jako NC, np. po „Zwolnij wszystkie wejścia”.</summary>
    [RelayCommand]
    private void SetNormallyClosed()
    {
        var count = CloseNormallyClosedInputs();
        Message = count == 0
            ? "Żadne wejście nie jest oznaczone jako NC. Zaznacz „NC” przy wejściach ze stykiem rozwiernym (np. STOP, termik)."
            : string.Create(CultureInfo.CurrentCulture, $"Wejścia NC ustawione na 1: {count:N0}.");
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

        Message = $"Zwolniono wymuszenie {row.Address}.";
        Refresh();
    }

    private IoRow CreateRow(IoPoint point, string groupTitle, ProjectOperand? operand) =>
        operand is null
            ? new IoRow(point, groupTitle, string.Empty, Unused, "Nieużywany w drabince i na ekranach.", SetHeldValue)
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
            Message = $"{row.Address}: styk NC, w spoczynku 1";
        }
        else
        {
            // [INTENCJA I POWÓD DZIAŁANIA]
            // Samo zwolnienie zostawia ostatnią wartość, więc bez zera wejście nadal wyglądałoby na zwarty styk NC.
            lock (_memory.SyncRoot)
            {
                _inputs.Set(row.Address, 0);
                _inputs.Release(row.Address);
            }

            _modbus.Reapply();
            Message = $"{row.Address}: zwykłe wejście, zwolnione";
        }

        Refresh();
    }

    // [ARCHITEKTURA I ADR]
    // Listę styków NC podaje użytkownik: ani konfiguracja sprzętu, ani drabinka nie mówią, jaki styk podłączono do zacisku.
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

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Numer rejestru wynika z kolejności punktów, a nie z adresu MI, więc panel pokazuje go użytkownikowi —
    // z tej kolumny przepisuje się adresy do konfiguracji klienta.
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
        Message = $"{row.Address} = {value.ToString(CultureInfo.InvariantCulture)} (ustawione ręcznie)";
        Refresh();
    }

    private void ForceOutput(IoRow? row, bool value)
    {
        if (row is null || !row.IsDigitalOutput)
        {
            return;
        }

        _force.Force(row.Address, value);
        Message = $"Wymuszono {row.Address} = {(value ? 1 : 0)}.";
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
        var group = GroupFilter is null or AllGroups ? null : GroupFilter;

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Wpis adresu („I 3”, „mi10”) filtruje po dokładnym adresie; inny tekst — po fragmencie adresu, opisu lub sygnału.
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
            ? "Projekt nie ma wejść ani wyjść w pamięci sterownika."
            : string.Create(
                CultureInfo.CurrentCulture,
                $"Punkty I/O: {_all.Length:N0} | pokazane: {Rows.Count:N0} | ustawione ręcznie: {held.Keys.Count(_addresses.Contains):N0} | wymuszone: {forced.Keys.Count(_addresses.Contains):N0}");
    }
}
