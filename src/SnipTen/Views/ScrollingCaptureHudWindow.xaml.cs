using System.Windows;
using System.Windows.Interop;
using SnipTen.Native;

namespace SnipTen.Views;

public partial class ScrollingCaptureHudWindow : Window
{
    private readonly Action _onStopRequested;

    public ScrollingCaptureHudWindow(Int32Rect targetPhysicalRect, Action onStopRequested)
    {
        _onStopRequested = onStopRequested;
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                    ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
                NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
        };

        Loaded += (_, _) => PositionNearRect(targetPhysicalRect);
    }

    public void UpdateProgress(int frameCount, int width, int estimatedHeight)
    {
        ProgressLabel.Text = $"{frameCount} • {width} × {estimatedHeight} px";
    }

    private void PositionNearRect(Int32Rect phys)
    {
        NativeMethods.GetPrimaryDpiScale(out double sx, out double sy);
        if (sx <= 0) sx = 1.0;
        if (sy <= 0) sy = 1.0;

        double leftDip = phys.X / sx;
        double topDip = phys.Y / sy;
        double widthDip = phys.Width / sx;
        double bottomDip = (phys.Y + phys.Height) / sy;
        var work = SystemParameters.WorkArea;

        double x = Math.Clamp(leftDip + (widthDip - ActualWidth) * 0.5, work.Left + 8, Math.Max(work.Left + 8, work.Right - ActualWidth - 8));
        double y = topDip - ActualHeight - 10;
        if (y < work.Top + 8)
            y = bottomDip + 10;
        if (y + ActualHeight > work.Bottom - 8)
            y = work.Top + 14;

        Left = x;
        Top = y;
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _onStopRequested();
    }
}
