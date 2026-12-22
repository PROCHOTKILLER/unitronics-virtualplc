using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.App.ViewModels;

/// <summary>Szczebel w widoku drabinki: niezmienny układ i ostatni stan zasilenia.</summary>
public sealed partial class LadderRungViewModel : ObservableObject
{
    public LadderRungViewModel(LadderRungLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Layout = layout;
        Header = string.Format(
            CultureInfo.CurrentCulture,
            "Szczebel {0}{1}{2}",
            layout.Number,
            layout.IsReturnStrip ? " [RET]" : string.Empty,
            layout.Comment.Length > 0 ? " — " + layout.Comment : string.Empty);
    }

    public LadderRungLayout Layout { get; }

    public string Header { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private LadderRungState? _state;

    /// <summary>Czy szczebel jest wyróżniony, bo użytkownik przeszedł do niego z listy braków.</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    public string StatusText => State switch
    {
        null => string.Empty,
        { Executed: false } => "nie wykonany w ostatnim skanie",
        _ => string.Empty,
    };
}

/// <summary>
/// Zakładka „Drabinka”: wybór podprogramu i stan zasilenia jego szczebli odświeżany z cyklem UI.
/// </summary>
/// <remarks>
/// [OPTYMALIZACJA WYDAJNOŚCI (PERFORMANCE)]
/// Stan zbierany jest tylko dla wybranego podprogramu i tylko przy aktywnej zakładce; szczebel dostaje nowy stan
/// (i jest przerysowany) wyłącznie, gdy treść się zmieniła.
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

    /// <summary>Czy zakładka jest widoczna (wiązanie z <c>TabItem.IsSelected</c>).</summary>
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string _summary = "Brak wczytanego programu LAD.";

    /// <summary>Szczebel wskazany przez <see cref="ShowRung"/>; okno przewija do niego widok.</summary>
    [ObservableProperty]
    private LadderRungViewModel? _highlightedRung;

    /// <summary>Przeładowuje listę podprogramów po wczytaniu (lub wyładowaniu) programu LAD.</summary>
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
            Summary = "Brak wczytanego programu LAD.";
        }
    }

    /// <summary>Otwiera zakładkę „Drabinka” na podanym szczeblu i wyróżnia go.</summary>
    /// <param name="subroutineIndex">Pozycja podprogramu w projekcie.</param>
    /// <param name="rungNumber">Numer szczebla liczony od 1.</param>
    /// <returns>False, gdy wczytany program nie ma takiego szczebla.</returns>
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

    /// <summary>Migawka stanu wybranego podprogramu; wywołujący trzyma <c>lock (memory.SyncRoot)</c>.</summary>
    public LadderSubroutineState? CaptureState() =>
        IsActive && SelectedSubroutine is { } subroutine ? _ladder.CaptureState(_memory, subroutine) : null;

    /// <summary>Nanosi migawkę na szczeble (poza blokadą pamięci).</summary>
    public void ApplyState(LadderSubroutineState? state)
    {
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Migawka z poprzednio wybranego podprogramu (zmiana wyboru między odczytem a zastosowaniem) jest pomijana.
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

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Wyzerowanie wskazania sprawia, że ponowne wybranie tego samego szczebla też przewinie widok.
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
            "{0}: szczeble {1:N0}, elementy {2:N0}. Zielony = zasilony, szary = bez zasilenia; wartości operandów na niebiesko.",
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

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Po powrocie na zakładkę od razu pokazujemy bieżący stan zamiast czekać na kolejny takt UI.
        LadderSubroutineState? state;
        lock (_memory.SyncRoot)
        {
            state = CaptureState();
        }

        ApplyState(state);
    }
}
