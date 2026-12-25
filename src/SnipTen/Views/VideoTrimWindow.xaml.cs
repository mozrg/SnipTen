using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;

namespace SnipTen.Views;

public partial class VideoTrimWindow : Window
{
    private string _videoPath;
    private readonly LocalizationService _loc;
    private readonly Action<string, TimeSpan>? _onVideoTrimmed;
    private readonly Action<string>? _onOpenCompress;
    private readonly DispatcherTimer _playbackTimer;
    private CancellationTokenSource? _trimCts;
    private CancellationTokenSource? _thumbsCts;

    private double _durationSeconds = 10.0;
    private int _videoWidth;
    private int _videoHeight;
    private bool _isPlaying;
    private bool _userMuted;
    private bool _busy;
    private IReadOnlyList<System.Windows.Media.Imaging.BitmapSource> _filmstripFrames = [];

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

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);

        _playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        _playbackTimer.Tick += PlaybackTimer_Tick;

        Timeline.InteractionStarted += () =>
        {
            if (_isPlaying) PausePlayback();
        };
        Timeline.TrimRangeChanged += (s, e) => UpdateReadouts();
        Timeline.SeekRequested += sec =>
        {
            TxtCurrentTime.Text = FormatSec(sec);
            UpdatePosterFrameForTime(sec);
            try { Player.Position = TimeSpan.FromSeconds(sec); } catch { }
        };

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _playbackTimer.Stop();
            _trimCts?.Cancel();
            _thumbsCts?.Cancel();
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
        await LoadMediaAndFilmstripAsync();
    }

    private async Task LoadMediaAndFilmstripAsync()
    {
        _thumbsCts?.Cancel();
        _thumbsCts = new CancellationTokenSource();
        var ct = _thumbsCts.Token;

        string? ffmpegPath = null;
        if (VideoAddonService.VerifyInstalledBinaryIntegrity(out string verified))
        {
            ffmpegPath = verified;
            var info = await MediaCompressionService.ProbeVideoInfoAsync(verified, _videoPath, ct);
            if (info.Width > 0 && info.Height > 0)
            {
                _videoWidth = info.Width;
                _videoHeight = info.Height;
                UpdateFileBadge();
            }
            if (info.DurationSeconds > 0.2)
                InitializeDuration(info.DurationSeconds);
        }

        try
        {
            Player.IsMuted = true;
            Player.Source = new Uri(_videoPath, UriKind.Absolute);
            Player.Position = TimeSpan.Zero;
            Player.Play();
        }
        catch { }

        if (!string.IsNullOrEmpty(ffmpegPath))
        {
            double dur = _durationSeconds;
            _ = Task.Run(async () =>
            {
                var thumbs = await MediaCompressionService.ExtractTimelineThumbnailsAsync(ffmpegPath, _videoPath, dur, frameCount: 14, ct);
                if (!ct.IsCancellationRequested && thumbs.Count > 0)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        _filmstripFrames = thumbs;
                        Timeline.Thumbnails = thumbs;
                        UpdatePosterFrameForTime(Timeline.CurrentTime);
                    });
                }
            }, ct);
        }
    }

    private void UpdatePosterFrameForTime(double seconds)
    {
        if (_filmstripFrames.Count == 0 || PreviewPosterImage == null) return;
        double frac = _durationSeconds > 0.05 ? Math.Clamp(seconds / _durationSeconds, 0.0, 0.999) : 0.0;
        int idx = Math.Clamp((int)Math.Floor(frac * _filmstripFrames.Count), 0, _filmstripFrames.Count - 1);
        PreviewPosterImage.Source = _filmstripFrames[idx];
    }

    private void UpdateFileBadge()
    {
        long bytes = File.Exists(_videoPath) ? new FileInfo(_videoPath).Length : 0;
        string sizeStr = bytes < 1024 * 1024
            ? $"{bytes / 1024.0:0.0} KB"
            : $"{bytes / (1024.0 * 1024.0):0.00} MB";
        string name = Path.GetFileName(_videoPath);
        TitleFileMeta.Text = name;
        FileInfoBadge.Text = _videoWidth > 0 && _videoHeight > 0
            ? $"{_videoWidth}×{_videoHeight} • {sizeStr}"
            : $"{name} • {sizeStr}";
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan && Player.NaturalDuration.TimeSpan.TotalSeconds > 0.2)
            InitializeDuration(Player.NaturalDuration.TimeSpan.TotalSeconds);

        if (!_isPlaying)
        {
            try
            {
                double previewPos = Math.Min(0.15, _durationSeconds * 0.2);
                Player.Position = TimeSpan.FromSeconds(previewPos);
                Player.Pause();
                Player.IsMuted = _userMuted;
                Timeline.CurrentTime = previewPos;
                TxtCurrentTime.Text = FormatSec(previewPos);
            }
            catch { }
        }
    }

    private void InitializeDuration(double seconds)
    {
        _durationSeconds = Math.Max(0.4, seconds);
        Timeline.Duration = _durationSeconds;
        Timeline.StartTime = 0;
        Timeline.EndTime = _durationSeconds;
        TxtTotalTime.Text = FormatSec(_durationSeconds);
        UpdateReadouts();
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        PausePlayback();
        SeekTo(Timeline.StartTime);
    }

    private void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isPlaying) return;
        double cur = Player.Position.TotalSeconds;
        if (cur >= Timeline.EndTime - 0.03)
        {
            PausePlayback();
            SeekTo(Timeline.StartTime);
            return;
        }

        Timeline.CurrentTime = Math.Clamp(cur, 0, _durationSeconds);
        TxtCurrentTime.Text = FormatSec(cur);
    }

    private void SeekTo(double seconds)
    {
        double clamped = Math.Clamp(seconds, 0, _durationSeconds);
        Timeline.CurrentTime = clamped;
        TxtCurrentTime.Text = FormatSec(clamped);
        UpdatePosterFrameForTime(clamped);
        try { Player.Position = TimeSpan.FromSeconds(clamped); } catch { }
    }

    private void TogglePlayPause()
    {
        if (_isPlaying)
        {
            PausePlayback();
        }
        else
        {
            if (Timeline.CurrentTime < Timeline.StartTime || Timeline.CurrentTime >= Timeline.EndTime - 0.08)
                SeekTo(Timeline.StartTime);
            Player.IsMuted = _userMuted;
            Player.Play();
            _isPlaying = true;
            CenterPlayOverlay.Visibility = Visibility.Collapsed;
            _playbackTimer.Start();
            if (TryFindResource("IconPause") is Geometry pGeo) PlayPauseIcon.Data = pGeo;
        }
    }

    private void PausePlayback()
    {
        _isPlaying = false;
        _playbackTimer.Stop();
        CenterPlayOverlay.Visibility = Visibility.Visible;
        try { Player.Pause(); } catch { }
        if (TryFindResource("IconPlay") is Geometry pGeo) PlayPauseIcon.Data = pGeo;
    }

    private void BtnPlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayPause();
    private void VideoSurface_MouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e) => TogglePlayPause();

    private void BtnStepBack_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) PausePlayback();
        SeekTo(Timeline.CurrentTime - 0.1);
    }

    private void BtnStepForward_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) PausePlayback();
        SeekTo(Timeline.CurrentTime + 0.1);
    }

    private void BtnSetStartHere_Click(object sender, RoutedEventArgs e)
    {
        Timeline.StartTime = Math.Min(Timeline.CurrentTime, Math.Max(0, Timeline.EndTime - 0.2));
        UpdateReadouts();
    }

    private void BtnSetEndHere_Click(object sender, RoutedEventArgs e)
    {
        Timeline.EndTime = Math.Max(Timeline.CurrentTime, Math.Min(_durationSeconds, Timeline.StartTime + 0.2));
        UpdateReadouts();
    }

    private void BtnMute_Click(object sender, RoutedEventArgs e)
    {
        _userMuted = !_userMuted;
        Player.IsMuted = _userMuted;
        string key = _userMuted ? "IconVolumeOff" : "IconVolumeOn";
        if (TryFindResource(key) is Geometry geo)
            MuteIcon.Data = geo;
    }

    private void UpdateReadouts()
    {
        if (TxtTrimRange == null || TxtClipDuration == null) return;
        TxtTrimRange.Text = $"{FormatSec(Timeline.StartTime)} — {FormatSec(Timeline.EndTime)}";
        double clipLen = Math.Max(0.2, Timeline.EndTime - Timeline.StartTime);
        TxtClipDuration.Text = FormatSec(clipLen);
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
        double start = Timeline.StartTime;
        double end = Timeline.EndTime;

        string targetOut = overwrite
            ? Path.Combine(Path.GetDirectoryName(_videoPath)!, $".trim_tmp_{Guid.NewGuid():N}{Path.GetExtension(_videoPath)}")
            : MediaCompressionService.GenerateDerivedOutputPath(_videoPath, "trimmed");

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
                double trackW = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 740);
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
                await LoadMediaAndFilmstripAsync();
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
        if (_busy) return;

        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Space:
                TogglePlayPause();
                e.Handled = true;
                break;
            case Key.I:
                BtnSetStartHere_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.O:
                BtnSetEndHere_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Left:
                if (_isPlaying) PausePlayback();
                SeekTo(Timeline.CurrentTime - (shift ? 1.0 : 0.1));
                e.Handled = true;
                break;
            case Key.Right:
                if (_isPlaying) PausePlayback();
                SeekTo(Timeline.CurrentTime + (shift ? 1.0 : 0.1));
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }
}
