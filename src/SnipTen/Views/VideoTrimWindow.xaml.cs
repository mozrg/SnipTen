using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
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
    private readonly FfmpegVideoPlayer _player;
    private CancellationTokenSource? _trimCts;
    private CancellationTokenSource? _thumbsCts;

    private double _durationSeconds = 10.0;
    private int _videoWidth;
    private int _videoHeight;
    private bool _hasAudio;
    private bool _isPlaying;
    private int _playingSegmentIndex = -1;
    private bool _userMuted;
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

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);

        _player = new FfmpegVideoPlayer(Dispatcher);
        _player.PositionChanged += OnPlayerPositionChanged;
        _player.PlaybackEnded += OnPlayerPlaybackEnded;

        Timeline.InteractionStarted += () =>
        {
            if (_isPlaying) PausePlayback();
        };
        Timeline.SegmentsChanged += UpdateReadouts;
        Timeline.SeekRequested += sec =>
        {
            TxtCurrentTime.Text = FormatSec(sec);
            _player.RequestSeekFrame(sec);
            UpdateToolbarButtonStates();
        };

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _trimCts?.Cancel();
            _thumbsCts?.Cancel();
            _player.Dispose();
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
        _player.Stop();
        SetPlayingVisual(false);

        _thumbsCts?.Cancel();
        _thumbsCts = new CancellationTokenSource();
        var ct = _thumbsCts.Token;

        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return;

        var info = await MediaCompressionService.ProbeVideoInfoAsync(ffmpegPath, _videoPath, ct);
        if (ct.IsCancellationRequested) return;

        _videoWidth = info.Width > 0 ? info.Width : 1280;
        _videoHeight = info.Height > 0 ? info.Height : 720;
        _hasAudio = info.HasAudio;
        UpdateFileBadge();

        double dur = info.DurationSeconds > 0.2 ? info.DurationSeconds : 5.0;
        InitializeDuration(dur);

        var frameBmp = _player.Initialize(ffmpegPath, _videoPath, _videoWidth, _videoHeight, _durationSeconds, _hasAudio);
        _player.SetMuted(_userMuted);
        VideoPreviewImage.Source = frameBmp;

        double firstFrameSec = Math.Min(0.1, _durationSeconds * 0.1);
        Timeline.CurrentTime = firstFrameSec;
        TxtCurrentTime.Text = FormatSec(firstFrameSec);
        _player.RequestSeekFrame(firstFrameSec);
        UpdateToolbarButtonStates();

        _ = Task.Run(async () =>
        {
            var thumbs = await MediaCompressionService.ExtractTimelineThumbnailsAsync(ffmpegPath, _videoPath, dur, frameCount: 14, ct);
            if (!ct.IsCancellationRequested && thumbs.Count > 0)
            {
                await Dispatcher.InvokeAsync(() => Timeline.Thumbnails = thumbs);
            }
        }, ct);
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

    private void InitializeDuration(double seconds)
    {
        _durationSeconds = Math.Max(0.4, seconds);
        Timeline.Duration = _durationSeconds;
        TxtTotalTime.Text = FormatSec(_durationSeconds);
        UpdateReadouts();
    }

    private void OnPlayerPositionChanged(double currentSec)
    {
        if (!_isPlaying) return;
        Timeline.CurrentTime = Math.Clamp(currentSec, 0, _durationSeconds);
        TxtCurrentTime.Text = FormatSec(currentSec);

        if (_playingSegmentIndex >= 0 && _playingSegmentIndex < Timeline.Segments.Count)
        {
            var curSeg = Timeline.Segments[_playingSegmentIndex];
            if (currentSec >= curSeg.End - 0.03)
            {
                AdvanceToNextKeptSegmentOrStop();
            }
        }
    }

    private void OnPlayerPlaybackEnded()
    {
        if (!_isPlaying) return;
        AdvanceToNextKeptSegmentOrStop();
    }

    private void AdvanceToNextKeptSegmentOrStop()
    {
        int nextIdx = _playingSegmentIndex + 1;
        if (nextIdx >= 0 && nextIdx < Timeline.Segments.Count)
        {
            // Seamlessly jump over deleted cut-out gaps straight into the next kept segment!
            _playingSegmentIndex = nextIdx;
            var seg = Timeline.Segments[nextIdx];
            Timeline.CurrentTime = seg.Start;
            TxtCurrentTime.Text = FormatSec(seg.Start);
            _player.SetMuted(_userMuted);
            _player.Play(seg.Start, seg.End);
            return;
        }

        _playingSegmentIndex = -1;
        PausePlayback();
        if (Timeline.Segments.Count > 0)
            SeekTo(Timeline.Segments[0].Start);
    }

    private void SeekTo(double seconds)
    {
        double clamped = Math.Clamp(seconds, 0, _durationSeconds);
        Timeline.CurrentTime = clamped;
        TxtCurrentTime.Text = FormatSec(clamped);
        _player.RequestSeekFrame(clamped);
        UpdateToolbarButtonStates();
    }

    private void TogglePlayPause()
    {
        if (_busy || Timeline.Segments.Count == 0) return;
        if (_isPlaying)
        {
            PausePlayback();
        }
        else
        {
            int segIdx = Timeline.FindPlaybackSegmentIndex(Timeline.CurrentTime);
            if (segIdx < 0)
                segIdx = 0;

            var seg = Timeline.Segments[segIdx];
            double startFrom = Math.Clamp(Timeline.CurrentTime, seg.Start, seg.End);
            if (startFrom >= seg.End - 0.08)
                startFrom = seg.Start;

            _playingSegmentIndex = segIdx;
            Timeline.CurrentTime = startFrom;
            TxtCurrentTime.Text = FormatSec(startFrom);
            SetPlayingVisual(true);
            _player.SetMuted(_userMuted);
            _player.Play(startFrom, seg.End);
        }
    }

    private void PausePlayback()
    {
        _playingSegmentIndex = -1;
        _player.Stop();
        SetPlayingVisual(false);
    }

    private void SetPlayingVisual(bool playing)
    {
        _isPlaying = playing;
        CenterPlayOverlay.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        string iconKey = playing ? "IconPause" : "IconPlay";
        if (TryFindResource(iconKey) is Geometry pGeo)
            PlayPauseIcon.Data = pGeo;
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

    private void BtnSplit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.SplitAtCurrentTime();
    }

    private void BtnDeleteSegment_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.DeleteSelectedSegment();
    }

    private void BtnSetStartHere_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.TrimSelectedStartTo(Timeline.CurrentTime);
    }

    private void BtnSetEndHere_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.TrimSelectedEndTo(Timeline.CurrentTime);
    }

    private void BtnUndoCut_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.UndoEdit();
    }

    private void BtnResetCuts_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.ResetAllCuts();
    }

    private void BtnMute_Click(object sender, RoutedEventArgs e)
    {
        _userMuted = !_userMuted;
        _player.SetMuted(_userMuted);
        string key = _userMuted ? "IconVolumeOff" : "IconVolumeOn";
        if (TryFindResource(key) is Geometry geo)
            MuteIcon.Data = geo;
    }

    private void UpdateReadouts()
    {
        if (TxtTrimRange == null || TxtClipDuration == null) return;

        int segCount = Timeline.Segments.Count;
        if (segCount == 1)
        {
            var s = Timeline.Segments[0];
            TxtTrimRange.Text = $"{FormatSec(s.Start)} — {FormatSec(s.End)}";
        }
        else
        {
            TxtTrimRange.Text = string.Format(_loc["VideoTrimClipsCount"], segCount);
        }

        double totalKept = Math.Max(0.2, Timeline.TotalKeptDuration);
        TxtClipDuration.Text = FormatSec(totalKept);

        // Multi-segment stitch always uses frame-accurate filter_complex so there are zero keyframe glitches
        if (ChkFastCopy != null)
        {
            bool singleSeg = segCount == 1;
            ChkFastCopy.IsEnabled = singleSeg;
            ChkFastCopy.Opacity = singleSeg ? 1.0 : 0.45;
        }

        UpdateToolbarButtonStates();
    }

    private void UpdateToolbarButtonStates()
    {
        if (BtnSplit == null) return;
        BtnSplit.IsEnabled = !_busy && Timeline.CanSplitAtCurrentTime();
        BtnDeleteSegment.IsEnabled = !_busy && Timeline.CanDeleteSelected;
        BtnUndoCut.IsEnabled = !_busy && Timeline.CanUndo;
        BtnResetCuts.IsEnabled = !_busy && Timeline.HasCustomEdits;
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
        _thumbsCts?.Cancel();
        _busy = true;
        BtnTrimSave.IsEnabled = false;
        BtnCompress.IsEnabled = false;
        UpdateToolbarButtonStates();
        ProgressPanel.Visibility = Visibility.Visible;
        StatusText.Text = _loc["VideoTrimWorking"];
        ProgressFill.Width = 0;

        bool overwrite = ChkOverwrite.IsChecked == true;
        bool fastCopy = ChkFastCopy.IsChecked == true;
        var segmentsSnapshot = Timeline.Segments.ToList();
        double finalDur = Math.Max(0.2, segmentsSnapshot.Sum(s => s.Duration));

        string targetOut = overwrite
            ? Path.Combine(Path.GetDirectoryName(_videoPath)!, $".trim_tmp_{Guid.NewGuid():N}{Path.GetExtension(_videoPath)}")
            : MediaCompressionService.GenerateDerivedOutputPath(_videoPath, "edited");

        _trimCts?.Cancel();
        _trimCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<double>(pct =>
            {
                double trackW = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 760);
                ProgressFill.Width = trackW * (pct / 100.0);
            });

            var res = await MediaCompressionService.ExportEditedVideoAsync(
                ffmpegPath, _videoPath, segmentsSnapshot, _hasAudio, fastCopy, targetOut, progress, _trimCts.Token);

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
                _onVideoTrimmed?.Invoke(finalPath, TimeSpan.FromSeconds(finalDur));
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
            UpdateToolbarButtonStates();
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

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (ctrl && e.Key == Key.Z)
        {
            BtnUndoCut_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Key.B)
        {
            BtnSplit_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                TogglePlayPause();
                e.Handled = true;
                break;
            case Key.S when !ctrl:
                BtnSplit_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Delete:
            case Key.Back:
                BtnDeleteSegment_Click(this, new RoutedEventArgs());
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
