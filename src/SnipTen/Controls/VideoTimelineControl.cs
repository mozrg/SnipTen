using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Services;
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
/// Non-linear video editor (NLE) multi-segment timeline control:
/// - Calibrated timecode ruler + live playhead scrubbing
/// - Filmstrip thumbnail track across full video duration
/// - Razor Split at playhead (slice into multiple clips) + Delete segment (cut out middle sections!)
/// - Independent left/right edge trim handles + range sliding on ANY kept clip segment
/// - Undo stack + Reset all cuts + darkened diagonal hatch over deleted gaps
/// </summary>
public sealed class VideoTimelineControl : FrameworkElement
{
    private enum DragMode
    {
        None,
        Playhead,
        TrimSegStart,
        TrimSegEnd,
        MoveSegment
    }

    private const double HorizontalPad = 14.0;
    private const double RulerHeight = 24.0;
    private const double TrackTop = 28.0;
    private const double TrackHeight = 68.0;
    private const double HandleWidth = 12.0;
    private const double MinClipSeconds = 0.2;

    private double _duration = 10.0;
    private double _currentTime = 0.0;
    private IReadOnlyList<BitmapSource> _thumbnails = [];

    private readonly List<VideoClipSegment> _segments = [new(0.0, 10.0)];
    private readonly Stack<List<VideoClipSegment>> _undoStack = new();
    private int _selectedIndex;

    private DragMode _dragMode = DragMode.None;
    private DragMode _hoverMode = DragMode.None;
    private int _dragSegIndex = -1;
    private int _hoverSegIndex = -1;
    private double _dragAnchorTime;
    private VideoClipSegment _dragOrigSeg = new(0, 10);
    private List<VideoClipSegment>? _preDragSnapshot;

    public double Duration
    {
        get => _duration;
        set
        {
            _duration = Math.Max(0.3, value);
            _segments.Clear();
            _segments.Add(new VideoClipSegment(0.0, _duration));
            _undoStack.Clear();
            _selectedIndex = 0;
            _currentTime = Math.Clamp(_currentTime, 0, _duration);
            InvalidateVisual();
            SegmentsChanged?.Invoke();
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

    public IReadOnlyList<VideoClipSegment> Segments => _segments;
    public int SelectedSegmentIndex => Math.Clamp(_selectedIndex, 0, Math.Max(0, _segments.Count - 1));
    public VideoClipSegment SelectedSegment => _segments[SelectedSegmentIndex];
    public double TotalKeptDuration => _segments.Sum(s => s.Duration);
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanDeleteSelected => _segments.Count > 1;
    public bool HasCustomEdits => _segments.Count > 1
        || (_segments.Count == 1 && (_segments[0].Start > 0.05 || _segments[0].End < _duration - 0.05));

    public double StartTime
    {
        get => _segments.Count > 0 ? _segments[0].Start : 0;
        set => TrimSelectedStartTo(value);
    }

    public double EndTime
    {
        get => _segments.Count > 0 ? _segments[^1].End : _duration;
        set => TrimSelectedEndTo(value);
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

    public event Action? SegmentsChanged;
    public event Action<double>? SeekRequested;
    public event Action? InteractionStarted;

    public VideoTimelineControl()
    {
        Height = TrackTop + TrackHeight + 12;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = false;
    }

    public bool CanSplitAtCurrentTime()
    {
        return FindSegmentContaining(_currentTime, margin: MinClipSeconds) >= 0;
    }

    /// <summary>
    /// Razor tool: splits the kept clip segment under the playhead into two independent editable clips.
    /// </summary>
    public bool SplitAtCurrentTime()
    {
        int idx = FindSegmentContaining(_currentTime, margin: MinClipSeconds);
        if (idx < 0) return false;

        PushUndoSnapshot();
        var seg = _segments[idx];
        var left = new VideoClipSegment(seg.Start, _currentTime);
        var right = new VideoClipSegment(_currentTime, seg.End);
        _segments[idx] = left;
        _segments.Insert(idx + 1, right);
        _selectedIndex = idx + 1;

        InvalidateVisual();
        SegmentsChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Deletes the currently selected clip segment (creating a cut-out gap in the final video).
    /// </summary>
    public bool DeleteSelectedSegment()
    {
        if (_segments.Count <= 1) return false;
        int idx = SelectedSegmentIndex;

        PushUndoSnapshot();
        _segments.RemoveAt(idx);
        _selectedIndex = Math.Clamp(idx, 0, _segments.Count - 1);

        // If playhead fell inside the deleted gap, move it cleanly to the next (or previous) kept clip
        if (FindSegmentContaining(_currentTime, margin: 0) < 0)
        {
            _currentTime = _segments[_selectedIndex].Start;
            SeekRequested?.Invoke(_currentTime);
        }

        InvalidateVisual();
        SegmentsChanged?.Invoke();
        return true;
    }

    public void TrimSelectedStartTo(double time)
    {
        if (_segments.Count == 0) return;
        int idx = FindSegmentContaining(time, 0);
        if (idx < 0) idx = SelectedSegmentIndex;

        double minStart = idx > 0 ? _segments[idx - 1].End : 0.0;
        double maxStart = _segments[idx].End - MinClipSeconds;
        double next = Math.Clamp(time, minStart, maxStart);
        if (Math.Abs(next - _segments[idx].Start) < 0.005) return;

        PushUndoSnapshot();
        _segments[idx] = _segments[idx] with { Start = next };
        _selectedIndex = idx;
        InvalidateVisual();
        SegmentsChanged?.Invoke();
    }

    public void TrimSelectedEndTo(double time)
    {
        if (_segments.Count == 0) return;
        int idx = FindSegmentContaining(time, 0);
        if (idx < 0) idx = SelectedSegmentIndex;

        double minEnd = _segments[idx].Start + MinClipSeconds;
        double maxEnd = idx < _segments.Count - 1 ? _segments[idx + 1].Start : _duration;
        double next = Math.Clamp(time, minEnd, maxEnd);
        if (Math.Abs(next - _segments[idx].End) < 0.005) return;

        PushUndoSnapshot();
        _segments[idx] = _segments[idx] with { End = next };
        _selectedIndex = idx;
        InvalidateVisual();
        SegmentsChanged?.Invoke();
    }

    public bool UndoEdit()
    {
        if (_undoStack.Count == 0) return false;
        var prev = _undoStack.Pop();
        _segments.Clear();
        _segments.AddRange(prev);
        _selectedIndex = Math.Clamp(_selectedIndex, 0, _segments.Count - 1);
        InvalidateVisual();
        SegmentsChanged?.Invoke();
        return true;
    }

    public void ResetAllCuts()
    {
        if (!HasCustomEdits) return;
        PushUndoSnapshot();
        _segments.Clear();
        _segments.Add(new VideoClipSegment(0.0, _duration));
        _selectedIndex = 0;
        InvalidateVisual();
        SegmentsChanged?.Invoke();
    }

    /// <summary>
    /// Finds the active kept segment at/after the given timestamp so playback skips deleted middle gaps seamlessly.
    /// </summary>
    public int FindPlaybackSegmentIndex(double time)
    {
        for (int i = 0; i < _segments.Count; i++)
        {
            if (time <= _segments[i].End - 0.04)
                return i;
        }
        return -1;
    }

    private int FindSegmentContaining(double time, double margin)
    {
        for (int i = 0; i < _segments.Count; i++)
        {
            if (time >= _segments[i].Start + margin && time <= _segments[i].End - margin)
                return i;
        }
        return -1;
    }

    private void PushUndoSnapshot(List<VideoClipSegment>? custom = null)
    {
        _undoStack.Push(custom ?? [.. _segments]);
        if (_undoStack.Count > 30)
        {
            var keep = _undoStack.Take(30).Reverse().ToList();
            _undoStack.Clear();
            foreach (var s in keep) _undoStack.Push(s);
        }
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
        return Math.Clamp((x - TrackLeft) / TrackWidth, 0.0, 1.0) * _duration;
    }

    private (DragMode Mode, int SegIndex) HitTest(WpfPoint pt)
    {
        double playX = TimeToX(_currentTime);

        // Priority 1: Playhead cap in the ruler
        if (pt.Y <= TrackTop + 2 && Math.Abs(pt.X - playX) <= 11)
            return (DragMode.Playhead, -1);

        // Priority 2: Segment trim handles (check selected segment first, then all others)
        if (pt.Y >= TrackTop - 4 && pt.Y <= TrackBottom + 4)
        {
            var order = Enumerable.Range(0, _segments.Count)
                .OrderByDescending(i => i == _selectedIndex);

            foreach (int i in order)
            {
                var seg = _segments[i];
                double sx = TimeToX(seg.Start);
                double ex = TimeToX(seg.End);

                // Left trim handle
                double leftHitMin = i == 0 || seg.Start > _segments[i - 1].End + 0.01 ? sx - HandleWidth : sx - 5;
                double leftHitMax = sx + 6;
                // Right trim handle
                double rightHitMin = ex - 6;
                double rightHitMax = i == _segments.Count - 1 || seg.End < _segments[i + 1].Start - 0.01 ? ex + HandleWidth : ex + 5;

                bool hitL = pt.X >= leftHitMin && pt.X <= leftHitMax;
                bool hitR = pt.X >= rightHitMin && pt.X <= rightHitMax;

                if (hitL && hitR)
                    return (Math.Abs(pt.X - sx) <= Math.Abs(pt.X - ex) ? DragMode.TrimSegStart : DragMode.TrimSegEnd, i);
                if (hitL) return (DragMode.TrimSegStart, i);
                if (hitR) return (DragMode.TrimSegEnd, i);

                // Top/bottom rail inside a segment slides that segment within free space
                bool insideX = pt.X > sx + 6 && pt.X < ex - 6;
                bool onRail = insideX && (Math.Abs(pt.Y - TrackTop) <= 8 || Math.Abs(pt.Y - TrackBottom) <= 8);
                if (onRail)
                {
                    double minL = i > 0 ? _segments[i - 1].End : 0;
                    double maxR = i < _segments.Count - 1 ? _segments[i + 1].Start : _duration;
                    if (maxR - minL > seg.Duration + 0.05)
                        return (DragMode.MoveSegment, i);
                }
            }
        }

        // Priority 3: Clicking ruler or track scrubs playhead (and selects clicked kept segment!)
        if (pt.Y >= 0 && pt.Y <= TrackBottom + 6)
        {
            double t = XToTime(pt.X);
            int hitSeg = pt.Y >= TrackTop ? FindSegmentContaining(t, 0) : -1;
            return (DragMode.Playhead, hitSeg);
        }

        return (DragMode.None, -1);
    }

    protected override void OnMouseLeftButtonDown(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pt = e.GetPosition(this);
        var (mode, segIdx) = HitTest(pt);
        if (mode == DragMode.None) return;

        if (segIdx >= 0 && segIdx < _segments.Count)
            _selectedIndex = segIdx;

        _dragMode = mode;
        _dragSegIndex = segIdx >= 0 ? segIdx : SelectedSegmentIndex;
        _dragAnchorTime = XToTime(pt.X);
        _dragOrigSeg = _segments[Math.Clamp(_dragSegIndex, 0, _segments.Count - 1)];
        _preDragSnapshot = mode != DragMode.Playhead ? [.. _segments] : null;

        InteractionStarted?.Invoke();
        CaptureMouse();

        if (_dragMode == DragMode.Playhead)
        {
            _currentTime = _dragAnchorTime;
            SeekRequested?.Invoke(_currentTime);
            SegmentsChanged?.Invoke();
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(WpfMouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var pt = e.GetPosition(this);
        if (pt.Y >= TrackTop && pt.Y <= TrackBottom && _segments.Count > 1)
        {
            int idx = FindSegmentContaining(XToTime(pt.X), 0);
            if (idx >= 0)
            {
                InteractionStarted?.Invoke();
                _selectedIndex = idx;
                DeleteSelectedSegment();
                e.Handled = true;
            }
        }
    }

    protected override void OnMouseMove(WpfMouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = e.GetPosition(this);

        if (_dragMode != DragMode.None && IsMouseCaptured)
        {
            double t = XToTime(pt.X);
            int idx = Math.Clamp(_dragSegIndex, 0, _segments.Count - 1);
            double minBound = idx > 0 ? _segments[idx - 1].End : 0.0;
            double maxBound = idx < _segments.Count - 1 ? _segments[idx + 1].Start : _duration;

            switch (_dragMode)
            {
                case DragMode.Playhead:
                    _currentTime = Math.Clamp(t, 0, _duration);
                    SeekRequested?.Invoke(_currentTime);
                    break;

                case DragMode.TrimSegStart:
                {
                    double newStart = Math.Clamp(t, minBound, _segments[idx].End - MinClipSeconds);
                    _segments[idx] = _segments[idx] with { Start = newStart };
                    _currentTime = newStart;
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(_currentTime);
                    break;
                }

                case DragMode.TrimSegEnd:
                {
                    double newEnd = Math.Clamp(t, _segments[idx].Start + MinClipSeconds, maxBound);
                    _segments[idx] = _segments[idx] with { End = newEnd };
                    _currentTime = newEnd;
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(_currentTime);
                    break;
                }

                case DragMode.MoveSegment:
                {
                    double dt = t - _dragAnchorTime;
                    double span = _dragOrigSeg.Duration;
                    double nextStart = Math.Clamp(_dragOrigSeg.Start + dt, minBound, Math.Max(minBound, maxBound - span));
                    _segments[idx] = new VideoClipSegment(nextStart, nextStart + span);
                    _currentTime = Math.Clamp(_currentTime, nextStart, nextStart + span);
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(_currentTime);
                    break;
                }
            }

            InvalidateVisual();
            return;
        }

        var (hovered, hIdx) = HitTest(pt);
        if (hovered != _hoverMode || hIdx != _hoverSegIndex)
        {
            _hoverMode = hovered;
            _hoverSegIndex = hIdx;
            Cursor = hovered switch
            {
                DragMode.TrimSegStart or DragMode.TrimSegEnd => WpfCursors.SizeWE,
                DragMode.MoveSegment => WpfCursors.SizeAll,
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
            if (_preDragSnapshot != null && _dragSegIndex >= 0 && _dragSegIndex < _segments.Count)
            {
                var cur = _segments[_dragSegIndex];
                if (Math.Abs(cur.Start - _dragOrigSeg.Start) > 0.005 || Math.Abs(cur.End - _dragOrigSeg.End) > 0.005)
                    PushUndoSnapshot(_preDragSnapshot);
            }

            _dragMode = DragMode.None;
            _preDragSnapshot = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
            SegmentsChanged?.Invoke();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(WpfMouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragMode == DragMode.None && (_hoverMode != DragMode.None || _hoverSegIndex != -1))
        {
            _hoverMode = DragMode.None;
            _hoverSegIndex = -1;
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

        // 2. Base Filmstrip Track
        var trackRect = new WpfRect(TrackLeft, TrackTop, TrackWidth, TrackHeight);
        var trackClip = new RectangleGeometry(trackRect, 7, 7);

        var trackBgBrush = new SolidColorBrush(MediaColor.FromRgb(0x11, 0x13, 0x1A));
        trackBgBrush.Freeze();
        var trackBorderPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), 1.0);
        trackBorderPen.Freeze();
        dc.DrawRoundedRectangle(trackBgBrush, trackBorderPen, trackRect, 7, 7);

        dc.PushClip(trackClip);
        DrawFilmstrip(dc, trackRect);

        // 3. Dimmed + Diagonal-Hatched Cut-Out Gaps (every region NOT in _segments!)
        DrawDeletedGapMasks(dc);
        dc.Pop();

        // 4. Kept Segments (subtle border for unselected, bright accent + chunky handles for selected!)
        DrawKeptSegments(dc, dpi, accentBrush);

        // 5. Playhead Needle + Editorial Red Cap
        double playX = TimeToX(_currentTime);
        DrawPlayhead(dc, playX);

        // 6. Floating Precision Timecode Pill while dragging
        if (_dragMode != DragMode.None)
        {
            int idx = Math.Clamp(_dragSegIndex, 0, _segments.Count - 1);
            var seg = _segments[idx];
            double pillX = _dragMode switch
            {
                DragMode.TrimSegStart => TimeToX(seg.Start),
                DragMode.TrimSegEnd => TimeToX(seg.End),
                DragMode.MoveSegment => (TimeToX(seg.Start) + TimeToX(seg.End)) * 0.5,
                _ => playX
            };
            string pillLabel = _dragMode == DragMode.MoveSegment
                ? $"{FormatShort(seg.Start)} — {FormatShort(seg.End)}"
                : FormatShort(_dragMode == DragMode.TrimSegStart ? seg.Start : _dragMode == DragMode.TrimSegEnd ? seg.End : _currentTime);
            DrawFloatingTimePill(dc, dpi, pillX, pillLabel);
        }
    }

    private void DrawDeletedGapMasks(DrawingContext dc)
    {
        var cutScrim = new SolidColorBrush(MediaColor.FromArgb(0xC6, 0x07, 0x09, 0x0E));
        cutScrim.Freeze();

        var hatchBrush = BuildDiagonalHatchBrush();

        double cursorX = TrackLeft;
        foreach (var seg in _segments)
        {
            double sx = TimeToX(seg.Start);
            double ex = TimeToX(seg.End);
            if (sx - cursorX > 1.0)
            {
                var gap = new WpfRect(cursorX, TrackTop, sx - cursorX, TrackHeight);
                dc.DrawRectangle(cutScrim, null, gap);
                dc.DrawRectangle(hatchBrush, null, gap);
            }
            cursorX = Math.Max(cursorX, ex);
        }

        if (TrackRight - cursorX > 1.0)
        {
            var tail = new WpfRect(cursorX, TrackTop, TrackRight - cursorX, TrackHeight);
            dc.DrawRectangle(cutScrim, null, tail);
            dc.DrawRectangle(hatchBrush, null, tail);
        }
    }

    private static DrawingBrush BuildDiagonalHatchBrush()
    {
        var group = new DrawingGroup();
        var pen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), 1.0);
        pen.Freeze();
        group.Children.Add(new GeometryDrawing(null, pen, new LineGeometry(new WpfPoint(0, 10), new WpfPoint(10, 0))));
        group.Freeze();
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new WpfRect(0, 0, 10, 10),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private void DrawKeptSegments(DrawingContext dc, double dpi, System.Windows.Media.Brush accentBrush)
    {
        var dimBlueBrush = new SolidColorBrush(MediaColor.FromArgb(0x98, 0x60, 0xCD, 0xFF));
        var selectedTint = new SolidColorBrush(MediaColor.FromArgb(0x16, 0x60, 0xCD, 0xFF));
        var seamBrush = new SolidColorBrush(MediaColor.FromRgb(0x0B, 0x0D, 0x13));
        var badgeBg = new SolidColorBrush(MediaColor.FromArgb(0xCC, 0x10, 0x13, 0x1B));
        dimBlueBrush.Freeze();
        selectedTint.Freeze();
        seamBrush.Freeze();
        badgeBg.Freeze();

        var badgeFont = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        // First draw unselected kept segments, then selected segment on top so its handles win cleanly
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < _segments.Count; i++)
            {
                bool isSel = i == SelectedSegmentIndex;
                if ((pass == 0 && isSel) || (pass == 1 && !isSel)) continue;

                var seg = _segments[i];
                double sx = TimeToX(seg.Start);
                double ex = TimeToX(seg.End);
                double w = Math.Max(4, ex - sx);

                if (isSel)
                    dc.DrawRectangle(selectedTint, null, new WpfRect(sx, TrackTop, w, TrackHeight));

                double railH = isSel ? 3.0 : 2.0;
                var railBrush = isSel ? accentBrush : dimBlueBrush;

                // Top & bottom selection rails
                dc.DrawRectangle(railBrush, null, new WpfRect(sx, TrackTop, w, railH));
                dc.DrawRectangle(railBrush, null, new WpfRect(sx, TrackBottom - railH, w, railH));

                // Vertical edge bars (or crisp cut seam when directly touching adjacent clip)
                bool flushLeft = i > 0 && Math.Abs(seg.Start - _segments[i - 1].End) < 0.015;
                bool flushRight = i < _segments.Count - 1 && Math.Abs(seg.End - _segments[i + 1].Start) < 0.015;

                if (isSel)
                {
                    bool lActive = (_dragMode == DragMode.TrimSegStart && _dragSegIndex == i) || (_hoverMode == DragMode.TrimSegStart && _hoverSegIndex == i);
                    bool rActive = (_dragMode == DragMode.TrimSegEnd && _dragSegIndex == i) || (_hoverMode == DragMode.TrimSegEnd && _hoverSegIndex == i);

                    if (flushLeft)
                    {
                        dc.DrawRectangle(seamBrush, null, new WpfRect(sx - 1.5, TrackTop, 3, TrackHeight));
                        dc.DrawRectangle(lActive ? WpfBrushes.White : accentBrush, null, new WpfRect(sx + 1, TrackTop, 4, TrackHeight));
                    }
                    else
                    {
                        DrawTrimHandle(dc, new WpfRect(sx - HandleWidth, TrackTop, HandleWidth, TrackHeight), isLeft: true, accentBrush, lActive);
                    }

                    if (flushRight)
                    {
                        dc.DrawRectangle(seamBrush, null, new WpfRect(ex - 1.5, TrackTop, 3, TrackHeight));
                        dc.DrawRectangle(rActive ? WpfBrushes.White : accentBrush, null, new WpfRect(ex - 5, TrackTop, 4, TrackHeight));
                    }
                    else
                    {
                        DrawTrimHandle(dc, new WpfRect(ex, TrackTop, HandleWidth, TrackHeight), isLeft: false, accentBrush, rActive);
                    }
                }
                else
                {
                    dc.DrawRectangle(dimBlueBrush, null, new WpfRect(sx, TrackTop, 2, TrackHeight));
                    dc.DrawRectangle(dimBlueBrush, null, new WpfRect(ex - 2, TrackTop, 2, TrackHeight));
                    if (flushRight)
                        dc.DrawRectangle(seamBrush, null, new WpfRect(ex - 1.5, TrackTop, 3, TrackHeight));
                }

                // Show clean segment number badge (#1, #2, ...) whenever user has split into 2+ clips
                if (_segments.Count > 1 && w >= 28)
                {
                    var ft = new FormattedText($"#{i + 1}", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                        badgeFont, 10.5, isSel ? accentBrush : WpfBrushes.White, dpi);
                    var bRect = new WpfRect(sx + 6, TrackTop + 6, ft.Width + 8, ft.Height + 2);
                    dc.DrawRoundedRectangle(badgeBg, null, bRect, 3.5, 3.5);
                    dc.DrawText(ft, new WpfPoint(bRect.X + 4, bRect.Y + 1));
                }
            }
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

            var sheen = new LinearGradientBrush(
                MediaColor.FromArgb(0x28, 0x00, 0x00, 0x00),
                MediaColor.FromArgb(0x18, 0x00, 0x00, 0x00),
                90);
            sheen.Freeze();
            dc.DrawRectangle(sheen, null, trackRect);
        }
        else
        {
            var grad = new LinearGradientBrush(
                MediaColor.FromRgb(0x1B, 0x20, 0x30),
                MediaColor.FromRgb(0x15, 0x18, 0x24),
                90);
            grad.Freeze();
            dc.DrawRectangle(grad, null, trackRect);
        }
    }

    private static void DrawTrimHandle(DrawingContext dc, WpfRect rect, bool isLeft, System.Windows.Media.Brush accentBrush, bool active)
    {
        var fill = active
            ? new SolidColorBrush(MediaColor.FromRgb(0x88, 0xDC, 0xFF))
            : accentBrush;

        var geo = new StreamGeometry();
        double r = 5.5;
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

        var gripPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0xC8, 0x0B, 0x0E, 0x14)), 1.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        gripPen.Freeze();
        double cx = rect.X + rect.Width * 0.5;
        double cy = rect.Y + rect.Height * 0.5;
        dc.DrawLine(gripPen, new WpfPoint(cx - 1.5, cy - 9), new WpfPoint(cx - 1.5, cy + 9));
        dc.DrawLine(gripPen, new WpfPoint(cx + 1.5, cy - 9), new WpfPoint(cx + 1.5, cy + 9));
    }

    private void DrawPlayhead(DrawingContext dc, double playX)
    {
        double x = Math.Round(playX) + 0.5;

        var shadowPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x90, 0x00, 0x00, 0x00)), 4.0);
        var needlePen = new MediaPen(WpfBrushes.White, 2.0);
        shadowPen.Freeze();
        needlePen.Freeze();

        dc.DrawLine(shadowPen, new WpfPoint(x, RulerHeight - 4), new WpfPoint(x, TrackBottom + 5));
        dc.DrawLine(needlePen, new WpfPoint(x, RulerHeight - 4), new WpfPoint(x, TrackBottom + 5));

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
