using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;

namespace SnipTen.Views;

public partial class CompressMediaWindow : Window
{
    private readonly BitmapSource? _sourceBitmap;
    private readonly string? _sourceFilePath;
    private readonly bool _isVideo;
    private readonly AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action<string, bool>? _onCompressedSaved;
    private CancellationTokenSource? _cts;
    private string? _resultPath;
    private bool _busy;
    private WpfPoint _dragStart;
    private bool _dragArmed;

    public CompressMediaWindow(
        BitmapSource? sourceBitmap,
        string? sourceFilePath,
        bool isVideo,
        AppSettings settings,
        LocalizationService loc,
        ThemeService theme,
        Action<string, bool>? onCompressedSaved = null)
    {
        InitializeComponent();
        _sourceBitmap = sourceBitmap;
        _sourceFilePath = sourceFilePath;
        _isVideo = isVideo;
        _settings = settings;
        _loc = loc;
        _onCompressedSaved = onCompressedSaved;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Closed += (_, _) => _cts?.Cancel();

        if (!string.IsNullOrWhiteSpace(_sourceFilePath) && File.Exists(_sourceFilePath))
        {
            TxtSourceName.Text = Path.GetFileName(_sourceFilePath);
            long bytes = new FileInfo(_sourceFilePath).Length;
            TxtSourceSize.Text = $"{_loc["CompressCurrentSize"]}: {FormatSize(bytes)}";
        }
        else if (_sourceBitmap != null)
        {
            TxtSourceName.Text = _loc["CompressCurrentScreenshot"];
            TxtSourceSize.Text = $"{_sourceBitmap.PixelWidth}×{_sourceBitmap.PixelHeight} px";
            Preset2.IsChecked = true;
            TxtCustomMb.Text = "2";
        }
    }

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is FrameworkElement fe && fe.Tag is string val)
            TxtCustomMb.Text = val;
    }

    private async void BtnStartCompress_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        string raw = TxtCustomMb.Text.Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double limitMb) || limitMb < 0.05 || limitMb > 2000)
        {
            TxtCustomMb.Focus();
            return;
        }

        long targetBytes = (long)(limitMb * 1024 * 1024);

        string ffmpegPath = "";
        if (_isVideo)
        {
            if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out ffmpegPath))
            {
                System.Windows.MessageBox.Show(this, _loc["VideoAddonIntegrityError"], _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        _busy = true;
        BtnStartCompress.IsEnabled = false;
        ResultCard.Visibility = Visibility.Visible;
        ResultActionsPanel.Visibility = Visibility.Collapsed;
        TxtStatus.Text = _loc["CompressWorking"];
        ProgressFill.Width = 0;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();

        try
        {
            string outPath;
            if (!string.IsNullOrWhiteSpace(_sourceFilePath))
            {
                string ext = _isVideo ? ".mp4" : ".jpg";
                outPath = MediaCompressionService.GenerateDerivedOutputPath(_sourceFilePath, $"compressed_{limitMb:0.#}mb", ext);
            }
            else
            {
                string folder = string.IsNullOrWhiteSpace(_settings.AutoSaveFolder)
                    ? AppSettings.GetDefaultScreenshotsFolder()
                    : _settings.AutoSaveFolder;
                Directory.CreateDirectory(folder);
                outPath = Path.Combine(folder, $"SnipTen_{DateTime.Now:yyyy-MM-dd_HHmmss}_compressed.jpg");
            }

            MediaProcessResult res;
            if (_isVideo)
            {
                var progress = new Progress<double>(pct =>
                {
                    double trackW = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 440);
                    ProgressFill.Width = trackW * (pct / 100.0);
                });
                res = await MediaCompressionService.CompressVideoToTargetSizeAsync(
                    ffmpegPath, _sourceFilePath!, targetBytes, outPath, _settings.VideoHardwareEncoder, progress, _cts.Token);
            }
            else
            {
                res = await MediaCompressionService.CompressImageToTargetSizeAsync(
                    _sourceBitmap, _sourceFilePath, targetBytes, outPath, _cts.Token);
                ProgressFill.Width = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 440);
            }

            if (res.Success && !string.IsNullOrWhiteSpace(res.OutputPath))
            {
                _resultPath = res.OutputPath;
                CopyResultToClipboard();
                string savedPct = res.OriginalBytes > 0 && res.OutputBytes < res.OriginalBytes
                    ? $" (−{Math.Round((1.0 - (double)res.OutputBytes / res.OriginalBytes) * 100)}%)"
                    : "";
                TxtStatus.Text = $"✓ {_loc["CompressDone"]}: {FormatSize(res.OriginalBytes)} → {FormatSize(res.OutputBytes)}{savedPct}";
                ResultActionsPanel.Visibility = Visibility.Visible;
                _onCompressedSaved?.Invoke(_resultPath, _isVideo);
            }
            else
            {
                TxtStatus.Text = $"{_loc["UpdateCheckError"]}: {res.ErrorMessage}";
            }
        }
        finally
        {
            _busy = false;
            BtnStartCompress.IsEnabled = true;
        }
    }

    private void CopyResultToClipboard()
    {
        if (string.IsNullOrWhiteSpace(_resultPath) || !File.Exists(_resultPath)) return;
        try
        {
            var files = new System.Collections.Specialized.StringCollection { _resultPath };
            System.Windows.Clipboard.SetFileDropList(files);
        }
        catch { }
    }

    private void BtnCopyResult_Click(object sender, RoutedEventArgs e)
    {
        CopyResultToClipboard();
        TxtStatus.Text = $"✓ {_loc["StatusCopied"]}";
    }

    private void BtnDragResult_MouseDown(object sender, WpfMouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(BtnDragResult);
        _dragArmed = true;
    }

    private void BtnDragResult_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed || string.IsNullOrWhiteSpace(_resultPath)) return;
        var cur = e.GetPosition(BtnDragResult);
        if (Math.Abs(cur.X - _dragStart.X) > 6 || Math.Abs(cur.Y - _dragStart.Y) > 6)
        {
            _dragArmed = false;
            if (File.Exists(_resultPath))
            {
                var data = new WpfDataObject(WpfDataFormats.FileDrop, new[] { _resultPath });
                WpfDragDrop.DoDragDrop(BtnDragResult, data, WpfDragDropEffects.Copy);
            }
        }
    }

    private void BtnShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_resultPath) || !File.Exists(_resultPath)) return;
        try { Process.Start("explorer.exe", $"/select,\"{_resultPath}\""); } catch { }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
