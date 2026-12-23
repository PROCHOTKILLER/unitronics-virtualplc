using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VisionSimulator.App.Controls;

/// <summary>Momentary button: separate commands on press and on release.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The release command gets the parameter remembered at press time and runs at most once. Removing the button from the
/// tree (virtualized row, tab change) also releases it, so that the input does not stay pressed.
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
        // [INTENT AND RATIONALE]
        // A derived class does not get the implicit Button style by itself, so it is referenced explicitly.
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

        // [ERROR HANDLING AND EDGE CASES]
        // After removal from the tree the binding to the window may already give null, so the release command is taken now.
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
