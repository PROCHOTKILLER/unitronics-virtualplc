using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Rung in the ladder view: immutable layout and the last power flow state.</summary>
public sealed partial class LadderRungViewModel : ObservableObject
{
    public LadderRungViewModel(LadderRungLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Layout = layout;
        Header = string.Format(
            CultureInfo.CurrentCulture,
            AppText.Ladder_RungHeader,
            layout.Number,
            layout.IsReturnStrip ? " [RET]" : string.Empty,
            layout.Comment.Length > 0 ? " — " + layout.Comment : string.Empty);
    }

    public LadderRungLayout Layout { get; }

    public string Header { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private LadderRungState? _state;

    /// <summary>Whether the rung is highlighted because the user opened it from the gap list.</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    public string StatusText => State switch
    {
        null => string.Empty,
        { Executed: false } => AppText.Ladder_NotExecuted,
        _ => string.Empty,
    };
}

/// <summary>
/// Ladder tab: subroutine selection and the power flow state of its rungs, refreshed with the UI cycle.
/// </summary>
/// <remarks>
/// [PERFORMANCE]
/// The state is collected only for the selected subroutine and only while the tab is active; a rung gets a new state
/// (and is redrawn) only when the content has changed.
/// </remarks>
public sealed partial class LadderViewModel : ObservableObject
{
    private readonly LadderInterpreter _ladder;
    private readonly PlcMemory _memory;

    public LadderViewModel(LadderInterpreter ladder, PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(memory);
        _ladder = ladder;
        _memory = memory;
    }

    public ObservableCollection<LadderSubroutineLayout> Subroutines { get; } = [];

    public ObservableCollection<LadderRungViewModel> Rungs { get; } = [];

    [ObservableProperty]
    private LadderSubroutineLayout? _selectedSubroutine;

    /// <summary>Whether the tab is visible (bound to <c>TabItem.IsSelected</c>).</summary>
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string _summary = AppText.Ladder_NoProgram;

    /// <summary>Rung selected by <see cref="ShowRung"/>; the window scrolls the view to it.</summary>
    [ObservableProperty]
    private LadderRungViewModel? _highlightedRung;

    /// <summary>Reloads the subroutine list after the LAD program is loaded (or unloaded).</summary>
    public void Reload()
    {
        var layout = _ladder.GetLayout();
        Subroutines.Clear();
        foreach (var subroutine in layout.Subroutines)
        {
            Subroutines.Add(subroutine);
        }

        SelectedSubroutine = layout.Subroutines.FirstOrDefault(s => s.IsEntryPoint)
            ?? (layout.Subroutines.Count > 0 ? layout.Subroutines[0] : null);
        if (SelectedSubroutine is null)
        {
            Rungs.Clear();
            Summary = AppText.Ladder_NoProgram;
        }
    }

    /// <summary>Opens the ladder tab at the given rung and highlights it.</summary>
    /// <param name="subroutineIndex">Position of the subroutine in the project.</param>
    /// <param name="rungNumber">Rung number counted from 1.</param>
    /// <returns>False when the loaded program has no such rung.</returns>
    public bool ShowRung(int subroutineIndex, int rungNumber)
    {
        if (Subroutines.FirstOrDefault(s => s.Index == subroutineIndex) is not { } subroutine)
        {
            return false;
        }

        SelectedSubroutine = subroutine;
        if (Rungs.FirstOrDefault(r => r.Layout.Number == rungNumber) is not { } rung)
        {
            return false;
        }

        ClearHighlight();
        rung.IsHighlighted = true;
        IsActive = true;
        HighlightedRung = rung;
        return true;
    }

    /// <summary>Snapshot of the selected subroutine state; the caller holds <c>lock (memory.SyncRoot)</c>.</summary>
    public LadderSubroutineState? CaptureState() =>
        IsActive && SelectedSubroutine is { } subroutine ? _ladder.CaptureState(_memory, subroutine) : null;

    /// <summary>Applies the snapshot to the rungs (outside the memory lock).</summary>
    public void ApplyState(LadderSubroutineState? state)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // A snapshot of the previously selected subroutine (selection changed between read and apply) is skipped.
        if (state is null || !ReferenceEquals(state.Subroutine, SelectedSubroutine) || state.Rungs.Count != Rungs.Count)
        {
            return;
        }

        for (var i = 0; i < Rungs.Count; i++)
        {
            var rung = Rungs[i];
            if (!state.Rungs[i].ContentEquals(rung.State))
            {
                rung.State = state.Rungs[i];
            }
        }
    }

    // [INTENT AND RATIONALE]
    // Clearing the highlight makes a repeated selection of the same rung scroll the view again.
    private void ClearHighlight()
    {
        if (HighlightedRung is { } previous)
        {
            previous.IsHighlighted = false;
            HighlightedRung = null;
        }
    }

    partial void OnSelectedSubroutineChanged(LadderSubroutineLayout? value)
    {
        ClearHighlight();
        Rungs.Clear();
        if (value is null)
        {
            return;
        }

        foreach (var rung in value.Rungs)
        {
            Rungs.Add(new LadderRungViewModel(rung));
        }

        Summary = string.Format(
            CultureInfo.CurrentCulture,
            AppText.Ladder_Summary,
            value.Name,
            value.Rungs.Count,
            value.Rungs.Sum(r => r.Elements.Count));
    }

    partial void OnIsActiveChanged(bool value)
    {
        if (!value)
        {
            return;
        }

        // [INTENT AND RATIONALE]
        // After returning to the tab the current state is shown at once, without waiting for the next UI tick.
        LadderSubroutineState? state;
        lock (_memory.SyncRoot)
        {
            state = CaptureState();
        }

        ApplyState(state);
    }
}
