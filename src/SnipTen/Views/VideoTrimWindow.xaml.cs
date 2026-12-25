using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class VideoTrimWindow : Window
{
    private string _videoPath;
    private readonly LocalizationService _loc;
    private readonly Action<string, TimeSpan>? _onVideoTrimmed;
    private readonly Action<string>? _onOpenCompress;
    private readonly DispatcherTimer _playbackTimer;
    private CancellationTokenSource? _trimCts;

    private double _durationSeconds = 10.0;
    private bool _isPlaying;
    private bool _updatingSliders = true;
    private bool _busy;

    public VideoTrimWindow(
        string videoPath,
        LocalizationService loc,
        ThemeService theme,
        Action<string, TimeSpan>? onVideoTrimmed = null,
        Action<string>? onOpenCompress = null)
    {
        _videoPath = videoPath;
        _loc = loc;
        _onVideoTrimmed = onVideoTrimmed;
        _onOpenCompress = onOpenCompress;
        InitializeComponent();
        _updatingSliders = false;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);

        _playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _playbackTimer.Tick += PlaybackTimer_Tick;

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _playbackTimer.Stop();
            _trimCts?.Cancel();
            try { Player.Stop(); Player.Source = null; } catch { }
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_videoPath))
        {
            Close();
            return;
        }

        UpdateFileBadge();

        // Probe exact duration with verified ffmpeg if available (works even for WebM / GIF)
        if (VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
        {
            double probed = await MediaCompressionService.ProbeVideoDurationSecondsAsync(ffmpegPath, _videoPath);
            if (probed > 0.2)
                InitializeDuration(probed);
        }

        try
        {
            Player.IsMuted = true;
            Player.Source = new Uri(_videoPath, UriKind.Absolute);
            Player.Position = TimeSpan.Zero;
            Player.Play();
        }
        catch { }
    }

    private void UpdateFileBadge()
    {
        long bytes = File.Exists(_videoPath) ? new FileInfo(_videoPath).Length : 0;
        FileInfoBadge.Text = $"{Path.GetFileName(_videoPath)} • {bytes / (1024.0 * 1024.0):0.00} MB";
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan && Player.NaturalDuration.TimeSpan.TotalSeconds > 0.2)
            InitializeDuration(Player.NaturalDuration.TimeSpan.TotalSeconds);

        if (!_isPlaying)
        {
            try
            {
                Player.Position = TimeSpan.FromMilliseconds(Math.Min(150, _durationSeconds * 250));
                Player.Pause();
                Player.IsMuted = false;
            }
            catch { }
        }
    }

    private void InitializeDuration(double seconds)
    {
        _updatingSliders = true;
        try
        {
            _durationSeconds = Math.Max(0.5, seconds);
            ScrubSlider.Maximum = _durationSeconds;
            StartSlider.Maximum = _durationSeconds;
            EndSlider.Maximum = _durationSeconds;
            StartSlider.Value = 0;
            EndSlider.Value = _durationSeconds;
            TxtTotalTime.Text = FormatSec(_durationSeconds);
            UpdateTrimLabels();
        }
        finally
        {
            _updatingSliders = false;
        }
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        PausePlayback();
        Player.Position = TimeSpan.FromSeconds(StartSlider.Value);
    }

    private void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isPlaying) return;
        double cur = Player.Position.TotalSeconds;
        if (cur >= EndSlider.Value)
        {
            PausePlayback();
            Player.Position = TimeSpan.FromSeconds(StartSlider.Value);
            cur = StartSlider.Value;
        }

        _updatingSliders = true;
        ScrubSlider.Value = Math.Clamp(cur, 0, _durationSeconds);
        TxtCurrentTime.Text = FormatSec(cur);
        _updatingSliders = false;
    }

    private void BtnPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
        {
            PausePlayback();
        }
        else
        {
            if (Player.Position.TotalSeconds < StartSlider.Value || Player.Position.TotalSeconds >= EndSlider.Value - 0.1)
                Player.Position = TimeSpan.FromSeconds(StartSlider.Value);
            Player.IsMuted = false;
            Player.Play();
            _isPlaying = true;
            _playbackTimer.Start();
            if (TryFindResource("IconPause") is Geometry pGeo) PlayPauseIcon.Data = pGeo;
        }
    }

    private void PausePlayback()
    {
        _isPlaying = false;
        _playbackTimer.Stop();
        try { Player.Pause(); } catch { }
        if (TryFindResource("IconPlay") is Geometry pGeo) PlayPauseIcon.Data = pGeo;
    }

    private void ScrubSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSliders || !IsLoaded || TxtCurrentTime == null) return;
        TxtCurrentTime.Text = FormatSec(ScrubSlider.Value);
        try { Player.Position = TimeSpan.FromSeconds(ScrubSlider.Value); } catch { }
    }

    private void TrimSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSliders || !IsLoaded || StartSlider == null || EndSlider == null || ScrubSlider == null) return;
        _updatingSliders = true;
        try
        {
            if (ReferenceEquals(sender, StartSlider) && StartSlider.Value > EndSlider.Value - 0.2)
                StartSlider.Value = Math.Max(0, EndSlider.Value - 0.2);
            if (ReferenceEquals(sender, EndSlider) && EndSlider.Value < StartSlider.Value + 0.2)
                EndSlider.Value = Math.Min(_durationSeconds, StartSlider.Value + 0.2);

            double seekTo = ReferenceEquals(sender, StartSlider) ? StartSlider.Value : EndSlider.Value;
            ScrubSlider.Value = seekTo;
            TxtCurrentTime.Text = FormatSec(seekTo);
            try { Player.Position = TimeSpan.FromSeconds(seekTo); } catch { }
            UpdateTrimLabels();
        }
        finally
        {
            _updatingSliders = false;
        }
    }

    private void BtnSetStartHere_Click(object sender, RoutedEventArgs e)
    {
        StartSlider.Value = Math.Min(ScrubSlider.Value, Math.Max(0, EndSlider.Value - 0.2));
    }

    private void BtnSetEndHere_Click(object sender, RoutedEventArgs e)
    {
        EndSlider.Value = Math.Max(ScrubSlider.Value, Math.Min(_durationSeconds, StartSlider.Value + 0.2));
    }

    private void UpdateTrimLabels()
    {
        if (TxtStartVal == null || TxtEndVal == null || TxtClipDuration == null || _loc == null) return;
        TxtStartVal.Text = FormatSec(StartSlider.Value);
        TxtEndVal.Text = FormatSec(EndSlider.Value);
        double clipLen = Math.Max(0.2, EndSlider.Value - StartSlider.Value);
        TxtClipDuration.Text = $"{_loc["VideoTrimResultDuration"]}: {FormatSec(clipLen)}";
    }

    private async void BtnTrimSave_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
        {
            System.Windows.MessageBox.Show(this, _loc["VideoAddonIntegrityError"], _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PausePlayback();
        _busy = true;
        BtnTrimSave.IsEnabled = false;
        BtnCompress.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        StatusText.Text = _loc["VideoTrimWorking"];
        ProgressFill.Width = 0;

        bool overwrite = ChkOverwrite.IsChecked == true;
        bool fastCopy = ChkFastCopy.IsChecked == true;
        double start = StartSlider.Value;
        double end = EndSlider.Value;

        string targetOut = overwrite
            ? Path.Combine(Path.GetDirectoryName(_videoPath)!, $".trim_tmp_{Guid.NewGuid():N}{Path.GetExtension(_videoPath)}")
            : MediaCompressionService.GenerateDerivedOutputPath(_videoPath, "trimmed");

        // Release file lock from MediaElement before overwriting
        if (overwrite)
        {
            try { Player.Stop(); Player.Close(); Player.Source = null; } catch { }
            await Task.Delay(120);
        }

        _trimCts?.Cancel();
        _trimCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<double>(pct =>
            {
                double trackW = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 640);
                ProgressFill.Width = trackW * (pct / 100.0);
            });

            var res = await MediaCompressionService.TrimVideoAsync(
                ffmpegPath, _videoPath, start, end, fastCopy, targetOut, progress, _trimCts.Token);

            if (res.Success && !string.IsNullOrWhiteSpace(res.OutputPath))
            {
                string finalPath = res.OutputPath;
                if (overwrite)
                {
                    File.Move(res.OutputPath, _videoPath, overwrite: true);
                    finalPath = _videoPath;
                }
                else
                {
                    _videoPath = finalPath;
                }

                try
                {
                    var files = new System.Collections.Specialized.StringCollection { finalPath };
                    System.Windows.Clipboard.SetFileDropList(files);
                }
                catch { }

                StatusText.Text = $"✓ {_loc["VideoTrimDone"]}: {Path.GetFileName(finalPath)} ({new FileInfo(finalPath).Length / (1024.0 * 1024.0):0.00} MB)";
                _onVideoTrimmed?.Invoke(finalPath, TimeSpan.FromSeconds(Math.Max(0.2, end - start)));
                UpdateFileBadge();

                try
                {
                    Player.Source = new Uri(_videoPath, UriKind.Absolute);
                    Player.Position = TimeSpan.Zero;
                    Player.Play();
                    Player.Pause();
                }
                catch { }
            }
            else
            {
                StatusText.Text = $"{_loc["UpdateCheckError"]}: {res.ErrorMessage}";
            }
        }
        finally
        {
            _busy = false;
            BtnTrimSave.IsEnabled = true;
            BtnCompress.IsEnabled = true;
        }
    }

    private void BtnCompress_Click(object sender, RoutedEventArgs e)
    {
        PausePlayback();
        _onOpenCompress?.Invoke(_videoPath);
    }

    private static string FormatSec(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 100}";
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Space && !_busy)
        {
            BtnPlayPause_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
