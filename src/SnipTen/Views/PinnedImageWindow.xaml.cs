using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;

namespace SnipTen.Views;

public partial class PinnedImageWindow : Window
{
    private BitmapSource? _image;
    private readonly Action<BitmapSource> _onOpenInEditor;
    private readonly Action<BitmapSource> _onOpenOcr;
    private double _scale = 1.0;
    private double _pinOpacity = 1.0;
    private WpfPoint _dragStart;
    private bool _dragArmed;

    public PinnedImageWindow(
        BitmapSource image,
        Action<BitmapSource> onOpenInEditor,
        Action<BitmapSource> onOpenOcr)
    {
        InitializeComponent();
        _image = image;
        _onOpenInEditor = onOpenInEditor;
        _onOpenOcr = onOpenOcr;

        PinnedImage.Source = image;

        // Initial sizing fits comfortably on screen (max 65% of work area)
        var work = SystemParameters.WorkArea;
        double maxW = work.Width * 0.65;
        double maxH = work.Height * 0.65;
        _scale = Math.Min(1.0, Math.Min(maxW / Math.Max(1, image.PixelWidth), maxH / Math.Max(1, image.PixelHeight)));
        ApplyDimensions();

        Left = work.Left + (work.Width - Width) * 0.5;
        Top = work.Top + (work.Height - Height) * 0.5;

        Closed += (_, _) =>
        {
            PinnedImage.Source = null;
            _image = null;
            MemoryOptimizer.TrimMemoryDelayed(300, aggressive: true);
        };
    }

    private void ApplyDimensions()
    {
        if (_image == null) return;
        Width = Math.Clamp(_image.PixelWidth * _scale, 110, SystemParameters.VirtualScreenWidth * 0.92) + 24;
        Height = Math.Clamp(_image.PixelHeight * _scale, 70, SystemParameters.VirtualScreenHeight * 0.92) + 24;
        UpdateChip();
    }

    private void UpdateChip()
    {
        MetaChipText.Text = $"{(int)Math.Round(_scale * 100)}% • {(int)Math.Round(_pinOpacity * 100)}%";
    }

    private void OuterFrame_MouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Close();
            return;
        }
        try { DragMove(); } catch { }
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _pinOpacity = Math.Clamp(_pinOpacity + (e.Delta > 0 ? 0.08 : -0.08), 0.25, 1.0);
            Opacity = _pinOpacity;
            UpdateChip();
        }
        else
        {
            double factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
            double oldW = Width;
            double oldH = Height;
            _scale = Math.Clamp(_scale * factor, 0.2, 3.0);
            ApplyDimensions();
            Left -= (Width - oldW) * 0.5;
            Top -= (Height - oldH) * 0.5;
        }
        e.Handled = true;
    }

    private void Window_MouseEnter(object sender, WpfMouseEventArgs e) => HoverBar.Visibility = Visibility.Visible;
    private void Window_MouseLeave(object sender, WpfMouseEventArgs e)
    {
        _dragArmed = false;
        HoverBar.Visibility = Visibility.Collapsed;
    }

    private void BtnDragOut_MouseDown(object sender, WpfMouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragArmed = true;
        e.Handled = true;
    }

    private void BtnDragOut_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed || _image == null) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStart.X) > 6 || Math.Abs(pos.Y - _dragStart.Y) > 6)
        {
            _dragArmed = false;
            DragOutService.StartImageDrag(BtnDragOut, _image);
        }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_image != null) ImageExportService.CopyToClipboard(_image);
    }

    private void BtnOcr_Click(object sender, RoutedEventArgs e)
    {
        if (_image != null) _onOpenOcr(_image);
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_image != null) _onOpenInEditor(_image);
    }

    private void MenuOpacity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && double.TryParse(fe.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double op))
        {
            _pinOpacity = Math.Clamp(op, 0.25, 1.0);
            Opacity = _pinOpacity;
            UpdateChip();
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.C && _image != null)
        {
            ImageExportService.CopyToClipboard(_image);
            e.Handled = true;
        }
    }
}
