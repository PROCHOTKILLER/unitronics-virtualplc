using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisionSimulator.App.Services;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Entry of the project HMI display list; <c>Number</c> is the number visible in SI 252.</summary>
public sealed record DisplayChoice(int Id, int Number, string Name)
{
    public string Label => Name.Length == 0 ? TextFormat.Format(AppText.Hmi_DisplayNumber, Number) : $"{Number}: {Name}";
}

/// <summary>HMI panel: display list, current display snapshot, touch, value entry and touch diagnostics.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// <see cref="CaptureScreen"/> builds the snapshot under the memory lock (called by <see cref="MainViewModel"/>),
/// and <see cref="ApplyScreen"/> publishes it to the interface outside of the lock.
/// </remarks>
public sealed partial class HmiPanelViewModel : ObservableObject
{
    // [INTENT AND RATIONALE]
    // A mouse click often lasts less than a few scan cycles; the touch bit is held at least this long, so that the
    // ladder (P contact, SET, jump to a display) certainly sees it.
    private static readonly TimeSpan MinimumTouchHold = TimeSpan.FromMilliseconds(150);

    private readonly PlcMemory _memory;
    private readonly HmiState _hmi;
    private readonly HmiJumpStep _jumps;
    private readonly HmiAsciiRefreshStep _asciiRefresh;
    private readonly TrendRecorder _trends;
    private readonly LadderInterpreter _ladder;
    private readonly IValueEntryDialog _valueEntry;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<OperandAddress, (long Stamp, int Generation)> _touches = [];
    private Dictionary<int, HmiDisplay> _displaysById = [];
    private HmiPalette _palette = HmiPalette.Direct;
    private HmiScreenSize _screenSize = HmiScreenSize.Default;
    private IReadOnlyDictionary<int, HmiFont>? _fonts;
    private bool _isSyncingSelection;

    [ObservableProperty]
    private DisplayChoice? _selectedDisplay;

    [ObservableProperty]
    private HmiScreen? _screen;

    [ObservableProperty]
    private bool _hasDisplays;

    [ObservableProperty]
    private bool _isPlcStopped = true;

    /// <summary>Controller power is off: the display is dark and does not react to touch.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPowerOn))]
    private bool _isPowerOff;

    [ObservableProperty]
    private string _touchStatus = AppText.Hmi_TouchPrompt;

    [ObservableProperty]
    private string _jumpSummary = string.Empty;

    public HmiPanelViewModel(
        PlcMemory memory,
        HmiState hmi,
        HmiJumpStep jumps,
        HmiAsciiRefreshStep asciiRefresh,
        TrendRecorder trends,
        LadderInterpreter ladder,
        IValueEntryDialog valueEntry)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(hmi);
        ArgumentNullException.ThrowIfNull(jumps);
        ArgumentNullException.ThrowIfNull(asciiRefresh);
        ArgumentNullException.ThrowIfNull(trends);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(valueEntry);
        _memory = memory;
        _hmi = hmi;
        _jumps = jumps;
        _asciiRefresh = asciiRefresh;
        _trends = trends;
        _ladder = ladder;
        _valueEntry = valueEntry;
        _dispatcher = Dispatcher.CurrentDispatcher;

        // [WARNINGS AND CONSEQUENCES]
        // DisplayChanged comes from the scan thread: the handler only passes the work to the UI thread and does not block.
        _hmi.DisplayChanged += OnDisplayChanged;
    }

    public ObservableCollection<DisplayChoice> Displays { get; } = [];

    /// <summary>Replaces the display list and jump table after a project is loaded and selects an existing display.</summary>
    public void SetProject(VisiLogicProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var byId = new Dictionary<int, HmiDisplay>();
        foreach (var display in project.Displays)
        {
            byId.TryAdd(display.Id, display);
        }

        _displaysById = byId;
        _palette = HmiPalette.Parse(project.HmiPalette.Span);
        _screenSize = HmiScreenSize.Resolve(project.ControllerModel, project.Displays);
        _fonts = project.HmiFonts;
        _hmi.LoadDisplays(project.Displays);
        _jumps.Load(project.Displays);
        _asciiRefresh.Load(project.Displays);
        _trends.Load(project.HmiTrends);
        JumpSummary = _jumps.JumpCount == 0
            ? AppText.Hmi_JumpsNone
            : string.Format(CultureInfo.CurrentCulture, AppText.Hmi_JumpsCount, _jumps.JumpCount);

        _isSyncingSelection = true;
        try
        {
            Displays.Clear();
            foreach (var display in byId.Values.OrderBy(d => d.Id))
            {
                Displays.Add(new DisplayChoice(display.Id, display.Number, display.Name ?? string.Empty));
            }

            HasDisplays = Displays.Count > 0;
        }
        finally
        {
            _isSyncingSelection = false;
        }

        if (Displays.Count > 0 && !byId.ContainsKey(_hmi.CurrentDisplayId))
        {
            _hmi.ShowDisplay(Displays[0].Id);
        }

        SyncSelection();
    }

    /// <summary>Builds the snapshot of the current display; the caller holds <c>lock (memory.SyncRoot)</c>.</summary>
    public HmiScreen? CaptureScreen() =>
        IsPowerOn && _displaysById.TryGetValue(_hmi.CurrentDisplayId, out var display)
            ? HmiScreenBuilder.Build(display, _memory, _palette, _screenSize, _fonts, _trends)
            : null;

    /// <summary>Publishes the snapshot to the interface; skips the write when the content has not changed.</summary>
    public void ApplyScreen(HmiScreen? screen)
    {
        if (Screen is { } current && screen is not null
            && current.DisplayId == screen.DisplayId
            && current.Size == screen.Size
            && current.Name == screen.Name
            && current.BackgroundArgb == screen.BackgroundArgb
            && current.Items.SequenceEqual(screen.Items))
        {
            return;
        }

        Screen = screen;
    }

    partial void OnSelectedDisplayChanged(DisplayChoice? value)
    {
        if (!_isSyncingSelection && value is not null)
        {
            _hmi.ShowDisplay(value.Id);
        }
    }

    [RelayCommand]
    private void Press(HmiRenderItem? item)
    {
        if (item?.TouchAddress is not { } address)
        {
            return;
        }

        var generation = _touches.TryGetValue(address, out var previous) ? previous.Generation + 1 : 1;
        _touches[address] = (Stopwatch.GetTimestamp(), generation);

        bool written;
        lock (_memory.SyncRoot)
        {
            written = HmiTouch.Press(_memory, address, pressed: true);
        }

        TouchStatus = written
            ? TextFormat.Format(AppText.Hmi_TouchSet, item.ElementId, address, DescribeLadderUsage(address), StopHint())
            : TextFormat.Format(AppText.Hmi_TouchOutsideMemory, item.ElementId, address);
    }

    // [INTENT AND RATIONALE]
    // Navigation diagnostics: a button changes the display only when the ladder (or the jump table) reads its bit.
    // No use in LAD shows that the button action is stored in project data that the simulator does not read.
    private string DescribeLadderUsage(OperandAddress address)
    {
        var layout = _ladder.GetLayout();
        if (layout.Subroutines.Count == 0)
        {
            return AppText.Hmi_LadderNotLoaded;
        }

        var usages = layout.FindUsages(address);
        if (usages.Count == 0)
        {
            return AppText.Hmi_BitNotInLadder;
        }

        const int Shown = 3;
        var text = string.Join("; ", usages.Take(Shown));
        return usages.Count > Shown
            ? string.Format(CultureInfo.CurrentCulture, AppText.Hmi_InLadderMore, text, usages.Count - Shown)
            : TextFormat.Format(AppText.Hmi_InLadder, text);
    }

    [RelayCommand]
    private void Release(HmiRenderItem? item)
    {
        if (item?.TouchAddress is not { } address || !_touches.TryGetValue(address, out var touch))
        {
            return;
        }

        var remaining = MinimumTouchHold - Stopwatch.GetElapsedTime(touch.Stamp);
        if (remaining <= TimeSpan.Zero)
        {
            ReleaseBit(address, touch.Generation);
        }
        else
        {
            _ = ReleaseLaterAsync(address, touch.Generation, remaining);
        }
    }

    [RelayCommand]
    private void Probe(HmiRenderItem? item)
    {
        if (item is null)
        {
            return;
        }

        // [INTENT AND RATIONALE]
        // Diagnostics: the clicked element has no touch operand, because the project did not assign a bit to it
        // (HMI_Elements / HMI_Operands), so the simulator has nothing to set. Usually the button action is then stored
        // in data that the simulator does not read.
        TouchStatus = item.Kind == HmiElementKind.TouchButton
            ? TextFormat.Format(AppText.Hmi_ButtonWithoutOperand, item.ElementId, item.Text)
            : TextFormat.Format(AppText.Hmi_NotTouchable, item.ElementId, item.Kind);
    }

    [RelayCommand]
    private void Edit(HmiRenderItem? item)
    {
        if (item?.AsciiVector is { } vector)
        {
            EditText(item, vector);
            return;
        }

        if (item?.EditAddress is not { } address)
        {
            return;
        }

        if (item.Trend is { } trend)
        {
            SelectNextCurve(address, trend.CurveCount);
            return;
        }

        string? error = null;
        while (true)
        {
            string current;
            lock (_memory.SyncRoot)
            {
                current = HmiScreenBuilder.FormatValue(_memory, address, item.EditDecimals);
            }

            var text = _valueEntry.Ask(TextFormat.Format(AppText.Hmi_ValueEntryTitle, address, item.ElementId), current, error);
            if (text is null)
            {
                return;
            }

            bool written;
            lock (_memory.SyncRoot)
            {
                written = HmiValueEntry.TryWrite(_memory, address, text, out error, item.EditDecimals, item.EditLimits);
            }

            if (written)
            {
                TouchStatus = TextFormat.Format(AppText.Hmi_ValueEntered, address, text.Trim(), StopHint());
                return;
            }
        }
    }

    private void EditText(HmiRenderItem item, HmiAsciiSettings vector)
    {
        string? error = null;
        while (true)
        {
            string current;
            lock (_memory.SyncRoot)
            {
                current = HmiAsciiText.Read(_memory, vector) ?? string.Empty;
            }

            var title = string.Format(CultureInfo.CurrentCulture, AppText.Hmi_TextEntryTitle, vector.Length, item.ElementId);
            var text = _valueEntry.Ask(title, current, error, isText: true);
            if (text is null)
            {
                return;
            }

            bool written;
            lock (_memory.SyncRoot)
            {
                written = HmiAsciiText.TryWrite(_memory, vector, text, out error);
            }

            if (written)
            {
                TouchStatus = TextFormat.Format(AppText.Hmi_TextEntered, item.ElementId, text, StopHint());
                return;
            }
        }
    }

    private void SelectNextCurve(OperandAddress address, int curveCount)
    {
        bool written;
        lock (_memory.SyncRoot)
        {
            written = HmiTouch.NextCurve(_memory, address, curveCount);
        }

        TouchStatus = written
            ? TextFormat.Format(AppText.Hmi_TrendNextCurve, address, StopHint())
            : TextFormat.Format(AppText.Hmi_TrendCannotSwitch, address);
    }

    /// <summary>Updates the controller state shown in the panel (called on the UI thread after reading the engine).</summary>
    public void ApplyRunState(bool isRunning) => IsPlcStopped = !isRunning && IsPowerOn;

    public bool IsPowerOn => !IsPowerOff;

    /// <summary>Switches the panel off together with the controller and releases the held touch bits.</summary>
    public void PowerOff()
    {
        IsPowerOff = true;
        foreach (var (address, touch) in _touches.ToList())
        {
            ReleaseBit(address, touch.Generation);
        }

        TouchStatus = AppText.Hmi_TouchPowerOff;
    }

    /// <summary>Switches the panel on at the start display (the first one in the project).</summary>
    public void PowerOn()
    {
        IsPowerOff = false;
        TouchStatus = AppText.Hmi_TouchPrompt;
        ShowStartDisplay();
    }

    /// <summary>Switches to the start display (the first one in the project), if the project has displays.</summary>
    public void ShowStartDisplay()
    {
        if (Displays.Count > 0)
        {
            _hmi.ShowDisplay(Displays[0].Id);
        }
    }

    private string StopHint() => IsPlcStopped ? AppText.Hmi_StopSuffix : string.Empty;

    private async Task ReleaseLaterAsync(OperandAddress address, int generation, TimeSpan delay)
    {
        await Task.Delay(delay);
        ReleaseBit(address, generation);
    }

    private void ReleaseBit(OperandAddress address, int generation)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // A new press during a delayed release increases the generation; the old release is then skipped.
        if (!_touches.TryGetValue(address, out var touch) || touch.Generation != generation)
        {
            return;
        }

        _touches.Remove(address);
        lock (_memory.SyncRoot)
        {
            HmiTouch.Press(_memory, address, pressed: false);
        }
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => _dispatcher.InvokeAsync(SyncSelection);

    private void SyncSelection()
    {
        var id = _hmi.CurrentDisplayId;
        var match = Displays.FirstOrDefault(d => d.Id == id);

        _isSyncingSelection = true;
        try
        {
            SelectedDisplay = match;
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }
}
