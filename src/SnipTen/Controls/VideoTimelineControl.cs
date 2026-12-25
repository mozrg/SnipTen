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
/// Full non-linear video editor (NLE) multi-segment timeline control:
/// - Single-clip mode: shows full source filmstrip with dimmed trimmed edges, chunky edge trim handles,
///   and smooth horizontal body-dragging to slide the kept window through the video.
/// - Multi-clip montage mode (2+ clips after splitting): lays clips out in live playback sequence order,
///   lets you grab ANY clip's body and drag left/right to reorder clips freely (with a glowing drop indicator
///   and floating ghost card), trim any clip's start/end handles, split, delete, undo, and scrub seamlessly.
/// </summary>
public sealed class VideoTimelineControl : FrameworkElement
{
    private enum DragMode
    {
        None,
        Playhead,
        TrimSegStart,
        TrimSegEnd,
        SlideSingleClip,
        ReorderClip,
        PendingClipBody,
        PanScrollbar
    }

    private readonly record struct ClipVisualRect(int Index, double Left, double Width);

    private const double HorizontalPad = 14.0;
    private const double RulerHeight = 24.0;
    private const double TrackTop = 28.0;
    private const double TrackHeight = 68.0;
    private const double HandleWidth = 12.0;
    private const double MultiClipGap = 5.0;
    private const double MinClipSeconds = 0.2;
    private const double DragStartThresholdPx = 5.0;
    private const double MinZoom = 1.0;
    private const double MaxZoom = 8.0;
    private const double PanBarTopOffset = 7.0;
    private const double PanBarHeight = 6.0;

    private double _duration = 10.0;
    private double _currentTime = 0.0; // Current source timestamp (single-clip) or current sequence timestamp (multi-clip)
    private double _zoomLevel = 1.0;
    private double _viewStartRatio = 0.0;
    private IReadOnlyList<BitmapSource> _thumbnails = [];

    private readonly List<VideoClipSegment> _segments = [new(0.0, 10.0)];
    private readonly Stack<List<VideoClipSegment>> _undoStack = new();
    private int _selectedIndex;

    private DragMode _dragMode = DragMode.None;
    private DragMode _hoverMode = DragMode.None;
    private int _dragSegIndex = -1;
    private int _hoverSegIndex = -1;
    private WpfPoint _mouseDownPt;
    private double _dragAnchorTime;
    private double _panDragStartRatio;
    private VideoClipSegment _dragOrigSeg = new(0, 10);
    private List<VideoClipSegment>? _preDragSnapshot;

    // Live drag-reorder visual feedback (multi-clip mode)
    private double _dragGhostCenterX;
    private int _dropInsertIndex = -1;

    public bool IsMultiClipSequence => _segments.Count > 1;
    public double ZoomLevel => _zoomLevel;
    public bool IsZoomed => _zoomLevel > 1.01;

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

    /// <summary>
    /// Current playhead position on the visible timeline:
    /// - Single clip: source timestamp in [0..Duration]
    /// - Multi-clip montage: sequence timestamp in [0..TotalKeptDuration]
    /// </summary>
    public double CurrentTime
    {
        get => _currentTime;
        set
        {
            double maxT = VisibleTimelineDuration;
            _currentTime = Math.Clamp(value, 0, maxT);
            EnsurePlayheadVisible();
            InvalidateVisual();
        }
    }

    public double VisibleTimelineDuration => IsMultiClipSequence ? Math.Max(0.2, TotalKeptDuration) : _duration;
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
    /// <summary>Raised with the exact SOURCE video timestamp to display in the preview player.</summary>
    public event Action<double>? SeekRequested;
    public event Action? InteractionStarted;
    public event Action<double>? ZoomChanged;

    public VideoTimelineControl()
    {
        Height = TrackTop + TrackHeight + 20;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = false;
    }

    public void SetZoom(double newZoom, double? anchorViewportX = null)
    {
        double clampedZoom = Math.Clamp(Math.Round(newZoom, 3), MinZoom, MaxZoom);
        if (Math.Abs(clampedZoom - _zoomLevel) < 0.001) return;

        double ax = anchorViewportX ?? Math.Clamp(PlayheadX, TrackLeft, TrackRight);
        double oldContentW = Math.Max(1.0, ContentWidth);
        double anchorRatio = Math.Clamp((ax - TrackLeft + ScrollOffsetPx) / oldContentW, 0.0, 1.0);

        _zoomLevel = clampedZoom;
        double newContentW = Math.Max(1.0, ContentWidth);
        double maxStart = MaxViewStartRatio;
        _viewStartRatio = _zoomLevel <= 1.001
            ? 0.0
            : Math.Clamp(anchorRatio - (ax - TrackLeft) / newContentW, 0.0, maxStart);

        InvalidateVisual();
        ZoomChanged?.Invoke(_zoomLevel);
    }

    public void ZoomBy(double factor, double? anchorViewportX = null) =>
        SetZoom(_zoomLevel * factor, anchorViewportX);

    public void ResetZoom() => SetZoom(1.0);

    public void PanByPixels(double deltaPx)
    {
        if (!IsZoomed) return;
        double contentW = Math.Max(1.0, ContentWidth);
        _viewStartRatio = Math.Clamp(_viewStartRatio + deltaPx / contentW, 0.0, MaxViewStartRatio);
        InvalidateVisual();
    }

    private void EnsurePlayheadVisible()
    {
        if (!IsZoomed || TrackWidth <= 20 || _dragMode == DragMode.PanScrollbar) return;
        double px = PlayheadX;
        double pad = Math.Min(36.0, TrackWidth * 0.12);
        if (px < TrackLeft + pad)
        {
            PanByPixels(px - (TrackLeft + pad));
        }
        else if (px > TrackRight - pad)
        {
            PanByPixels(px - (TrackRight - pad));
        }
    }

    /// <summary>
    /// Resolves the current playhead into (SegmentIndex, SourceSeconds).
    /// </summary>
    public (int SegmentIndex, double SourceSeconds) GetPlayheadSourcePosition()
    {
        if (!IsMultiClipSequence)
            return (0, Math.Clamp(_currentTime, 0, _duration));

        return MapSequenceTimeToSource(_currentTime);
    }

    public (int SegmentIndex, double SourceSeconds) MapSequenceTimeToSource(double seqTime)
    {
        if (_segments.Count == 0)
            return (0, 0);

        double t = Math.Clamp(seqTime, 0, Math.Max(0, TotalKeptDuration));
        double acc = 0;
        for (int i = 0; i < _segments.Count; i++)
        {
            double dur = _segments[i].Duration;
            if (t <= acc + dur || i == _segments.Count - 1)
            {
                double local = Math.Clamp(t - acc, 0, dur);
                return (i, _segments[i].Start + local);
            }
            acc += dur;
        }
        var last = _segments[^1];
        return (_segments.Count - 1, last.End);
    }

    public double MapSourceToSequenceTime(int segmentIndex, double sourceSeconds)
    {
        if (!IsMultiClipSequence)
            return Math.Clamp(sourceSeconds, 0, _duration);

        int idx = Math.Clamp(segmentIndex, 0, _segments.Count - 1);
        double acc = 0;
        for (int i = 0; i < idx; i++)
            acc += _segments[i].Duration;
        var seg = _segments[idx];
        return acc + Math.Clamp(sourceSeconds - seg.Start, 0, seg.Duration);
    }

    public void SetPlayheadFromSource(int segmentIndex, double sourceSeconds)
    {
        CurrentTime = MapSourceToSequenceTime(segmentIndex, sourceSeconds);
    }

    public bool CanSplitAtCurrentTime()
    {
        var (segIdx, srcSec) = GetPlayheadSourcePosition();
        if (segIdx < 0 || segIdx >= _segments.Count) return false;
        var seg = _segments[segIdx];
        return srcSec >= seg.Start + MinClipSeconds && srcSec <= seg.End - MinClipSeconds;
    }

    /// <summary>
    /// Razor tool: splits the kept clip segment under the playhead into two independent editable &amp; reorderable clips.
    /// </summary>
    public bool SplitAtCurrentTime()
    {
        var (idx, srcSec) = GetPlayheadSourcePosition();
        if (idx < 0 || idx >= _segments.Count) return false;
        var seg = _segments[idx];
        if (srcSec < seg.Start + MinClipSeconds || srcSec > seg.End - MinClipSeconds)
            return false;

        PushUndoSnapshot();
        var left = new VideoClipSegment(seg.Start, srcSec);
        var right = new VideoClipSegment(srcSec, seg.End);
        _segments[idx] = left;
        _segments.Insert(idx + 1, right);
        _selectedIndex = idx + 1;

        // Place playhead cleanly at the newly created split seam in sequence coordinates
        _currentTime = MapSourceToSequenceTime(_selectedIndex, right.Start);

        InvalidateVisual();
        SegmentsChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Moves a clip from <paramref name="fromIndex"/> to <paramref name="targetIndex"/> in the playback sequence.
    /// </summary>
    public bool MoveSegment(int fromIndex, int targetIndex)
    {
        if (fromIndex < 0 || fromIndex >= _segments.Count) return false;
        targetIndex = Math.Clamp(targetIndex, 0, _segments.Count - 1);
        if (fromIndex == targetIndex) return false;

        PushUndoSnapshot();
        var item = _segments[fromIndex];
        _segments.RemoveAt(fromIndex);
        _segments.Insert(targetIndex, item);
        _selectedIndex = targetIndex;
        _currentTime = MapSourceToSequenceTime(targetIndex, item.Start);

        InvalidateVisual();
        SegmentsChanged?.Invoke();
        SeekRequested?.Invoke(item.Start);
        return true;
    }

    /// <summary>
    /// Deletes the currently selected clip segment.
    /// </summary>
    public bool DeleteSelectedSegment()
    {
        if (_segments.Count <= 1) return false;
        int idx = SelectedSegmentIndex;

        PushUndoSnapshot();
        _segments.RemoveAt(idx);
        _selectedIndex = Math.Clamp(idx, 0, _segments.Count - 1);

        var nextSeg = _segments[_selectedIndex];
        _currentTime = MapSourceToSequenceTime(_selectedIndex, nextSeg.Start);
        SeekRequested?.Invoke(nextSeg.Start);

        InvalidateVisual();
        SegmentsChanged?.Invoke();
        return true;
    }

    public void TrimSelectedStartTo(double timeOnTimeline)
    {
        if (_segments.Count == 0) return;
        int idx;
        double targetSource;
        if (!IsMultiClipSequence)
        {
            idx = 0;
            targetSource = timeOnTimeline;
        }
        else
        {
            (idx, targetSource) = MapSequenceTimeToSource(timeOnTimeline);
        }

        double maxStart = _segments[idx].End - MinClipSeconds;
        double next = Math.Clamp(targetSource, 0.0, maxStart);
        if (Math.Abs(next - _segments[idx].Start) < 0.005) return;

        PushUndoSnapshot();
        _segments[idx] = _segments[idx] with { Start = next };
        _selectedIndex = idx;
        _currentTime = MapSourceToSequenceTime(idx, next);
        InvalidateVisual();
        SegmentsChanged?.Invoke();
    }

    public void TrimSelectedEndTo(double timeOnTimeline)
    {
        if (_segments.Count == 0) return;
        int idx;
        double targetSource;
        if (!IsMultiClipSequence)
        {
            idx = 0;
            targetSource = timeOnTimeline;
        }
        else
        {
            (idx, targetSource) = MapSequenceTimeToSource(timeOnTimeline);
        }

        double minEnd = _segments[idx].Start + MinClipSeconds;
        double next = Math.Clamp(targetSource, minEnd, _duration);
        if (Math.Abs(next - _segments[idx].End) < 0.005) return;

        PushUndoSnapshot();
        _segments[idx] = _segments[idx] with { End = next };
        _selectedIndex = idx;
        _currentTime = MapSourceToSequenceTime(idx, next);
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
        _currentTime = Math.Clamp(_currentTime, 0, VisibleTimelineDuration);
        var (_, src) = GetPlayheadSourcePosition();
        SeekRequested?.Invoke(src);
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
        _currentTime = 0;
        SeekRequested?.Invoke(0);
        InvalidateVisual();
        SegmentsChanged?.Invoke();
    }

    /// <summary>
    /// Finds the active segment index at the playhead for playback.
    /// </summary>
    public int FindPlaybackSegmentIndex(double visibleTime)
    {
        if (_segments.Count == 0) return -1;
        if (!IsMultiClipSequence) return 0;
        var (idx, _) = MapSequenceTimeToSource(visibleTime);
        return idx;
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
    private double ContentWidth => TrackWidth * _zoomLevel;
    private double MaxViewStartRatio => Math.Max(0.0, 1.0 - 1.0 / _zoomLevel);
    private double ScrollOffsetPx => Math.Clamp(_viewStartRatio, 0.0, MaxViewStartRatio) * ContentWidth;

    private double TimeToX(double visibleSec)
    {
        double total = VisibleTimelineDuration;
        if (total <= 0.001) return TrackLeft;
        return TrackLeft + Math.Clamp(visibleSec / total, 0.0, 1.0) * ContentWidth - ScrollOffsetPx;
    }

    private double XToTime(double x)
    {
        if (ContentWidth <= 1.0) return 0;
        return Math.Clamp((x - TrackLeft + ScrollOffsetPx) / ContentWidth, 0.0, 1.0) * VisibleTimelineDuration;
    }

    private List<ClipVisualRect> ComputeMultiClipRects()
    {
        var rects = new List<ClipVisualRect>(_segments.Count);
        if (_segments.Count == 0) return rects;

        double totalDur = Math.Max(0.2, TotalKeptDuration);
        double totalGap = MultiClipGap * Math.Max(0, _segments.Count - 1);
        double usableW = Math.Max(40.0, ContentWidth - totalGap);
        double x = TrackLeft - ScrollOffsetPx;

        for (int i = 0; i < _segments.Count; i++)
        {
            double w = Math.Max(14.0, (_segments[i].Duration / totalDur) * usableW);
            rects.Add(new ClipVisualRect(i, x, w));
            x += w + MultiClipGap;
        }
        return rects;
    }

    private WpfRect GetPanScrollbarTrackRect() =>
        new(TrackLeft, TrackBottom + PanBarTopOffset, TrackWidth, PanBarHeight);

    private WpfRect GetPanScrollbarThumbRect()
    {
        var track = GetPanScrollbarTrackRect();
        double thumbW = Math.Max(28.0, track.Width / _zoomLevel);
        double maxScroll = Math.Max(0.0001, MaxViewStartRatio);
        double ratio = Math.Clamp(_viewStartRatio / maxScroll, 0.0, 1.0);
        double thumbX = track.X + ratio * (track.Width - thumbW);
        return new WpfRect(thumbX, track.Y, thumbW, track.Height);
    }

    private double MultiClipSeqTimeToX(double seqTime)
    {
        var rects = ComputeMultiClipRects();
        if (rects.Count == 0) return TrackLeft;
        double acc = 0;
        for (int i = 0; i < _segments.Count; i++)
        {
            double dur = Math.Max(0.001, _segments[i].Duration);
            if (seqTime <= acc + dur || i == _segments.Count - 1)
            {
                double frac = Math.Clamp((seqTime - acc) / dur, 0.0, 1.0);
                return rects[i].Left + frac * rects[i].Width;
            }
            acc += dur;
        }
        var last = rects[^1];
        return last.Left + last.Width;
    }

    private double MultiClipXToSeqTime(double x)
    {
        var rects = ComputeMultiClipRects();
        if (rects.Count == 0) return 0;
        double acc = 0;
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            double dur = _segments[i].Duration;
            if (x <= r.Left + r.Width + MultiClipGap * 0.5 || i == rects.Count - 1)
            {
                double frac = Math.Clamp((x - r.Left) / Math.Max(1.0, r.Width), 0.0, 1.0);
                return acc + frac * dur;
            }
            acc += dur;
        }
        return TotalKeptDuration;
    }

    private double PlayheadX => IsMultiClipSequence ? MultiClipSeqTimeToX(_currentTime) : TimeToX(_currentTime);

    private (DragMode Mode, int SegIndex) HitTest(WpfPoint pt)
    {
        if (IsZoomed && pt.Y >= TrackBottom + 2 && pt.Y <= Height && pt.X >= TrackLeft - 4 && pt.X <= TrackRight + 4)
            return (DragMode.PanScrollbar, -1);

        // Priority 1: Ruler / Playhead cap at top
        if (pt.Y <= TrackTop + 2)
        {
            return pt.Y >= 0 ? (DragMode.Playhead, -1) : (DragMode.None, -1);
        }

        if (pt.Y >= TrackTop - 4 && pt.Y <= TrackBottom + 4)
        {
            if (!IsMultiClipSequence)
            {
                var seg = _segments[0];
                double sx = TimeToX(seg.Start);
                double ex = TimeToX(seg.End);

                bool hitL = pt.X >= sx - HandleWidth - 2 && pt.X <= sx + 7;
                bool hitR = pt.X >= ex - 7 && pt.X <= ex + HandleWidth + 2;
                if (hitL && hitR)
                    return (Math.Abs(pt.X - sx) <= Math.Abs(pt.X - ex) ? DragMode.TrimSegStart : DragMode.TrimSegEnd, 0);
                if (hitL) return (DragMode.TrimSegStart, 0);
                if (hitR) return (DragMode.TrimSegEnd, 0);

                // Grabbing ANYWHERE inside a trimmed single clip slides the kept window smoothly!
                if (pt.X > sx + 7 && pt.X < ex - 7)
                {
                    bool canSlide = seg.Duration < _duration - 0.05;
                    return (canSlide ? DragMode.PendingClipBody : DragMode.Playhead, 0);
                }

                return (DragMode.Playhead, 0);
            }
            else
            {
                var rects = ComputeMultiClipRects();
                var order = Enumerable.Range(0, rects.Count)
                    .OrderByDescending(i => i == SelectedSegmentIndex);

                foreach (int i in order)
                {
                    var r = rects[i];
                    double sx = r.Left;
                    double ex = r.Left + r.Width;

                    double edgeTol = Math.Min(9.0, r.Width * 0.22);
                    bool hitL = pt.X >= sx - 4 && pt.X <= sx + edgeTol;
                    bool hitR = pt.X >= ex - edgeTol && pt.X <= ex + 4;

                    if (hitL && hitR)
                        return (Math.Abs(pt.X - sx) <= Math.Abs(pt.X - ex) ? DragMode.TrimSegStart : DragMode.TrimSegEnd, i);
                    if (hitL) return (DragMode.TrimSegStart, i);
                    if (hitR) return (DragMode.TrimSegEnd, i);

                    // Grabbing ANYWHERE inside a clip body selects it on click, or DRAGS & REORDERS it when moved!
                    if (pt.X >= sx && pt.X <= ex)
                        return (DragMode.PendingClipBody, i);
                }
            }
        }

        if (pt.Y >= 0 && pt.Y <= TrackBottom + 6)
            return (DragMode.Playhead, -1);

        return (DragMode.None, -1);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double factor = e.Delta > 0 ? 1.25 : 0.8;
            ZoomBy(factor, e.GetPosition(this).X);
            e.Handled = true;
            return;
        }

        if (IsZoomed)
        {
            PanByPixels(-e.Delta * 0.45);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pt = e.GetPosition(this);
        var (mode, segIdx) = HitTest(pt);
        if (mode == DragMode.None) return;

        if (mode == DragMode.PanScrollbar)
        {
            _mouseDownPt = pt;
            _dragMode = DragMode.PanScrollbar;
            var track = GetPanScrollbarTrackRect();
            var thumb = GetPanScrollbarThumbRect();
            if (pt.X < thumb.Left || pt.X > thumb.Right)
            {
                double movable = Math.Max(1.0, track.Width - thumb.Width);
                double nextNorm = Math.Clamp((pt.X - thumb.Width * 0.5 - track.X) / movable, 0.0, 1.0);
                _viewStartRatio = nextNorm * MaxViewStartRatio;
            }
            _panDragStartRatio = _viewStartRatio;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (segIdx >= 0 && segIdx < _segments.Count)
            _selectedIndex = segIdx;

        _mouseDownPt = pt;
        _dragMode = mode;
        _dragSegIndex = segIdx >= 0 ? segIdx : SelectedSegmentIndex;
        _dragAnchorTime = IsMultiClipSequence ? MultiClipXToSeqTime(pt.X) : XToTime(pt.X);
        _dragOrigSeg = _segments[Math.Clamp(_dragSegIndex, 0, _segments.Count - 1)];
        _preDragSnapshot = mode != DragMode.Playhead ? [.. _segments] : null;
        _dropInsertIndex = -1;

        InteractionStarted?.Invoke();
        CaptureMouse();

        if (_dragMode == DragMode.Playhead)
        {
            _currentTime = _dragAnchorTime;
            var (_, src) = GetPlayheadSourcePosition();
            SeekRequested?.Invoke(src);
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
            var rects = ComputeMultiClipRects();
            foreach (var r in rects)
            {
                if (pt.X >= r.Left && pt.X <= r.Left + r.Width)
                {
                    InteractionStarted?.Invoke();
                    _selectedIndex = r.Index;
                    DeleteSelectedSegment();
                    e.Handled = true;
                    break;
                }
            }
        }
    }

    protected override void OnMouseMove(WpfMouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = e.GetPosition(this);

        if (_dragMode != DragMode.None && IsMouseCaptured)
        {
            // Promote PendingClipBody into either SlideSingleClip (1 clip) or ReorderClip (2+ clips) once mouse moves >= 5px!
            if (_dragMode == DragMode.PendingClipBody)
            {
                if (Math.Abs(pt.X - _mouseDownPt.X) >= DragStartThresholdPx)
                {
                    _dragMode = IsMultiClipSequence ? DragMode.ReorderClip : DragMode.SlideSingleClip;
                    Cursor = WpfCursors.SizeAll;
                }
                else
                {
                    return;
                }
            }

            int idx = Math.Clamp(_dragSegIndex, 0, _segments.Count - 1);

            switch (_dragMode)
            {
                case DragMode.PanScrollbar:
                {
                    var track = GetPanScrollbarTrackRect();
                    var thumb = GetPanScrollbarThumbRect();
                    double movable = Math.Max(1.0, track.Width - thumb.Width);
                    double deltaRatio = ((pt.X - _mouseDownPt.X) / movable) * MaxViewStartRatio;
                    _viewStartRatio = Math.Clamp(_panDragStartRatio + deltaRatio, 0.0, MaxViewStartRatio);
                    break;
                }

                case DragMode.Playhead:
                {
                    _currentTime = IsMultiClipSequence ? MultiClipXToSeqTime(pt.X) : XToTime(pt.X);
                    var (_, src) = GetPlayheadSourcePosition();
                    SeekRequested?.Invoke(src);
                    break;
                }

                case DragMode.TrimSegStart:
                {
                    double newStart;
                    if (!IsMultiClipSequence)
                    {
                        double t = XToTime(pt.X);
                        newStart = Math.Clamp(t, 0.0, _segments[idx].End - MinClipSeconds);
                    }
                    else
                    {
                        double pxDelta = pt.X - _mouseDownPt.X;
                        double secPerPx = VisibleTimelineDuration / Math.Max(1.0, ContentWidth);
                        newStart = Math.Clamp(_dragOrigSeg.Start + pxDelta * secPerPx, 0.0, _dragOrigSeg.End - MinClipSeconds);
                    }
                    _segments[idx] = _segments[idx] with { Start = newStart };
                    _currentTime = MapSourceToSequenceTime(idx, newStart);
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(newStart);
                    break;
                }

                case DragMode.TrimSegEnd:
                {
                    double newEnd;
                    if (!IsMultiClipSequence)
                    {
                        double t = XToTime(pt.X);
                        newEnd = Math.Clamp(t, _segments[idx].Start + MinClipSeconds, _duration);
                    }
                    else
                    {
                        double pxDelta = pt.X - _mouseDownPt.X;
                        double secPerPx = VisibleTimelineDuration / Math.Max(1.0, ContentWidth);
                        newEnd = Math.Clamp(_dragOrigSeg.End + pxDelta * secPerPx, _dragOrigSeg.Start + MinClipSeconds, _duration);
                    }
                    _segments[idx] = _segments[idx] with { End = newEnd };
                    _currentTime = MapSourceToSequenceTime(idx, newEnd);
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(newEnd);
                    break;
                }

                case DragMode.SlideSingleClip:
                {
                    double t = XToTime(pt.X);
                    double dt = t - _dragAnchorTime;
                    double span = _dragOrigSeg.Duration;
                    double nextStart = Math.Clamp(_dragOrigSeg.Start + dt, 0.0, Math.Max(0.0, _duration - span));
                    _segments[0] = new VideoClipSegment(nextStart, nextStart + span);
                    _currentTime = Math.Clamp(_currentTime, nextStart, nextStart + span);
                    SegmentsChanged?.Invoke();
                    SeekRequested?.Invoke(_currentTime);
                    break;
                }

                case DragMode.ReorderClip:
                {
                    _dragGhostCenterX = Math.Clamp(pt.X, TrackLeft, TrackRight);
                    var rects = ComputeMultiClipRects();
                    int insert = rects.Count;
                    for (int i = 0; i < rects.Count; i++)
                    {
                        double mid = rects[i].Left + rects[i].Width * 0.5;
                        if (pt.X < mid)
                        {
                            insert = i;
                            break;
                        }
                    }
                    _dropInsertIndex = insert;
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
                DragMode.PendingClipBody or DragMode.SlideSingleClip or DragMode.ReorderClip => WpfCursors.SizeAll,
                DragMode.Playhead or DragMode.PanScrollbar => WpfCursors.Hand,
                _ => WpfCursors.Arrow
            };
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode == DragMode.None) return;

        if (_dragMode == DragMode.PendingClipBody)
        {
            // Plain click without dragging: select the clip and seek playhead right to clicked position
            _currentTime = _dragAnchorTime;
            var (_, src) = GetPlayheadSourcePosition();
            SeekRequested?.Invoke(src);
        }
        else if (_dragMode == DragMode.ReorderClip && _dropInsertIndex >= 0 && _dragSegIndex >= 0 && _dragSegIndex < _segments.Count)
        {
            int target = _dropInsertIndex > _dragSegIndex ? _dropInsertIndex - 1 : _dropInsertIndex;
            target = Math.Clamp(target, 0, _segments.Count - 1);
            if (target != _dragSegIndex)
            {
                if (_preDragSnapshot != null) PushUndoSnapshot(_preDragSnapshot);
                var moved = _segments[_dragSegIndex];
                _segments.RemoveAt(_dragSegIndex);
                _segments.Insert(target, moved);
                _selectedIndex = target;
                _currentTime = MapSourceToSequenceTime(target, moved.Start);
                SeekRequested?.Invoke(moved.Start);
            }
        }
        else if (_preDragSnapshot != null && _dragSegIndex >= 0 && _dragSegIndex < _segments.Count)
        {
            var cur = _segments[_dragSegIndex];
            if (Math.Abs(cur.Start - _dragOrigSeg.Start) > 0.005 || Math.Abs(cur.End - _dragOrigSeg.End) > 0.005)
                PushUndoSnapshot(_preDragSnapshot);
        }

        _dragMode = DragMode.None;
        _dropInsertIndex = -1;
        _preDragSnapshot = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = WpfCursors.Arrow;
        InvalidateVisual();
        SegmentsChanged?.Invoke();
        e.Handled = true;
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

        // 2. Base Track Backdrop
        var trackRect = new WpfRect(TrackLeft, TrackTop, TrackWidth, TrackHeight);
        var trackBgBrush = new SolidColorBrush(MediaColor.FromRgb(0x11, 0x13, 0x1A));
        trackBgBrush.Freeze();
        var trackBorderPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), 1.0);
        trackBorderPen.Freeze();
        dc.DrawRoundedRectangle(trackBgBrush, trackBorderPen, trackRect, 7, 7);

        var trackViewportClip = new RectangleGeometry(new WpfRect(TrackLeft - HandleWidth - 2, TrackTop - 8, TrackWidth + (HandleWidth + 2) * 2, TrackHeight + 16));
        dc.PushClip(trackViewportClip);
        if (!IsMultiClipSequence)
        {
            RenderSingleClipTrack(dc, trackRect, accentBrush);
        }
        else
        {
            RenderMultiClipSequenceTrack(dc, dpi, accentBrush);
        }
        dc.Pop();

        // 3. Playhead Needle + Editorial Red Cap (when within visible viewport)
        double playX = PlayheadX;
        if (playX >= TrackLeft - 8 && playX <= TrackRight + 8)
        {
            DrawPlayhead(dc, playX);
        }

        // 3b. Horizontal Pan Bar (only shown while zoomed in > 1x)
        if (IsZoomed)
        {
            DrawPanScrollbar(dc, accentBrush);
        }

        // 4. Floating Precision Timecode Pill while dragging
        if (_dragMode is DragMode.Playhead or DragMode.TrimSegStart or DragMode.TrimSegEnd or DragMode.SlideSingleClip)
        {
            int idx = Math.Clamp(_dragSegIndex, 0, _segments.Count - 1);
            var seg = _segments[idx];
            double pillX = _dragMode switch
            {
                DragMode.SlideSingleClip => (TimeToX(seg.Start) + TimeToX(seg.End)) * 0.5,
                _ => playX
            };
            string pillLabel = _dragMode == DragMode.SlideSingleClip
                ? $"{FormatShort(seg.Start)} — {FormatShort(seg.End)}"
                : FormatShort(_dragMode == DragMode.TrimSegStart ? seg.Start : _dragMode == DragMode.TrimSegEnd ? seg.End : _currentTime);
            DrawFloatingTimePill(dc, dpi, pillX, pillLabel);
        }
    }

    private void RenderSingleClipTrack(DrawingContext dc, WpfRect trackRect, System.Windows.Media.Brush accentBrush)
    {
        var trackClip = new RectangleGeometry(trackRect, 7, 7);
        dc.PushClip(trackClip);
        var fullFilmRect = new WpfRect(TrackLeft - ScrollOffsetPx, TrackTop, ContentWidth, TrackHeight);
        DrawFilmstrip(dc, fullFilmRect, 0.0, _duration);

        // Dimmed + Diagonal-Hatched trimmed-out ends
        var seg = _segments[0];
        double sx = TimeToX(seg.Start);
        double ex = TimeToX(seg.End);
        var cutScrim = new SolidColorBrush(MediaColor.FromArgb(0xC6, 0x07, 0x09, 0x0E));
        cutScrim.Freeze();
        var hatchBrush = BuildDiagonalHatchBrush();

        double visLeftCutEnd = Math.Clamp(sx, TrackLeft, TrackRight);
        if (visLeftCutEnd - TrackLeft > 1.0)
        {
            var leftCut = new WpfRect(TrackLeft, TrackTop, visLeftCutEnd - TrackLeft, TrackHeight);
            dc.DrawRectangle(cutScrim, null, leftCut);
            dc.DrawRectangle(hatchBrush, null, leftCut);
        }
        double visRightCutStart = Math.Clamp(ex, TrackLeft, TrackRight);
        if (TrackRight - visRightCutStart > 1.0)
        {
            var rightCut = new WpfRect(visRightCutStart, TrackTop, TrackRight - visRightCutStart, TrackHeight);
            dc.DrawRectangle(cutScrim, null, rightCut);
            dc.DrawRectangle(hatchBrush, null, rightCut);
        }
        dc.Pop();

        // Active frame rails + chunky left/right handles
        double railStart = Math.Clamp(sx, TrackLeft, TrackRight);
        double railEnd = Math.Clamp(ex, TrackLeft, TrackRight);
        double w = Math.Max(0, railEnd - railStart);
        if (w > 1.0)
        {
            var selTint = new SolidColorBrush(MediaColor.FromArgb(0x12, 0x60, 0xCD, 0xFF));
            selTint.Freeze();
            dc.DrawRectangle(selTint, null, new WpfRect(railStart, TrackTop, w, TrackHeight));
            dc.DrawRectangle(accentBrush, null, new WpfRect(railStart, TrackTop, w, 3.0));
            dc.DrawRectangle(accentBrush, null, new WpfRect(railStart, TrackBottom - 3.0, w, 3.0));
        }

        bool lActive = _dragMode == DragMode.TrimSegStart || _hoverMode == DragMode.TrimSegStart;
        bool rActive = _dragMode == DragMode.TrimSegEnd || _hoverMode == DragMode.TrimSegEnd;
        if (sx >= TrackLeft - HandleWidth && sx <= TrackRight + HandleWidth)
            DrawTrimHandle(dc, new WpfRect(sx - HandleWidth, TrackTop, HandleWidth, TrackHeight), isLeft: true, accentBrush, lActive);
        if (ex >= TrackLeft - HandleWidth && ex <= TrackRight + HandleWidth)
            DrawTrimHandle(dc, new WpfRect(ex, TrackTop, HandleWidth, TrackHeight), isLeft: false, accentBrush, rActive);
    }

    private void RenderMultiClipSequenceTrack(DrawingContext dc, double dpi, System.Windows.Media.Brush accentBrush)
    {
        var rects = ComputeMultiClipRects();
        var dimBlueBrush = new SolidColorBrush(MediaColor.FromArgb(0x98, 0x60, 0xCD, 0xFF));
        var selectedTint = new SolidColorBrush(MediaColor.FromArgb(0x1A, 0x60, 0xCD, 0xFF));
        var badgeBg = new SolidColorBrush(MediaColor.FromArgb(0xD8, 0x0E, 0x11, 0x19));
        var gripBrush = new SolidColorBrush(MediaColor.FromArgb(0x88, 0xFF, 0xFF, 0xFF));
        dimBlueBrush.Freeze();
        selectedTint.Freeze();
        badgeBg.Freeze();
        gripBrush.Freeze();

        var badgeFont = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        foreach (var r in rects)
        {
            int i = r.Index;
            var seg = _segments[i];
            bool isSel = i == SelectedSegmentIndex;
            bool isBeingDragged = _dragMode == DragMode.ReorderClip && _dragSegIndex == i;

            var cardRect = new WpfRect(r.Left, TrackTop + 1, r.Width, TrackHeight - 2);
            var cardClip = new RectangleGeometry(cardRect, 6, 6);

            if (isBeingDragged) dc.PushOpacity(0.32);
            try
            {
                dc.PushClip(cardClip);
                DrawFilmstrip(dc, cardRect, seg.Start, seg.End);
                if (isSel) dc.DrawRectangle(selectedTint, null, cardRect);
                dc.Pop();

                var borderBrush = isSel ? accentBrush : dimBlueBrush;
                var borderPen = new MediaPen(borderBrush, isSel ? 2.4 : 1.4);
                borderPen.Freeze();
                dc.DrawRoundedRectangle(null, borderPen, cardRect, 6, 6);

                // Side trim grip bars inside selected clip
                if (isSel && r.Width >= 28)
                {
                    bool lAct = (_dragMode == DragMode.TrimSegStart && _dragSegIndex == i) || (_hoverMode == DragMode.TrimSegStart && _hoverSegIndex == i);
                    bool rAct = (_dragMode == DragMode.TrimSegEnd && _dragSegIndex == i) || (_hoverMode == DragMode.TrimSegEnd && _hoverSegIndex == i);
                    dc.DrawRoundedRectangle(lAct ? WpfBrushes.White : accentBrush, null, new WpfRect(r.Left + 2, TrackTop + 14, 4, TrackHeight - 28), 2, 2);
                    dc.DrawRoundedRectangle(rAct ? WpfBrushes.White : accentBrush, null, new WpfRect(r.Left + r.Width - 6, TrackTop + 14, 4, TrackHeight - 28), 2, 2);
                }

                // Clip badge: "#1 • 4.2с" (or "#1" if narrow)
                if (r.Width >= 26)
                {
                    string label = r.Width >= 78
                        ? $"#{i + 1} • {seg.Duration:0.0}s"
                        : $"#{i + 1}";
                    var ft = new FormattedText(label, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                        badgeFont, 10.5, isSel ? accentBrush : WpfBrushes.White, dpi);
                    var bRect = new WpfRect(r.Left + 8, TrackTop + 6, ft.Width + 8, ft.Height + 2);
                    dc.DrawRoundedRectangle(badgeBg, null, bRect, 3.5, 3.5);
                    dc.DrawText(ft, new WpfPoint(bRect.X + 4, bRect.Y + 1));
                }

                // Subtle 6-dot drag handle indicator at bottom center of clip so users immediately see it's draggable
                if (r.Width >= 46)
                {
                    double cx = r.Left + r.Width * 0.5;
                    double cy = TrackBottom - 9;
                    for (int dx = -6; dx <= 6; dx += 6)
                        dc.DrawEllipse(gripBrush, null, new WpfPoint(cx + dx, cy), 1.4, 1.4);
                }
            }
            finally
            {
                if (isBeingDragged) dc.Pop();
            }
        }

        // Draw crisp glowing drop-target insertion line + floating dragged clip ghost card
        if (_dragMode == DragMode.ReorderClip && _dragSegIndex >= 0 && _dragSegIndex < rects.Count)
        {
            double dropX = TrackLeft;
            if (_dropInsertIndex <= 0)
                dropX = TrackLeft - 1;
            else if (_dropInsertIndex >= rects.Count)
                dropX = rects[^1].Left + rects[^1].Width + 1;
            else
                dropX = rects[_dropInsertIndex].Left - MultiClipGap * 0.5;

            var dropGlow = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x66, 0x60, 0xCD, 0xFF)), 7.0);
            var dropLine = new MediaPen(WpfBrushes.White, 2.5);
            dropGlow.Freeze();
            dropLine.Freeze();
            dc.DrawLine(dropGlow, new WpfPoint(dropX, TrackTop - 4), new WpfPoint(dropX, TrackBottom + 4));
            dc.DrawLine(dropLine, new WpfPoint(dropX, TrackTop - 4), new WpfPoint(dropX, TrackBottom + 4));

            // Floating dragged clip ghost card
            var origRect = rects[_dragSegIndex];
            double gw = Math.Min(origRect.Width, 160);
            double gx = Math.Clamp(_dragGhostCenterX - gw * 0.5, TrackLeft, Math.Max(TrackLeft, TrackRight - gw));
            var ghostRect = new WpfRect(gx, TrackTop - 5, gw, TrackHeight - 6);
            var ghostBg = new SolidColorBrush(MediaColor.FromArgb(0xE0, 0x16, 0x22, 0x33));
            var ghostPen = new MediaPen(accentBrush, 2.0);
            ghostBg.Freeze();
            ghostPen.Freeze();
            dc.DrawRoundedRectangle(ghostBg, ghostPen, ghostRect, 6, 6);

            var gSeg = _segments[_dragSegIndex];
            var gText = new FormattedText($"#{_dragSegIndex + 1} • {FormatShort(gSeg.Start)}–{FormatShort(gSeg.End)}",
                CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, badgeFont, 11.0, WpfBrushes.White, dpi);
            dc.DrawText(gText, new WpfPoint(ghostRect.X + Math.Max(6, (ghostRect.Width - gText.Width) * 0.5), ghostRect.Y + (ghostRect.Height - gText.Height) * 0.5));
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

    private void DrawPanScrollbar(DrawingContext dc, System.Windows.Media.Brush accentBrush)
    {
        var track = GetPanScrollbarTrackRect();
        var thumb = GetPanScrollbarThumbRect();

        var trackBrush = new SolidColorBrush(MediaColor.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        trackBrush.Freeze();
        dc.DrawRoundedRectangle(trackBrush, null, track, 3, 3);

        bool active = _dragMode == DragMode.PanScrollbar || _hoverMode == DragMode.PanScrollbar;
        var thumbBrush = active
            ? accentBrush
            : new SolidColorBrush(MediaColor.FromArgb(0x9A, 0x60, 0xCD, 0xFF));
        if (!active && thumbBrush is SolidColorBrush scb) scb.Freeze();
        dc.DrawRoundedRectangle(thumbBrush, null, thumb, 3, 3);
    }

    private void DrawTimeRuler(DrawingContext dc, double dpi, System.Windows.Media.Brush labelBrush)
    {
        double total = VisibleTimelineDuration;
        double majorStep = ChooseMajorStep(total, ContentWidth);
        double minorStep = majorStep / 5.0;

        var minorPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x36, 0xFF, 0xFF, 0xFF)), 1.0);
        var majorPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x6E, 0xFF, 0xFF, 0xFF)), 1.0);
        minorPen.Freeze();
        majorPen.Freeze();

        var typeface = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        var rulerClip = new RectangleGeometry(new WpfRect(TrackLeft - 4, 0, TrackWidth + 8, RulerHeight + 2));
        dc.PushClip(rulerClip);
        try
        {
            int minorCount = (int)Math.Floor(total / minorStep) + 1;
            for (int i = 0; i <= minorCount; i++)
            {
                double t = i * minorStep;
                if (t > total + 0.001) break;
                double rawX = IsMultiClipSequence ? MultiClipSeqTimeToX(t) : TimeToX(t);
                if (rawX < TrackLeft - 40 || rawX > TrackRight + 40) continue;

                double x = Math.Round(rawX) + 0.5;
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
        finally
        {
            dc.Pop();
        }
    }

    private void DrawFilmstrip(DrawingContext dc, WpfRect rect, double sourceStart, double sourceEnd)
    {
        if (_thumbnails.Count > 0 && _duration > 0.05)
        {
            int count = Math.Clamp((int)Math.Ceiling(rect.Width / 58.0), 1, 64);
            double cellW = rect.Width / count;
            double span = Math.Max(0.01, sourceEnd - sourceStart);

            for (int i = 0; i < count; i++)
            {
                double cellX = rect.X + i * cellW;
                if (cellX + cellW < TrackLeft - 4 || cellX > TrackRight + 4) continue;
                double sampleSrc = sourceStart + ((i + 0.5) / count) * span;
                int thumbIdx = Math.Clamp((int)Math.Floor((sampleSrc / _duration) * _thumbnails.Count), 0, _thumbnails.Count - 1);
                var cell = new WpfRect(cellX, rect.Y, cellW + 0.6, rect.Height);
                dc.DrawImage(_thumbnails[thumbIdx], cell);
            }

            var sheen = new LinearGradientBrush(
                MediaColor.FromArgb(0x28, 0x00, 0x00, 0x00),
                MediaColor.FromArgb(0x18, 0x00, 0x00, 0x00),
                90);
            sheen.Freeze();
            dc.DrawRectangle(sheen, null, rect);
        }
        else
        {
            var grad = new LinearGradientBrush(
                MediaColor.FromRgb(0x1B, 0x20, 0x30),
                MediaColor.FromRgb(0x15, 0x18, 0x24),
                90);
            grad.Freeze();
            dc.DrawRectangle(grad, null, rect);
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

        dc.DrawLine(shadowPen, new WpfPoint(x, TrackTop - 3), new WpfPoint(x, TrackBottom + 5));
        dc.DrawLine(needlePen, new WpfPoint(x, TrackTop - 3), new WpfPoint(x, TrackBottom + 5));

        var cap = new StreamGeometry();
        using (var ctx = cap.Open())
        {
            ctx.BeginFigure(new WpfPoint(x - 6, TrackTop - 13), true, true);
            ctx.LineTo(new WpfPoint(x + 6, TrackTop - 13), true, false);
            ctx.LineTo(new WpfPoint(x + 6, TrackTop - 6), true, false);
            ctx.LineTo(new WpfPoint(x, TrackTop), true, false);
            ctx.LineTo(new WpfPoint(x - 6, TrackTop - 6), true, false);
        }
        cap.Freeze();
        var capBrush = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44));
        capBrush.Freeze();
        var capPen = new MediaPen(WpfBrushes.White, 1.0);
        capPen.Freeze();
        dc.DrawGeometry(capBrush, capPen, cap);
    }

    private void DrawFloatingTimePill(DrawingContext dc, double dpi, double anchorX, string text)
    {
        var typeface = new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 11.5, WpfBrushes.White, dpi);

        double pw = ft.Width + 14;
        double ph = ft.Height + 6;
        double px = Math.Clamp(anchorX - pw * 0.5, TrackLeft, TrackRight - pw);
        double py = 1;

        var bg = new SolidColorBrush(MediaColor.FromArgb(0xF0, 0x16, 0x19, 0x22));
        var border = new MediaPen(new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF)), 1.2);
        bg.Freeze();
        border.Freeze();

        dc.DrawRoundedRectangle(bg, border, new WpfRect(px, py, pw, ph), 5, 5);
        dc.DrawText(ft, new WpfPoint(px + 7, py + 3));
    }

    private static double ChooseMajorStep(double duration, double widthPx)
    {
        double targetCount = Math.Max(3.0, widthPx / 88.0);
        double rawStep = duration / targetCount;
        double[] steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600];
        foreach (double s in steps)
            if (s >= rawStep) return s;
        return 600;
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
