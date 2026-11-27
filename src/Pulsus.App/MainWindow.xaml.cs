using System.Windows;
using System.Windows.Input;
using Pulsus.App.Services;
using Pulsus.App.ViewModels;
using Pulsus.Core.Settings;

namespace Pulsus.App;

public partial class MainWindow : Window
{
    private const double ScreenMargin = 16;

    public MainWindow(MainViewModel viewModel, PulsusSettings settings, ThemeService theme)
    {
        InitializeComponent();
        DataContext = viewModel;
        Topmost = settings.AlwaysOnTop;
        theme.Attach(this);
        // SizeToContent grows the window with the Detailed layout; past the work area the section list scrolls instead.
        MaxHeight = SystemParameters.WorkArea.Height - 2 * ScreenMargin;
        Loaded += (_, _) => PlaceTopRight();
        // Sections arrive after the first sensor scan and change with the layout; keep the right edge where it
        // was so the widget grows leftwards instead of running off the screen.
        SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width > 0 && e.WidthChanged)
                Left -= e.NewSize.Width - e.PreviousSize.Width;
        };
    }

    /// <summary>Called when a second launch asks this instance to come forward.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private void PlaceTopRight()
    {
        // Phase 5 replaces this with the saved per-monitor placement.
        Rect work = SystemParameters.WorkArea;
        Left = work.Right - ActualWidth - ScreenMargin;
        Top = work.Top + ScreenMargin;
    }

    private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
