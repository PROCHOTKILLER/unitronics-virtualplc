using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VisionSimulator.App.ViewModels;

namespace VisionSimulator.App;

public partial class MainWindow : Window
{
    private readonly LadderViewModel _ladder;

    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        _ladder = viewModel.LadderView;
        _ladder.PropertyChanged += OnLadderPropertyChanged;
    }

    private void OnLadderPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LadderViewModel.HighlightedRung) && _ladder.HighlightedRung is { } rung)
        {
            // [INTENCJA I POWÓD DZIAŁANIA]
            // Zakładka i lista szczebli powstają dopiero po wybraniu zakładki, więc przewijanie czeka na koniec układu okna.
            Dispatcher.InvokeAsync(() => ScrollToRung(rung), DispatcherPriority.ContextIdle);
        }
    }

    private void ScrollToRung(LadderRungViewModel rung)
    {
        var index = LadderRungs.Items.IndexOf(rung);
        if (index < 0 || FindDescendant<VirtualizingStackPanel>(LadderRungs) is not { } panel)
        {
            return;
        }

        panel.BringIndexIntoViewPublic(index);

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Szczeble mają różną wysokość, a panel zna tylko już narysowane, więc pierwsze przewinięcie bywa niedokładne.
        LadderRungs.UpdateLayout();
        (LadderRungs.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView();
    }

    private static T? FindDescendant<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? FindDescendant<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
