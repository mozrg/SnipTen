using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class DelayCountdownWindow : Window
{
    private readonly LocalizationService _loc;
    private readonly DispatcherTimer _timer;
    private int _remaining;

    public bool WasCancelled { get; private set; }

    public DelayCountdownWindow(int seconds, LocalizationService loc)
    {
        InitializeComponent();
        _loc = loc;
        _remaining = Math.Max(1, seconds);

        UpdateDisplay();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += Timer_Tick;

        Loaded += (_, _) =>
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Left + (workArea.Width - ActualWidth) * 0.5;
            Top = workArea.Top + 20;
            Activate();
            _timer.Start();
        };

        Closed += (_, _) => _timer.Stop();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _remaining--;
        if (_remaining <= 0)
        {
            _timer.Stop();
            WasCancelled = false;
            DialogResult = true;
            Close();
            return;
        }
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        CountBadgeText.Text = _remaining.ToString();
        CountdownMessage.Text = $"{_loc["CountdownLabel"]} {_remaining} {_loc["CountdownSec"]}";
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        Cancel();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
    }

    private void Cancel()
    {
        _timer.Stop();
        WasCancelled = true;
        DialogResult = false;
        Close();
    }
}
