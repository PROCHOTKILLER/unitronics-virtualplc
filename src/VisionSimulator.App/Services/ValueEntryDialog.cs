using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.Services;

/// <summary>Window for entering the value of an HMI variable.</summary>
public interface IValueEntryDialog
{
    /// <summary>Shows the modal window; returns the entered text, or null when cancelled.</summary>
    /// <param name="title">Description of the variable being written.</param>
    /// <param name="currentValue">Initial value of the field.</param>
    /// <param name="errorMessage">Reason why the previous entry was rejected.</param>
    /// <param name="isText">Text entry: without the numeric keypad.</param>
    string? Ask(string title, string currentValue, string? errorMessage = null, bool isText = false);
}

/// <summary>Simple modal window with a text field and a numeric keypad (like the controller's on-screen keypad).</summary>
public sealed class ValueEntryDialog : IValueEntryDialog
{
    public string? Ask(string title, string currentValue, string? errorMessage = null, bool isText = false)
    {
        var input = new TextBox
        {
            Text = currentValue,
            FontSize = 18,
            MinWidth = 236,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalContentAlignment = isText ? HorizontalAlignment.Left : HorizontalAlignment.Right,
        };

        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        if (!string.IsNullOrEmpty(errorMessage))
        {
            panel.Children.Add(new TextBlock { Text = errorMessage,Foreground = System.Windows.Media.Brushes.Firebrick, Margin = new Thickness(0, 0, 0, 6) });
        }

        panel.Children.Add(input);

        var window = new Window
        {
            Title = AppText.Entry_WindowTitle,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = Application.Current?.MainWindow,
            Content = panel,
        };

        // [INTENT AND RATIONALE]
        // Keypad layout as on the controller panel; the physical keyboard works in parallel (Enter = OK, Esc = cancel).
        // Text is typed on the physical keyboard, so only the editing buttons remain.
        string[] keys = isText
            ? ["CLR", "←", "ESC", "OK"]
            : ["7", "8", "9", "CLR", "4", "5", "6", "←", "1", "2", "3", "ESC", "+/-", "0", ".", "OK"];
        var grid = new UniformGrid { Columns = 4 };
        foreach (var key in keys)
        {
            var button = new Button { Content = key, Width = 56, Height = 40, Margin = new Thickness(2), FontSize = 14 };
            button.Click += (_, _) => OnKey(window, input, key);
            grid.Children.Add(button);
        }

        panel.Children.Add(grid);
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                window.DialogResult = true;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                window.DialogResult = false;
                e.Handled = true;
            }
        };
        window.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        return window.ShowDialog() == true ? input.Text : null;
    }

    private static void OnKey(Window window, TextBox input, string key)
    {
        switch (key)
        {
            case "OK":
                window.DialogResult = true;
                return;
            case "ESC":
                window.DialogResult = false;
                return;
            case "CLR":
                input.Text = string.Empty;
                break;
            case "←":
                if (input.Text.Length > 0)
                {
                    input.Text = input.Text[..^1];
                }

                break;
            case "+/-":
                input.Text = input.Text.StartsWith('-') ? input.Text[1..] : "-" + input.Text;
                break;
            default:
                input.Text += key;
                break;
        }

        input.Focus();
        input.CaretIndex = input.Text.Length;
    }
}
