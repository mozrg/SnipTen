using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfCursors = System.Windows.Input.Cursors;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Controls;

/// <summary>
/// Non-linear video editor (NLE) timeline control with a calibrated time ruler,
/// filmstrip thumbnail track, draggable In/Out trim brackets, dimmed cut-off zones,
/// draggable range sliding, live playhead scrubbing, and floating handle timecodes.
/// </summary>
public sealed class VideoTimelineControl : FrameworkElement
{
    private enum DragMode
    {
        None,
        Playhead,
        TrimIn,
        TrimOut,
        MoveRange
    }

    private const double HorizontalPad = 14.0;
    private const double RulerHeight = 24.0;
    private const double TrackTop = 28.0;
    private const double TrackHeight = 64.0;
    private const double HandleWidth = 14.0;
    private const double MinClipSeconds = 0.2;

    private double _duration = 10.0;
    private double _startTime = 0.0;
    private double _endTime = 10.0;
    private double _currentTime = 0.0;
    private IReadOnlyList<BitmapSource> _thumbnails = [];

    private DragMode _dragMode = DragMode.None;
    private DragMode _hoverMode = DragMode.None;
    private double _dragAnchorTime;
    private double _dragOrigStart;
    private double _dragOrigEnd;

    public double Duration
    {
        get => _duration;
        set
        {
            _duration = Math.Max(0.3, value);
            _startTime = Math.Clamp(_startTime, 0, Math.Max(0, _duration - MinClipSeconds));
            _endTime = Math.Clamp(_endTime, _startTime + MinClipSeconds, _duration);
            _currentTime = Math.Clamp(_currentTime, 0, _duration);
            InvalidateVisual();
        }
    }

    public double StartTime
    {
        get => _startTime;
        set
        {
            _startTime = Math.Clamp(value, 0, Math.Max(0, _endTime - MinClipSeconds));
            InvalidateVisual();
        }
    }

    public double EndTime
    {
        get => _endTime;
        set
        {
            _endTime = Math.Clamp(value, Math.Min(_duration, _startTime + MinClipSeconds), _duration);
            InvalidateVisual();
        }
    }

    public double CurrentTime
    {
        get => _currentTime;
        set
        {
            _currentTime = Math.Clamp(value, 0, _duration);
            InvalidateVisual();
        }
    }

    public IReadOnlyList<BitmapSource> Thumbnails
    {
        get => _thumbnails;
        set
        {
            _thumbnails = value ?? [];
            InvalidateVisual();
        }
    }

    public event Action<double, double>? TrimRangeChanged;
    public event Action<double>? SeekRequested;
    public event Action? InteractionStarted;

    public VideoTimelineControl()
    {
        Height = TrackTop + TrackHeight + 12;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = false;
    }

    private double TrackLeft => HorizontalPad;
    private double TrackWidth => Math.Max(60.0, ActualWidth - HorizontalPad * 2.0);
    private double TrackRight => TrackLeft + TrackWidth;
    private double TrackBottom => TrackTop + TrackHeight;

    private double TimeToX(double sec)
    {
        if (_duration <= 0.001) return TrackLeft;
        return TrackLeft + Math.Clamp(sec / _duration, 0.0, 1.0) * TrackWidth;
    }

    private double XToTime(double x)
    {
        if (TrackWidth <= 1.0) return 0;
        double frac = Math.Clamp((x - TrackLeft) / TrackWidth, 0.0, 1.0);
        return frac * _duration;
    }

    private DragMode HitTest(WpfPoint pt)
    {
        double inX = TimeToX(_startTime);
        double outX = TimeToX(_endTime);
        double playX = TimeToX(_currentTime);

        // Priority 1: Playhead cap in the ruler
        if (pt.Y <= TrackTop + 2 && Math.Abs(pt.X - playX) <= 11)
            return DragMode.Playhead;

        // Priority 2: In & Out chunky NLE trim handles
        if (pt.Y >= TrackTop - 4 && pt.Y <= TrackBottom + 4)
        {
            var inRect = new WpfRect(inX - HandleWidth, TrackTop - 3, HandleWidth + 4, TrackHeight + 6);
            var outRect = new WpfRect(outX - 4, TrackTop - 3, HandleWidth + 4, TrackHeight + 6);
            bool hitIn = inRect.Contains(pt);
            bool hitOut = outRect.Contains(pt);

            if (hitIn && hitOut)
                return Math.Abs(pt.X - inX) <= Math.Abs(pt.X - outX) ? DragMode.TrimIn : DragMode.TrimOut;
            if (hitIn) return DragMode.TrimIn;
            if (hitOut) return DragMode.TrimOut;

            // Grabbing the top or bottom accent rail slides the entire trimmed selection window!
            bool onRail = pt.X > inX + 4 && pt.X < outX - 4 &&
                          (Math.Abs(pt.Y - TrackTop) <= 8 || Math.Abs(pt.Y - TrackBottom) <= 8);
            if (onRail && (_endTime - _startTime) < _duration - 0.05)
                return DragMode.MoveRange;
        }

        // Priority 3: Clicking anywhere on ruler or track scrubs the playhead immediately
        if (pt.Y >= 0 && pt.Y <= TrackBottom + 6)
            return DragMode.Playhead;

        return DragMode.None;
    }

    protected override void OnMouseLeftButtonDown(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pt = e.GetPosition(this);
        var mode = HitTest(pt);
        if (mode == DragMode.None) return;

        _dragMode = mode;
        _dragAnchorTime = XToTime(pt.X);
        _dragOrigStart = _startTime;
        _dragOrigEnd = _endTime;

        InteractionStarted?.Invoke();
        CaptureMouse();

        if (_dragMode == DragMode.Playhead)
        {
            _currentTime = _dragAnchorTime;
            SeekRequested?.Invoke(_currentTime);
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(WpfMouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = e.GetPosition(this);

        if (_dragMode != DragMode.None && IsMouseCaptured)
        {
            double t = XToTime(pt.X);

            switch (_dragMode)
            {
                case DragMode.Playhead:
                    _currentTime = Math.Clamp(t, 0, _duration);
                    SeekRequested?.Invoke(_currentTime);
                    break;

                case DragMode.TrimIn:
                    _startTime = Math.Clamp(t, 0, Math.Max(0, _endTime - MinClipSeconds));
                    _currentTime = _startTime;
                    TrimRangeChanged?.Invoke(_startTime, _endTime);
                    SeekRequested?.Invoke(_currentTime);
                    break;

                case DragMode.TrimOut:
                    _endTime = Math.Clamp(t, Math.Min(_duration, _startTime + MinClipSeconds), _duration);
                    _currentTime = _endTime;
                    TrimRangeChanged?.Invoke(_startTime, _endTime);
                    SeekRequested?.Invoke(_currentTime);
                    break;

                case DragMode.MoveRange:
                {
                    double dt = t - _dragAnchorTime;
                    double span = _dragOrigEnd - _dragOrigStart;
                    double nextStart = Math.Clamp(_dragOrigStart + dt, 0, Math.Max(0, _duration - span));
                    _startTime = nextStart;
                    _endTime = nextStart + span;
                    _currentTime = Math.Clamp(_currentTime, _startTime, _endTime);
                    TrimRangeChanged?.Invoke(_startTime, _endTime);
                    SeekRequested?.Invoke(_currentTime);
                    break;
                }
            }

            InvalidateVisual();
            return;
        }

        var hovered = HitTest(pt);
        if (hovered != _hoverMode)
        {
            _hoverMode = hovered;
            Cursor = hovered switch
            {
                DragMode.TrimIn or DragMode.TrimOut => WpfCursors.SizeWE,
                DragMode.MoveRange => WpfCursors.SizeAll,
                DragMode.Playhead => WpfCursors.Hand,
                _ => WpfCursors.Arrow
            };
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(WpfMouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragMode == DragMode.None && _hoverMode != DragMode.None)
        {
            _hoverMode = DragMode.None;
            Cursor = WpfCursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 80) return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var accentBrush = TryFindResource("AccentBrush") as System.Windows.Media.Brush
                          ?? new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
        var textSecBrush = TryFindResource("TextSecondaryBrush") as System.Windows.Media.Brush
                           ?? new SolidColorBrush(MediaColor.FromRgb(0x9E, 0xA6, 0xB8));

        // 1. Calibrated Time Ruler
        DrawTimeRuler(dc, dpi, textSecBrush);

        // 2. Filmstrip Track Background + Rounded Clip
        var trackRect = new WpfRect(TrackLeft, TrackTop, TrackWidth, TrackHeight);
        var trackClip = new RectangleGeometry(trackRect, 7, 7);

        var trackBgBrush = new SolidColorBrush(MediaColor.FromRgb(0x11, 0x13, 0x1A));
        trackBgBrush.Freeze();
        var trackBorderPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), 1.0);
        trackBorderPen.Freeze();
        dc.DrawRoundedRectangle(trackBgBrush, trackBorderPen, trackRect, 7, 7);

        dc.PushClip(trackClip);
        DrawFilmstrip(dc, trackRect);

        // 3. Dimmed Cut-Off Regions (Left of In, Right of Out)
        double inX = TimeToX(_startTime);
        double outX = TimeToX(_endTime);
        var cutScrim = new SolidColorBrush(MediaColor.FromArgb(0xBA, 0x07, 0x09, 0x0E));
        cutScrim.Freeze();
        if (inX > TrackLeft)
            dc.DrawRectangle(cutScrim, null, new WpfRect(TrackLeft, TrackTop, inX - TrackLeft, TrackHeight));
        if (outX < TrackRight)
            dc.DrawRectangle(cutScrim, null, new WpfRect(outX, TrackTop, TrackRight - outX, TrackHeight));
        dc.Pop();

        // 4. Active Kept-Range NLE Selection Frame + Chunky In/Out Trim Handles
        DrawSelectionFrameAndHandles(dc, inX, outX, accentBrush);

        // 5. Playhead Needle + Editorial Cap
        double playX = TimeToX(_currentTime);
        DrawPlayhead(dc, playX);

        // 6. Floating Precision Timecode Pill while actively dragging a handle or playhead
        if (_dragMode != DragMode.None)
        {
            double pillX = _dragMode switch
            {
                DragMode.TrimIn => inX,
                DragMode.TrimOut => outX,
                DragMode.MoveRange => (inX + outX) * 0.5,
                _ => playX
            };
            string pillLabel = _dragMode == DragMode.MoveRange
                ? $"{FormatShort(_startTime)} — {FormatShort(_endTime)}"
                : FormatShort(_dragMode == DragMode.TrimIn ? _startTime : _dragMode == DragMode.TrimOut ? _endTime : _currentTime);
            DrawFloatingTimePill(dc, dpi, pillX, pillLabel);
        }
    }

    private void DrawTimeRuler(DrawingContext dc, double dpi, System.Windows.Media.Brush labelBrush)
    {
        double majorStep = ChooseMajorStep(_duration, TrackWidth);
        double minorStep = majorStep / 5.0;

        var minorPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x36, 0xFF, 0xFF, 0xFF)), 1.0);
        var majorPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x6E, 0xFF, 0xFF, 0xFF)), 1.0);
        minorPen.Freeze();
        majorPen.Freeze();

        var typeface = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        int minorCount = (int)Math.Floor(_duration / minorStep) + 1;
        for (int i = 0; i <= minorCount; i++)
        {
            double t = i * minorStep;
            if (t > _duration + 0.001) break;
            double x = Math.Round(TimeToX(t)) + 0.5;
            bool isMajor = (i % 5) == 0;

            double tickTop = isMajor ? RulerHeight - 9 : RulerHeight - 4;
            dc.DrawLine(isMajor ? majorPen : minorPen, new WpfPoint(x, tickTop), new WpfPoint(x, RulerHeight));

            if (isMajor)
            {
                string txt = FormatRulerLabel(t, majorStep < 1.0);
                var ft = new FormattedText(txt, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10.5, labelBrush, dpi);
                double tx = Math.Clamp(x - ft.Width * 0.5, TrackLeft, TrackRight - ft.Width);
                dc.DrawText(ft, new WpfPoint(tx, 2));
            }
        }
    }

    private void DrawFilmstrip(DrawingContext dc, WpfRect trackRect)
    {
        if (_thumbnails.Count > 0)
        {
            double cellW = trackRect.Width / _thumbnails.Count;
            for (int i = 0; i < _thumbnails.Count; i++)
            {
                var cell = new WpfRect(trackRect.X + i * cellW, trackRect.Y, cellW + 0.6, trackRect.Height);
                dc.DrawImage(_thumbnails[i], cell);
            }

            // Subtle dark vignette for legibility of playhead
            var sheen = new LinearGradientBrush(
                MediaColor.FromArgb(0x28, 0x00, 0x00, 0x00),
                MediaColor.FromArgb(0x18, 0x00, 0x00, 0x00),
                90);
            sheen.Freeze();
            dc.DrawRectangle(sheen, null, trackRect);
        }
        else
        {
            // Clean NLE video strip placeholder while thumbnails extract
            var grad = new LinearGradientBrush(
                MediaColor.FromRgb(0x1B, 0x20, 0x30),
                MediaColor.FromRgb(0x15, 0x18, 0x24),
                90);
            grad.Freeze();
            dc.DrawRectangle(grad, null, trackRect);

            var divPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x16, 0xFF, 0xFF, 0xFF)), 1.0);
            divPen.Freeze();
            int slots = 10;
            double sw = trackRect.Width / slots;
            for (int i = 1; i < slots; i++)
            {
                double sx = Math.Round(trackRect.X + i * sw) + 0.5;
                dc.DrawLine(divPen, new WpfPoint(sx, trackRect.Top + 6), new WpfPoint(sx, trackRect.Bottom - 6));
            }
        }
    }

    private void DrawSelectionFrameAndHandles(DrawingContext dc, double inX, double outX, System.Windows.Media.Brush accentBrush)
    {
        double railH = 3.0;
        double selW = Math.Max(0, outX - inX);

        // Top & bottom selection rails
        dc.DrawRectangle(accentBrush, null, new WpfRect(inX, TrackTop, selW, railH));
        dc.DrawRectangle(accentBrush, null, new WpfRect(inX, TrackBottom - railH, selW, railH));

        // Left (In) trim handle pill
        bool inActive = _dragMode == DragMode.TrimIn || _hoverMode == DragMode.TrimIn;
        DrawTrimHandle(dc, new WpfRect(inX - HandleWidth, TrackTop, HandleWidth, TrackHeight), isLeft: true, accentBrush, inActive);

        // Right (Out) trim handle pill
        bool outActive = _dragMode == DragMode.TrimOut || _hoverMode == DragMode.TrimOut;
        DrawTrimHandle(dc, new WpfRect(outX, TrackTop, HandleWidth, TrackHeight), isLeft: false, accentBrush, outActive);
    }

    private static void DrawTrimHandle(DrawingContext dc, WpfRect rect, bool isLeft, System.Windows.Media.Brush accentBrush, bool active)
    {
        var fill = active
            ? new SolidColorBrush(MediaColor.FromRgb(0x88, 0xDC, 0xFF))
            : accentBrush;

        // Outer rounded edge, flat inner edge flush against the video frame
        var geo = new StreamGeometry();
        double r = 6.0;
        using (var ctx = geo.Open())
        {
            if (isLeft)
            {
                ctx.BeginFigure(new WpfPoint(rect.Right, rect.Top), true, true);
                ctx.LineTo(new WpfPoint(rect.Left + r, rect.Top), true, false);
                ctx.ArcTo(new WpfPoint(rect.Left, rect.Top + r), new System.Windows.Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                ctx.LineTo(new WpfPoint(rect.Left, rect.Bottom - r), true, false);
                ctx.ArcTo(new WpfPoint(rect.Left + r, rect.Bottom), new System.Windows.Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                ctx.LineTo(new WpfPoint(rect.Right, rect.Bottom), true, false);
            }
            else
            {
                ctx.BeginFigure(new WpfPoint(rect.Left, rect.Top), true, true);
                ctx.LineTo(new WpfPoint(rect.Right - r, rect.Top), true, false);
                ctx.ArcTo(new WpfPoint(rect.Right, rect.Top + r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new WpfPoint(rect.Right, rect.Bottom - r), true, false);
                ctx.ArcTo(new WpfPoint(rect.Right - r, rect.Bottom), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new WpfPoint(rect.Left, rect.Bottom), true, false);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(fill, null, geo);

        // Crisp dark vertical grip bars inside the handle
        var gripPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0xC8, 0x0B, 0x0E, 0x14)), 1.6)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        gripPen.Freeze();
        double cx = rect.X + rect.Width * 0.5;
        double cy = rect.Y + rect.Height * 0.5;
        dc.DrawLine(gripPen, new WpfPoint(cx - 1.8, cy - 9), new WpfPoint(cx - 1.8, cy + 9));
        dc.DrawLine(gripPen, new WpfPoint(cx + 1.8, cy - 9), new WpfPoint(cx + 1.8, cy + 9));
    }

    private void DrawPlayhead(DrawingContext dc, double playX)
    {
        double x = Math.Round(playX) + 0.5;

        // Shadow behind needle so it reads over white video frames too
        var shadowPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x90, 0x00, 0x00, 0x00)), 4.0);
        var needlePen = new MediaPen(WpfBrushes.White, 2.0);
        shadowPen.Freeze();
        needlePen.Freeze();

        dc.DrawLine(shadowPen, new WpfPoint(x, RulerHeight - 4), new WpfPoint(x, TrackBottom + 5));
        dc.DrawLine(needlePen, new WpfPoint(x, RulerHeight - 4), new WpfPoint(x, TrackBottom + 5));

        // Editorial red pentagon playhead cap sitting cleanly on the ruler
        var cap = new StreamGeometry();
        using (var ctx = cap.Open())
        {
            ctx.BeginFigure(new WpfPoint(x - 6, RulerHeight - 13), true, true);
            ctx.LineTo(new WpfPoint(x + 6, RulerHeight - 13), true, false);
            ctx.LineTo(new WpfPoint(x + 6, RulerHeight - 6), true, false);
            ctx.LineTo(new WpfPoint(x, RulerHeight), true, false);
            ctx.LineTo(new WpfPoint(x - 6, RulerHeight - 6), true, false);
        }
        cap.Freeze();
        var capFill = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44));
        capFill.Freeze();
        dc.DrawGeometry(capFill, new MediaPen(WpfBrushes.White, 1.0), cap);
    }

    private void DrawFloatingTimePill(DrawingContext dc, double dpi, double anchorX, string text)
    {
        var typeface = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 11.5, WpfBrushes.White, dpi);
        double w = ft.Width + 14;
        double h = ft.Height + 6;
        double x = Math.Clamp(anchorX - w * 0.5, 4, Math.Max(4, ActualWidth - w - 4));
        double y = -2;

        var bg = new SolidColorBrush(MediaColor.FromArgb(0xF2, 0x16, 0x19, 0x22));
        var border = new MediaPen(new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF)), 1.2);
        bg.Freeze();
        border.Freeze();

        dc.DrawRoundedRectangle(bg, border, new WpfRect(x, y, w, h), 5, 5);
        dc.DrawText(ft, new WpfPoint(x + 7, y + 3));
    }

    private static double ChooseMajorStep(double duration, double widthPx)
    {
        double[] steps = [0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600];
        double targetLabels = Math.Max(3.0, widthPx / 88.0);
        double ideal = duration / targetLabels;
        foreach (double s in steps)
        {
            if (s >= ideal) return s;
        }
        return steps[^1];
    }

    private static string FormatRulerLabel(double sec, bool showTenths)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        if (showTenths)
            return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}.{ts.Milliseconds / 100}";
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
    }

    private static string FormatShort(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 100}";
    }
}
