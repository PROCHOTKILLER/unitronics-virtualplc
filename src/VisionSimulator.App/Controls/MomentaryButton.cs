using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VisionSimulator.App.Controls;

/// <summary>Przycisk chwilowy: osobne polecenie przy naciśnięciu i przy zwolnieniu.</summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Zwolnienie dostaje parametr zapamiętany przy naciśnięciu i wykonuje się najwyżej raz. Usunięcie przycisku
/// z drzewa (wiersz wirtualizowany, zmiana zakładki) też zwalnia, żeby wejście nie zostało naciśnięte.
/// </remarks>
public sealed class MomentaryButton : Button
{
    public static readonly DependencyProperty PressCommandProperty =
        DependencyProperty.Register(nameof(PressCommand), typeof(ICommand), typeof(MomentaryButton), new PropertyMetadata(null));

    public static readonly DependencyProperty ReleaseCommandProperty =
        DependencyProperty.Register(nameof(ReleaseCommand), typeof(ICommand), typeof(MomentaryButton), new PropertyMetadata(null));

    private object? _heldParameter;
    private ICommand? _heldRelease;
    private bool _isHolding;

    public MomentaryButton()
    {
        // [INTENCJA I POWÓD DZIAŁANIA]
        // Klasa pochodna nie dostaje sama stylu niejawnego dla Button, więc wskazujemy go jawnie.
        SetResourceReference(StyleProperty, typeof(Button));
        Unloaded += (_, _) => ReleaseHeld();
    }

    public ICommand? PressCommand
    {
        get => (ICommand?)GetValue(PressCommandProperty);
        set => SetValue(PressCommandProperty, value);
    }

    public ICommand? ReleaseCommand
    {
        get => (ICommand?)GetValue(ReleaseCommandProperty);
        set => SetValue(ReleaseCommandProperty, value);
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);

        if ((bool)e.NewValue)
        {
            Hold();
        }
        else
        {
            ReleaseHeld();
        }
    }

    private void Hold()
    {
        var parameter = CommandParameter;
        if (_isHolding || PressCommand is not { } press || !press.CanExecute(parameter))
        {
            return;
        }

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Po usunięciu z drzewa bindowanie do okna może już dawać null, więc polecenie zwolnienia bierzemy teraz.
        _heldRelease = ReleaseCommand;
        _heldParameter = parameter;
        _isHolding = true;
        press.Execute(parameter);
    }

    private void ReleaseHeld()
    {
        if (!_isHolding)
        {
            return;
        }

        var parameter = _heldParameter;
        var release = _heldRelease;
        _heldParameter = null;
        _heldRelease = null;
        _isHolding = false;
        if (release is not null && release.CanExecute(parameter))
        {
            release.Execute(parameter);
        }
    }
}
