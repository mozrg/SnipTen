using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using WpfCursors = System.Windows.Input.Cursors;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Views;

public partial class VideoTrimWindow : Window
{
    private enum CropDragMode
    {
        None, Move, TL, T, TR, R, BR, B, BL, L
    }

    private string _videoPath;
    private readonly LocalizationService _loc;
    private readonly Action<string, TimeSpan>? _onVideoTrimmed;
    private readonly Action<string>? _onOpenCompress;
    private readonly Action<BitmapSource>? _onOpenFrameInEditor;
    private readonly AppSettings? _settings;
    private readonly Action? _onSaveSettings;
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
    private double _playbackSpeed = 1.0;
    private bool _busy;

    // Spatial video crop state in normalized [0..1] video coordinates
    private bool _cropModeActive;
    private WpfRect _cropNorm = new(0, 0, 1, 1);
    private CropDragMode _cropDrag = CropDragMode.None;
    private WpfPoint _cropDragStart;
    private WpfRect _cropOrigNorm;
    private bool _dragMovedSignificantly;

    public VideoTrimWindow(
        string videoPath,
        LocalizationService loc,
        ThemeService theme,
        Action<string, TimeSpan>? onVideoTrimmed = null,
        Action<string>? onOpenCompress = null,
        Action<BitmapSource>? onOpenFrameInEditor = null,
        AppSettings? settings = null,
        Action? onSaveSettings = null)
    {
        _videoPath = videoPath;
        _loc = loc;
        _onVideoTrimmed = onVideoTrimmed;
        _onOpenCompress = onOpenCompress;
        _onOpenFrameInEditor = onOpenFrameInEditor;
        _settings = settings;
        _onSaveSettings = onSaveSettings;
        InitializeComponent();

        if (_settings?.RememberVideoEditorOptions == true)
        {
            ChkFastCopy.IsChecked = _settings.VideoTrimFastCopy;
            ChkMuteExport.IsChecked = _settings.VideoTrimMuteExport;
            _playbackSpeed = _settings.VideoTrimSpeed is 0.5 or 1.0 or 1.5 or 2.0 ? _settings.VideoTrimSpeed : 1.0;
            ComboSpeed.SelectedIndex = _playbackSpeed switch
            {
                <= 0.6 => 0,
                >= 1.8 => 3,
                >= 1.3 => 2,
                _ => 1
            };
        }

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);

        _player = new FfmpegVideoPlayer(Dispatcher);
        _player.SetPlaybackSpeed(_playbackSpeed);
        if (ChkMuteExport.IsChecked == true)
            _player.SetMuted(true);
        _player.PositionChanged += OnPlayerPositionChanged;
        _player.PlaybackEnded += OnPlayerPlaybackEnded;

        Timeline.InteractionStarted += () =>
        {
            if (_isPlaying) PausePlayback();
        };
        Timeline.SegmentsChanged += UpdateReadouts;
        Timeline.ZoomChanged += UpdateTimelineZoomUi;
        Timeline.SeekRequested += srcSec =>
        {
            TxtCurrentTime.Text = FormatSec(Timeline.CurrentTime);
            _player.RequestSeekFrame(srcSec);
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
        ResetCropState();
        UpdateFileBadge();

        double dur = info.DurationSeconds > 0.2 ? info.DurationSeconds : 5.0;
        InitializeDuration(dur);

        var frameBmp = _player.Initialize(ffmpegPath, _videoPath, _videoWidth, _videoHeight, _durationSeconds, _hasAudio);
        _player.SetMuted(_userMuted || ChkMuteExport.IsChecked == true);
        _player.SetPlaybackSpeed(_playbackSpeed);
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

    private VideoCropRect? GetEffectiveCropRect()
    {
        if (!_cropModeActive || _videoWidth < 16 || _videoHeight < 16)
            return null;

        int x = (int)Math.Round(_cropNorm.X * _videoWidth);
        int y = (int)Math.Round(_cropNorm.Y * _videoHeight);
        int w = (int)Math.Round(_cropNorm.Width * _videoWidth);
        int h = (int)Math.Round(_cropNorm.Height * _videoHeight);
        return VideoCropRect.ClampToEven(x, y, w, h, _videoWidth, _videoHeight);
    }

    private void ResetCropState()
    {
        _cropModeActive = false;
        _cropNorm = new WpfRect(0, 0, 1, 1);
        if (BtnVideoCrop != null) BtnVideoCrop.IsChecked = false;
        if (CropOverlayCanvas != null) CropOverlayCanvas.Visibility = Visibility.Collapsed;
        if (CenterPlayOverlay != null && !_isPlaying) CenterPlayOverlay.Visibility = Visibility.Visible;
    }

    private void UpdateFileBadge()
    {
        long bytes = File.Exists(_videoPath) ? new FileInfo(_videoPath).Length : 0;
        string sizeStr = bytes < 1024 * 1024
            ? $"{bytes / 1024.0:0.0} KB"
            : $"{bytes / (1024.0 * 1024.0):0.00} MB";
        string name = Path.GetFileName(_videoPath);
        TitleFileMeta.Text = name;
        var crop = GetEffectiveCropRect();
        if (_videoWidth > 0 && _videoHeight > 0)
        {
            FileInfoBadge.Text = crop != null
                ? $"{_videoWidth}×{_videoHeight} → {crop.Width}×{crop.Height} • {sizeStr}"
                : $"{_videoWidth}×{_videoHeight} • {sizeStr}";
        }
        else
        {
            FileInfoBadge.Text = $"{name} • {sizeStr}";
        }
    }

    private void InitializeDuration(double seconds)
    {
        _durationSeconds = Math.Max(0.4, seconds);
        Timeline.Duration = _durationSeconds;
        TxtTotalTime.Text = FormatSec(_durationSeconds);
        UpdateReadouts();
    }

    private void OnPlayerPositionChanged(double currentSrcSec)
    {
        if (!_isPlaying) return;
        int segIdx = Math.Clamp(_playingSegmentIndex, 0, Math.Max(0, Timeline.Segments.Count - 1));
        Timeline.SetPlayheadFromSource(segIdx, currentSrcSec);
        TxtCurrentTime.Text = FormatSec(Timeline.CurrentTime);

        if (_playingSegmentIndex >= 0 && _playingSegmentIndex < Timeline.Segments.Count)
        {
            var curSeg = Timeline.Segments[_playingSegmentIndex];
            if (currentSrcSec >= curSeg.End - 0.03)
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
            _playingSegmentIndex = nextIdx;
            var seg = Timeline.Segments[nextIdx];
            Timeline.SetPlayheadFromSource(nextIdx, seg.Start);
            TxtCurrentTime.Text = FormatSec(Timeline.CurrentTime);
            _player.SetMuted(_userMuted || ChkMuteExport.IsChecked == true);
            _player.SetPlaybackSpeed(_playbackSpeed);
            _player.Play(seg.Start, seg.End);
            return;
        }

        _playingSegmentIndex = -1;
        PausePlayback();
        if (Timeline.Segments.Count > 0)
            SeekToVisibleTime(Timeline.IsMultiClipSequence ? 0 : Timeline.Segments[0].Start);
    }

    private void SeekToVisibleTime(double visibleSeconds)
    {
        double clamped = Math.Clamp(visibleSeconds, 0, Timeline.VisibleTimelineDuration);
        Timeline.CurrentTime = clamped;
        TxtCurrentTime.Text = FormatSec(clamped);
        var (_, srcSec) = Timeline.GetPlayheadSourcePosition();
        _player.RequestSeekFrame(srcSec);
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
            var (segIdx, srcPos) = Timeline.GetPlayheadSourcePosition();
            segIdx = Math.Clamp(segIdx, 0, Timeline.Segments.Count - 1);
            var seg = Timeline.Segments[segIdx];
            double startFrom = Math.Clamp(srcPos, seg.Start, seg.End);
            if (startFrom >= seg.End - 0.08)
            {
                // If sitting at the very end of the montage, restart cleanly from clip #1
                if (segIdx == Timeline.Segments.Count - 1)
                {
                    segIdx = 0;
                    seg = Timeline.Segments[0];
                    startFrom = seg.Start;
                }
                else
                {
                    segIdx++;
                    seg = Timeline.Segments[segIdx];
                    startFrom = seg.Start;
                }
            }

            _playingSegmentIndex = segIdx;
            Timeline.SetPlayheadFromSource(segIdx, startFrom);
            TxtCurrentTime.Text = FormatSec(Timeline.CurrentTime);
            SetPlayingVisual(true);
            _player.SetMuted(_userMuted || ChkMuteExport.IsChecked == true);
            _player.SetPlaybackSpeed(_playbackSpeed);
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
        CenterPlayOverlay.Visibility = (playing || _cropModeActive) ? Visibility.Collapsed : Visibility.Visible;
        string iconKey = playing ? "IconPause" : "IconPlay";
        if (TryFindResource(iconKey) is Geometry pGeo)
            PlayPauseIcon.Data = pGeo;
    }

    private void BtnPlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayPause();

    // ==================== INTERACTIVE VIDEO CROP OVERLAY ====================

    private WpfRect GetRenderedVideoRect()
    {
        double gw = VideoTheaterGrid.ActualWidth;
        double gh = VideoTheaterGrid.ActualHeight;
        if (gw <= 2 || gh <= 2 || _videoWidth <= 0 || _videoHeight <= 0)
            return new WpfRect(0, 0, Math.Max(1, gw), Math.Max(1, gh));

        double videoAspect = (double)_videoWidth / _videoHeight;
        double gridAspect = gw / gh;
        double rw, rh, rx, ry;
        if (videoAspect > gridAspect)
        {
            rw = gw;
            rh = gw / videoAspect;
            rx = 0;
            ry = (gh - rh) * 0.5;
        }
        else
        {
            rh = gh;
            rw = gh * videoAspect;
            rx = (gw - rw) * 0.5;
            ry = 0;
        }
        return new WpfRect(rx, ry, rw, rh);
    }

    private void BtnVideoCrop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _cropModeActive = BtnVideoCrop.IsChecked == true;
        if (_cropModeActive)
        {
            if (_cropNorm.Width >= 0.99 && _cropNorm.Height >= 0.99)
                _cropNorm = new WpfRect(0.10, 0.10, 0.80, 0.80);
            CropOverlayCanvas.Visibility = Visibility.Visible;
            CenterPlayOverlay.Visibility = Visibility.Collapsed;
            UpdateCropVisuals();
        }
        else
        {
            _cropNorm = new WpfRect(0, 0, 1, 1);
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            VideoTheaterBorder.Cursor = WpfCursors.Hand;
            if (!_isPlaying) CenterPlayOverlay.Visibility = Visibility.Visible;
        }

        UpdateFileBadge();
        UpdateReadouts();
    }

    private void VideoTheater_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_cropModeActive)
            UpdateCropVisuals();
    }

    private void UpdateCropVisuals()
    {
        if (!_cropModeActive || VideoTheaterGrid.ActualWidth <= 2) return;

        var vidRect = GetRenderedVideoRect();
        double cx = vidRect.X + _cropNorm.X * vidRect.Width;
        double cy = vidRect.Y + _cropNorm.Y * vidRect.Height;
        double cw = Math.Max(16, _cropNorm.Width * vidRect.Width);
        double ch = Math.Max(16, _cropNorm.Height * vidRect.Height);
        var box = new WpfRect(cx, cy, cw, ch);

        var full = new RectangleGeometry(new WpfRect(0, 0, VideoTheaterGrid.ActualWidth, VideoTheaterGrid.ActualHeight));
        var hole = new RectangleGeometry(box);
        var combined = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
        combined.Freeze();
        CropDimPath.Data = combined;

        Canvas.SetLeft(CropBoxBorder, box.X);
        Canvas.SetTop(CropBoxBorder, box.Y);
        CropBoxBorder.Width = box.Width;
        CropBoxBorder.Height = box.Height;

        PlaceHandle(HandleTL, box.Left, box.Top);
        PlaceHandle(HandleT, box.Left + box.Width * 0.5, box.Top);
        PlaceHandle(HandleTR, box.Right, box.Top);
        PlaceHandle(HandleR, box.Right, box.Top + box.Height * 0.5);
        PlaceHandle(HandleBR, box.Right, box.Bottom);
        PlaceHandle(HandleB, box.Left + box.Width * 0.5, box.Bottom);
        PlaceHandle(HandleBL, box.Left, box.Bottom);
        PlaceHandle(HandleL, box.Left, box.Top + box.Height * 0.5);

        var cropPx = GetEffectiveCropRect();
        int pxW = cropPx?.Width ?? _videoWidth;
        int pxH = cropPx?.Height ?? _videoHeight;
        CropSizeText.Text = $"{pxW} × {pxH}";
        CropSizeBadge.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = CropSizeBadge.DesiredSize.Width;
        double bh = CropSizeBadge.DesiredSize.Height;
        double badgeX = Math.Clamp(box.Left + 8, 6, Math.Max(6, VideoTheaterGrid.ActualWidth - bw - 6));
        double badgeY = box.Top >= bh + 10 ? box.Top - bh - 6 : box.Top + 8;
        Canvas.SetLeft(CropSizeBadge, badgeX);
        Canvas.SetTop(CropSizeBadge, badgeY);
    }

    private static void PlaceHandle(FrameworkElement el, double cx, double cy)
    {
        Canvas.SetLeft(el, cx - el.Width * 0.5);
        Canvas.SetTop(el, cy - el.Height * 0.5);
    }

    private CropDragMode HitTestCropHandle(WpfPoint pt)
    {
        var vidRect = GetRenderedVideoRect();
        var box = new WpfRect(
            vidRect.X + _cropNorm.X * vidRect.Width,
            vidRect.Y + _cropNorm.Y * vidRect.Height,
            _cropNorm.Width * vidRect.Width,
            _cropNorm.Height * vidRect.Height);

        const double tol = 11.0;
        bool nearL = Math.Abs(pt.X - box.Left) <= tol;
        bool nearR = Math.Abs(pt.X - box.Right) <= tol;
        bool nearT = Math.Abs(pt.Y - box.Top) <= tol;
        bool nearB = Math.Abs(pt.Y - box.Bottom) <= tol;

        if (nearL && nearT) return CropDragMode.TL;
        if (nearR && nearT) return CropDragMode.TR;
        if (nearR && nearB) return CropDragMode.BR;
        if (nearL && nearB) return CropDragMode.BL;
        if (nearT && pt.X >= box.Left && pt.X <= box.Right) return CropDragMode.T;
        if (nearB && pt.X >= box.Left && pt.X <= box.Right) return CropDragMode.B;
        if (nearL && pt.Y >= box.Top && pt.Y <= box.Bottom) return CropDragMode.L;
        if (nearR && pt.Y >= box.Top && pt.Y <= box.Bottom) return CropDragMode.R;
        if (box.Contains(pt)) return CropDragMode.Move;
        return CropDragMode.None;
    }

    private void VideoSurface_MouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (_busy) return;
        _dragMovedSignificantly = false;
        if (!_cropModeActive) return;

        var pt = e.GetPosition(VideoTheaterGrid);
        var mode = HitTestCropHandle(pt);
        if (mode != CropDragMode.None)
        {
            _cropDrag = mode;
            _cropDragStart = pt;
            _cropOrigNorm = _cropNorm;
            VideoTheaterBorder.CaptureMouse();
            e.Handled = true;
        }
    }

    private void VideoSurface_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_cropModeActive) return;
        var pt = e.GetPosition(VideoTheaterGrid);

        if (_cropDrag == CropDragMode.None)
        {
            VideoTheaterBorder.Cursor = HitTestCropHandle(pt) switch
            {
                CropDragMode.TL or CropDragMode.BR => WpfCursors.SizeNWSE,
                CropDragMode.TR or CropDragMode.BL => WpfCursors.SizeNESW,
                CropDragMode.T or CropDragMode.B => WpfCursors.SizeNS,
                CropDragMode.L or CropDragMode.R => WpfCursors.SizeWE,
                CropDragMode.Move => WpfCursors.SizeAll,
                _ => WpfCursors.Arrow
            };
            return;
        }

        var vidRect = GetRenderedVideoRect();
        if (vidRect.Width <= 4 || vidRect.Height <= 4) return;

        double dx = (pt.X - _cropDragStart.X) / vidRect.Width;
        double dy = (pt.Y - _cropDragStart.Y) / vidRect.Height;
        if (Math.Abs(pt.X - _cropDragStart.X) > 3 || Math.Abs(pt.Y - _cropDragStart.Y) > 3)
            _dragMovedSignificantly = true;

        const double minNorm = 0.08;
        double l = _cropOrigNorm.Left;
        double t = _cropOrigNorm.Top;
        double r = _cropOrigNorm.Right;
        double b = _cropOrigNorm.Bottom;

        switch (_cropDrag)
        {
            case CropDragMode.Move:
            {
                double w = _cropOrigNorm.Width;
                double h = _cropOrigNorm.Height;
                l = Math.Clamp(_cropOrigNorm.X + dx, 0, 1 - w);
                t = Math.Clamp(_cropOrigNorm.Y + dy, 0, 1 - h);
                r = l + w;
                b = t + h;
                break;
            }
            case CropDragMode.TL:
                l = Math.Clamp(l + dx, 0, r - minNorm);
                t = Math.Clamp(t + dy, 0, b - minNorm);
                break;
            case CropDragMode.T:
                t = Math.Clamp(t + dy, 0, b - minNorm);
                break;
            case CropDragMode.TR:
                r = Math.Clamp(r + dx, l + minNorm, 1);
                t = Math.Clamp(t + dy, 0, b - minNorm);
                break;
            case CropDragMode.R:
                r = Math.Clamp(r + dx, l + minNorm, 1);
                break;
            case CropDragMode.BR:
                r = Math.Clamp(r + dx, l + minNorm, 1);
                b = Math.Clamp(b + dy, t + minNorm, 1);
                break;
            case CropDragMode.B:
                b = Math.Clamp(b + dy, t + minNorm, 1);
                break;
            case CropDragMode.BL:
                l = Math.Clamp(l + dx, 0, r - minNorm);
                b = Math.Clamp(b + dy, t + minNorm, 1);
                break;
            case CropDragMode.L:
                l = Math.Clamp(l + dx, 0, r - minNorm);
                break;
        }

        _cropNorm = new WpfRect(l, t, Math.Max(minNorm, r - l), Math.Max(minNorm, b - t));
        UpdateCropVisuals();
        UpdateFileBadge();
        UpdateReadouts();
    }

    private void VideoSurface_MouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_cropDrag != CropDragMode.None)
        {
            _cropDrag = CropDragMode.None;
            if (VideoTheaterBorder.IsMouseCaptured)
                VideoTheaterBorder.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (!_cropModeActive && !_dragMovedSignificantly)
        {
            TogglePlayPause();
        }
    }

    // ==================== SPEED, MUTE & FRAME EXTRACTION ====================

    private void ComboSpeed_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (ComboSpeed.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out double spd))
        {
            _playbackSpeed = Math.Clamp(spd, 0.5, 2.0);
            _player.SetPlaybackSpeed(_playbackSpeed);
            PersistVideoEditorOptions();
            if (_isPlaying)
            {
                double cur = Timeline.CurrentTime;
                PausePlayback();
                Timeline.CurrentTime = cur;
                TogglePlayPause();
            }
            UpdateReadouts();
        }
    }

    private void ChkFastCopy_Click(object sender, RoutedEventArgs e)
    {
        PersistVideoEditorOptions();
    }

    private void ChkMuteExport_Click(object sender, RoutedEventArgs e)
    {
        _player.SetMuted(_userMuted || ChkMuteExport.IsChecked == true);
        PersistVideoEditorOptions();
        UpdateReadouts();
    }

    private void PersistVideoEditorOptions()
    {
        if (_settings?.RememberVideoEditorOptions != true) return;
        _settings.VideoTrimFastCopy = ChkFastCopy.IsChecked == true;
        _settings.VideoTrimMuteExport = ChkMuteExport.IsChecked == true;
        _settings.VideoTrimSpeed = _playbackSpeed;
        _onSaveSettings?.Invoke();
    }

    private async void BtnSaveFrame_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return;

        PausePlayback();
        var (_, ts) = Timeline.GetPlayheadSourcePosition();
        var crop = GetEffectiveCropRect();

        BtnSaveFrame.IsEnabled = false;
        try
        {
            var bmp = await MediaCompressionService.ExtractExactFrameAsync(ffmpegPath, _videoPath, ts, crop);
            if (bmp == null) return;

            ImageExportService.CopyToClipboard(bmp);

            string baseName = $"{Path.GetFileNameWithoutExtension(_videoPath)}_frame_{ts:0.0}s".Replace('.', '_');
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = _loc["VideoTrimSaveFrameBtn"],
                Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg",
                FileName = baseName + ".png",
                InitialDirectory = Path.GetDirectoryName(_videoPath) ?? AppSettings.GetDefaultScreenshotsFolder(),
                AddExtension = true
            };

            if (dlg.ShowDialog(this) == true)
            {
                var fmt = ImageExportService.FormatFromExtension(dlg.FileName);
                ImageExportService.SaveToFile(bmp, dlg.FileName, fmt);
                ProgressPanel.Visibility = Visibility.Visible;
                ProgressFill.Width = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 760;
                StatusText.Text = $"✓ {_loc["VideoTrimFrameSaved"]}: {Path.GetFileName(dlg.FileName)}";
            }
        }
        finally
        {
            BtnSaveFrame.IsEnabled = true;
        }
    }

    private async void BtnFrameToEditor_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return;

        PausePlayback();
        BtnFrameToEditor.IsEnabled = false;
        try
        {
            var (_, srcTs) = Timeline.GetPlayheadSourcePosition();
            var bmp = await MediaCompressionService.ExtractExactFrameAsync(
                ffmpegPath, _videoPath, srcTs, GetEffectiveCropRect());
            if (bmp != null)
            {
                _onOpenFrameInEditor?.Invoke(bmp);
            }
        }
        finally
        {
            BtnFrameToEditor.IsEnabled = true;
        }
    }

    private void BtnStepBack_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) PausePlayback();
        SeekToVisibleTime(Timeline.CurrentTime - 0.1);
    }

    private void BtnStepForward_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) PausePlayback();
        SeekToVisibleTime(Timeline.CurrentTime + 0.1);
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

    private void BtnTimelineZoomOut_Click(object sender, RoutedEventArgs e)
    {
        Timeline.ZoomBy(0.75);
    }

    private void BtnTimelineZoomIn_Click(object sender, RoutedEventArgs e)
    {
        Timeline.ZoomBy(1.35);
    }

    private void BtnTimelineZoomReset_Click(object sender, RoutedEventArgs e)
    {
        Timeline.ResetZoom();
    }

    private void UpdateTimelineZoomUi(double zoom)
    {
        if (BtnTimelineZoomReset == null) return;
        BtnTimelineZoomReset.Content = Math.Abs(zoom - Math.Round(zoom)) < 0.08
            ? $"{Math.Round(zoom):0}×"
            : $"{zoom:0.0}×";
        BtnTimelineZoomOut.IsEnabled = zoom > 1.02;
        BtnTimelineZoomIn.IsEnabled = zoom < 7.95;
    }

    private void BtnResetCuts_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_isPlaying) PausePlayback();
        Timeline.ResetAllCuts();
        Timeline.ResetZoom();
        ResetCropState();
        _playbackSpeed = 1.0;
        ComboSpeed.SelectedIndex = 1;
        ChkMuteExport.IsChecked = false;
        _player.SetMuted(_userMuted);
        _player.SetPlaybackSpeed(1.0);
        UpdateFileBadge();
        UpdateReadouts();
    }

    private void BtnMute_Click(object sender, RoutedEventArgs e)
    {
        _userMuted = !_userMuted;
        _player.SetMuted(_userMuted || ChkMuteExport.IsChecked == true);
        string key = _userMuted ? "IconVolumeOff" : "IconVolumeOn";
        if (TryFindResource(key) is Geometry geo)
            MuteIcon.Data = geo;
    }

    private void UpdateReadouts()
    {
        if (TxtTrimRange == null || TxtClipDuration == null) return;

        TxtTotalTime.Text = FormatSec(Timeline.VisibleTimelineDuration);
        TxtCurrentTime.Text = FormatSec(Timeline.CurrentTime);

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

        double totalKept = Math.Max(0.2, Timeline.TotalKeptDuration / _playbackSpeed);
        TxtClipDuration.Text = Math.Abs(_playbackSpeed - 1.0) > 0.01
            ? $"{FormatSec(totalKept)} ({_playbackSpeed:0.#}×)"
            : FormatSec(totalKept);

        bool canFastCopy = segCount == 1
            && GetEffectiveCropRect() == null
            && Math.Abs(_playbackSpeed - 1.0) < 0.01
            && ChkMuteExport?.IsChecked != true;

        if (ChkFastCopy != null)
        {
            ChkFastCopy.IsEnabled = canFastCopy;
            ChkFastCopy.Opacity = canFastCopy ? 1.0 : 0.45;
        }

        UpdateToolbarButtonStates();
    }

    private void UpdateToolbarButtonStates()
    {
        if (BtnSplit == null) return;
        bool hasAnyEdit = Timeline.HasCustomEdits
            || GetEffectiveCropRect() != null
            || Math.Abs(_playbackSpeed - 1.0) > 0.01
            || ChkMuteExport?.IsChecked == true;
        BtnSplit.IsEnabled = !_busy && Timeline.CanSplitAtCurrentTime();
        BtnDeleteSegment.IsEnabled = !_busy && Timeline.CanDeleteSelected;
        BtnUndoCut.IsEnabled = !_busy && Timeline.CanUndo;
        BtnResetCuts.IsEnabled = !_busy && hasAnyEdit;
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
        BtnSaveFrame.IsEnabled = false;
        BtnFrameToEditor.IsEnabled = false;
        UpdateToolbarButtonStates();
        ProgressPanel.Visibility = Visibility.Visible;
        StatusText.Text = _loc["VideoTrimWorking"];
        ProgressFill.Width = 0;

        bool overwrite = ChkOverwrite.IsChecked == true;
        bool fastCopy = ChkFastCopy.IsChecked == true;
        bool muteExport = ChkMuteExport.IsChecked == true;
        var crop = GetEffectiveCropRect();
        double speed = _playbackSpeed;
        var segmentsSnapshot = Timeline.Segments.ToList();
        double finalDur = Math.Max(0.2, segmentsSnapshot.Sum(s => s.Duration) / speed);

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

            var exportOpts = new VideoEditExportOptions(
                Segments: segmentsSnapshot,
                HasAudio: _hasAudio,
                FastStreamCopy: fastCopy,
                Crop: crop,
                Speed: speed,
                MuteAudio: muteExport,
                HardwareEncoder: _settings?.VideoHardwareEncoder ?? VideoHardwareEncoder.Auto);

            var res = await MediaCompressionService.ExportEditedVideoAsync(
                ffmpegPath, _videoPath, exportOpts, targetOut, progress, _trimCts.Token);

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
            BtnSaveFrame.IsEnabled = true;
            BtnFrameToEditor.IsEnabled = true;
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
        if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            Timeline.ZoomBy(1.35);
            e.Handled = true;
            return;
        }
        if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            Timeline.ZoomBy(0.75);
            e.Handled = true;
            return;
        }
        if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            Timeline.ResetZoom();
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
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && Timeline.IsMultiClipSequence)
                    Timeline.MoveSegment(Timeline.SelectedSegmentIndex, Timeline.SelectedSegmentIndex - 1);
                else
                    SeekToVisibleTime(Timeline.CurrentTime - (shift ? 1.0 : 0.1));
                e.Handled = true;
                break;
            case Key.Right:
                if (_isPlaying) PausePlayback();
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && Timeline.IsMultiClipSequence)
                    Timeline.MoveSegment(Timeline.SelectedSegmentIndex, Timeline.SelectedSegmentIndex + 1);
                else
                    SeekToVisibleTime(Timeline.CurrentTime + (shift ? 1.0 : 0.1));
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }
}