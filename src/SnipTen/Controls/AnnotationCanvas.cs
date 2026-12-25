using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfCursors = System.Windows.Input.Cursors;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Controls;

public sealed class AnnotationCanvas : FrameworkElement
{
    private enum HandleKind
    {
        None,
        Body,
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomRight,
        Bottom,
        BottomLeft,
        Left,
        LineStart,
        LineEnd,
        MagnifierSource,
        MagnifierCallout,
        MagnifierResize,
        TextResize,
        StepResize
    }

    private BitmapSource? _baseImage;
    private readonly List<AnnotationItem> _annotations = [];
    private readonly Stack<EditorSnapshot> _undoStack = new();
    private readonly Stack<EditorSnapshot> _redoStack = new();

    private EditorTool _activeTool = EditorTool.Pen;
    private double _zoomFactor = 1.0;

    // Active tool parameters
    public MediaColor PenColor { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public double PenThickness { get; set; } = 4.0;
    public MediaColor HighlighterColor { get; set; } = MediaColor.FromRgb(0xFF, 0xEB, 0x3B);
    public double HighlighterThickness { get; set; } = 22.0;
    public ShapeKind ActiveShapeKind { get; set; } = ShapeKind.Arrow;
    public MediaColor ShapeStrokeColor { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public MediaColor ShapeFillColor { get; set; } = Colors.Transparent;
    public double ShapeThickness { get; set; } = 4.0;

    public MediaColor TextColor { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public double TextFontSize { get; set; } = 24.0;
    public bool TextBold { get; set; } = true;
    public bool TextBackgroundPill { get; set; }

    public RedactionKind ActiveRedactionKind { get; set; } = RedactionKind.Pixelate;
    public int RedactionStrength { get; set; } = 12;

    public MediaColor StepMarkerColor { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public double StepMarkerRadius { get; set; } = 16.0;
    public MediaColor MagnifierBorderColor { get; set; } = MediaColor.FromRgb(0x60, 0xCD, 0xFF);
    public double MagnifierZoom { get; set; } = 2.5;
    public double MagnifierRadius { get; set; } = 78.0;
    public double SpotlightDimOpacity { get; set; } = 0.62;
    public MediaColor SpotlightBorderColor { get; set; } = MediaColor.FromRgb(0x60, 0xCD, 0xFF);
    private int _stepCounterOverride;

    public int NextStepNumber
    {
        get
        {
            if (_stepCounterOverride > 0) return _stepCounterOverride;
            int max = 0;
            foreach (var item in _annotations)
            {
                if (item is StepMarkerAnnotation sm && sm.Number > max)
                    max = sm.Number;
            }
            return max + 1;
        }
    }

    public void ResetStepCounter()
    {
        _stepCounterOverride = 1;
        StepCounterChanged?.Invoke(NextStepNumber);
    }

    // Interaction state
    private StrokeAnnotation? _activeStroke;
    private ShapeAnnotation? _activeShape;
    private RedactionAnnotation? _activeRedaction;
    private SpotlightAnnotation? _activeSpotlight;
    private MagnifierCalloutAnnotation? _activeMagnifier;
    private AnnotationItem? _selectedItem; // Shape, Redaction, Text, StepMarker, or MagnifierCallout
    private HandleKind _dragHandle = HandleKind.None;
    private WpfPoint _dragStartPt;
    private WpfPoint _dragOrigStart;
    private WpfPoint _dragOrigEnd;
    private double _dragOrigRadius;
    private WpfRect _dragOrigBounds;
    private List<WpfPoint>? _dragOrigPoints;
    private bool _isErasing;
    private bool _erasedAnyDuringDrag;
    private EditorSnapshot? _preInteractionSnapshot;
    private WpfPoint? _eraserCursorPos;

    // Crop state
    private bool _isCropping;
    private WpfRect _cropRect;
    private HandleKind _cropDragHandle = HandleKind.None;
    private WpfPoint _cropDragStartPt;
    private WpfRect _cropOrigRect;

    // Non-destructive pixel ruler state (never baked into exported image)
    private bool _isMeasuringRuler;
    private WpfPoint _rulerStartPt;
    private WpfPoint _rulerEndPt;
    private bool _hasRulerMeasurement;

    public BitmapSource? BaseImage => _baseImage;
    public IReadOnlyList<AnnotationItem> Annotations => _annotations;
    public bool HasImage => _baseImage != null;
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public bool HasAnnotations => _annotations.Count > 0;
    public bool IsCropping => _isCropping;

    public EditorTool ActiveTool
    {
        get => _activeTool;
        set
        {
            if (_activeTool == value) return;
            if (_activeTool == EditorTool.Crop && value != EditorTool.Crop)
            {
                CancelCropInternal(notify: true);
            }

            _activeTool = value;
            if (value is not (EditorTool.Select or EditorTool.Shape or EditorTool.Redact or EditorTool.Text or EditorTool.StepMarker or EditorTool.Magnifier or EditorTool.Spotlight))
            {
                _selectedItem = null;
            }
            if (value == EditorTool.Crop && _baseImage != null)
            {
                BeginCropInternal();
            }
            if (value != EditorTool.Ruler)
            {
                _isMeasuringRuler = false;
                _hasRulerMeasurement = false;
            }

            UpdateDefaultCursor();
            InvalidateVisual();
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            _zoomFactor = Math.Clamp(value, 0.1, 8.0);
            InvalidateVisual();
        }
    }

    public event Action? HistoryChanged;
    public event Action? DocumentModified;
    public event Action<bool>? CropModeChanged;
    public event Action? ImageDimensionsChanged;
    public event Action<WpfPoint, TextAnnotation?>? TextPlacementRequested;
    public event Action<int>? StepCounterChanged;

    public AnnotationCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        UseLayoutRounding = true;
    }

    public void LoadImage(BitmapSource image, IEnumerable<AnnotationItem>? initialAnnotations = null)
    {
        AnnotationRenderer.ClearCache();
        _baseImage = ScreenCaptureService.NormalizeTo96DpiBgra32(image);
        _annotations.Clear();
        if (initialAnnotations != null)
        {
            foreach (var item in initialAnnotations)
                _annotations.Add(item.Clone());
        }
        _undoStack.Clear();
        _redoStack.Clear();
        _selectedItem = null;
        _stepCounterOverride = 0;
        _activeStroke = null;
        _activeShape = null;
        _activeRedaction = null;
        _activeSpotlight = null;
        _activeMagnifier = null;
        CancelCropInternal(notify: true);

        Width = _baseImage.PixelWidth;
        Height = _baseImage.PixelHeight;

        InvalidateMeasure();
        InvalidateVisual();
        ImageDimensionsChanged?.Invoke();
        HistoryChanged?.Invoke();
        StepCounterChanged?.Invoke(NextStepNumber);
    }

    public void ClearDocument()
    {
        AnnotationRenderer.ClearCache();
        _baseImage = null;
        _annotations.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
        _selectedItem = null;
        CancelCropInternal(notify: true);
        Width = 0;
        Height = 0;
        InvalidateMeasure();
        InvalidateVisual();
        HistoryChanged?.Invoke();
    }

    public void CommitTextAnnotation(TextAnnotation? editingExisting, WpfPoint position, string text)
    {
        if (_baseImage == null) return;
        string trimmed = text.TrimEnd();

        if (editingExisting != null)
        {
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                PushUndoSnapshot();
                _annotations.Remove(editingExisting);
                if (_selectedItem == editingExisting) _selectedItem = null;
            }
            else
            {
                PushUndoSnapshot();
                editingExisting.Text = trimmed;
                editingExisting.Color = TextColor;
                editingExisting.FontSize = TextFontSize;
                editingExisting.IsBold = TextBold;
                editingExisting.HasBackgroundPill = TextBackgroundPill;
                _selectedItem = editingExisting;
            }
        }
        else if (!string.IsNullOrWhiteSpace(trimmed))
        {
            PushUndoSnapshot();
            var item = new TextAnnotation
            {
                Position = position,
                Text = trimmed,
                Color = TextColor,
                FontSize = TextFontSize,
                IsBold = TextBold,
                HasBackgroundPill = TextBackgroundPill
            };
            _annotations.Add(item);
            _selectedItem = item;
        }
        else
        {
            return;
        }

        InvalidateVisual();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
    }

    public BitmapSource? RenderFinalImage()
    {
        if (_baseImage == null) return null;
        return ImageExportService.RenderComposite(_baseImage, _annotations);
    }

    public void Undo()
    {
        if (_undoStack.Count == 0 || _baseImage == null) return;
        CancelCropInternal(notify: true);

        bool sizeChanged = false;
        var current = CaptureSnapshot();
        _redoStack.Push(current);

        var prev = _undoStack.Pop();
        if (prev.BaseImage.PixelWidth != _baseImage.PixelWidth || prev.BaseImage.PixelHeight != _baseImage.PixelHeight)
            sizeChanged = true;

        RestoreSnapshot(prev);
        if (sizeChanged) ImageDimensionsChanged?.Invoke();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
    }

    public void Redo()
    {
        if (_redoStack.Count == 0 || _baseImage == null) return;
        CancelCropInternal(notify: true);

        bool sizeChanged = false;
        var current = CaptureSnapshot();
        _undoStack.Push(current);

        var next = _redoStack.Pop();
        if (next.BaseImage.PixelWidth != _baseImage.PixelWidth || next.BaseImage.PixelHeight != _baseImage.PixelHeight)
            sizeChanged = true;

        RestoreSnapshot(next);
        if (sizeChanged) ImageDimensionsChanged?.Invoke();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
    }

    public void AddRedactionRegions(IEnumerable<WpfRect> rects)
    {
        if (_baseImage == null) return;
        var list = rects.Where(r => r.Width >= 4 && r.Height >= 4).ToList();
        if (list.Count == 0) return;

        PushUndoSnapshot();
        foreach (var r in list)
        {
            _annotations.Add(new RedactionAnnotation
            {
                Kind = ActiveRedactionKind,
                Start = r.TopLeft,
                End = r.BottomRight,
                Strength = RedactionStrength
            });
        }
        _selectedItem = null;
        InvalidateVisual();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
    }

    public void ReplaceWithRenderedImage(BitmapSource rendered)
    {
        if (_baseImage == null) return;
        PushUndoSnapshot();
        AnnotationRenderer.ClearCache();
        _baseImage = ScreenCaptureService.NormalizeTo96DpiBgra32(rendered);
        _annotations.Clear();
        _selectedItem = null;
        _stepCounterOverride = 0;
        Width = _baseImage.PixelWidth;
        Height = _baseImage.PixelHeight;
        InvalidateMeasure();
        InvalidateVisual();
        ImageDimensionsChanged?.Invoke();
        HistoryChanged?.Invoke();
        StepCounterChanged?.Invoke(NextStepNumber);
        DocumentModified?.Invoke();
    }

    public void EraseAllAnnotations()
    {
        if (_baseImage == null || _annotations.Count == 0) return;
        PushUndoSnapshot();
        _annotations.Clear();
        _selectedItem = null;
        InvalidateVisual();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
    }

    public bool DeleteSelectedShape()
    {
        if (_selectedItem == null) return false;
        PushUndoSnapshot();
        _annotations.Remove(_selectedItem);
        _selectedItem = null;
        InvalidateVisual();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
        return true;
    }

    public bool HasSelection => _selectedItem != null;

    /// <summary>
    /// Duplicates the selected annotation (Ctrl+D), offset by +18,+18 px; step markers get the next number.
    /// </summary>
    public bool DuplicateSelectedShape()
    {
        if (_selectedItem == null || _baseImage == null || _isCropping) return false;
        PushUndoSnapshot();
        var clone = CloneWithNewId(_selectedItem);
        clone.Translate(18, 18);
        if (clone is StepMarkerAnnotation sm)
        {
            sm.Number = NextStepNumber;
            _stepCounterOverride = 0;
        }
        _annotations.Add(clone);
        _selectedItem = clone;
        InvalidateVisual();
        HistoryChanged?.Invoke();
        StepCounterChanged?.Invoke(NextStepNumber);
        DocumentModified?.Invoke();
        return true;
    }

    private static AnnotationItem CloneWithNewId(AnnotationItem item) => item switch
    {
        StrokeAnnotation s => new StrokeAnnotation { Points = [.. s.Points], Color = s.Color, Thickness = s.Thickness, IsHighlighter = s.IsHighlighter },
        ShapeAnnotation s => new ShapeAnnotation { Kind = s.Kind, Start = s.Start, End = s.End, StrokeColor = s.StrokeColor, FillColor = s.FillColor, Thickness = s.Thickness },
        TextAnnotation t => new TextAnnotation { Position = t.Position, Text = t.Text, Color = t.Color, FontSize = t.FontSize, IsBold = t.IsBold, HasBackgroundPill = t.HasBackgroundPill },
        RedactionAnnotation r => new RedactionAnnotation { Kind = r.Kind, Start = r.Start, End = r.End, Strength = r.Strength },
        StepMarkerAnnotation m => new StepMarkerAnnotation { Center = m.Center, Number = m.Number, Color = m.Color, Radius = m.Radius },
        MagnifierCalloutAnnotation g => new MagnifierCalloutAnnotation { SourceCenter = g.SourceCenter, CalloutCenter = g.CalloutCenter, CalloutRadius = g.CalloutRadius, ZoomFactor = g.ZoomFactor, BorderColor = g.BorderColor, BorderThickness = g.BorderThickness },
        _ => item.Clone()
    };

    public void DeselectShape()
    {
        if (_selectedItem != null)
        {
            _selectedItem = null;
            InvalidateVisual();
        }
    }

    public void BeginCrop()
    {
        if (_baseImage == null) return;
        _activeTool = EditorTool.Crop;
        BeginCropInternal();
    }

    private void BeginCropInternal()
    {
        if (_baseImage == null) return;
        _selectedItem = null;
        _isCropping = true;
        _cropRect = new WpfRect(0, 0, _baseImage.PixelWidth, _baseImage.PixelHeight);
        UpdateDefaultCursor();
        InvalidateVisual();
        CropModeChanged?.Invoke(true);
    }

    public void ApplyCrop()
    {
        if (!_isCropping || _baseImage == null) return;

        int x = Math.Clamp((int)Math.Round(_cropRect.X), 0, Math.Max(0, _baseImage.PixelWidth - 1));
        int y = Math.Clamp((int)Math.Round(_cropRect.Y), 0, Math.Max(0, _baseImage.PixelHeight - 1));
        int w = Math.Clamp((int)Math.Round(_cropRect.Width), 1, _baseImage.PixelWidth - x);
        int h = Math.Clamp((int)Math.Round(_cropRect.Height), 1, _baseImage.PixelHeight - y);

        bool changed = x != 0 || y != 0 || w != _baseImage.PixelWidth || h != _baseImage.PixelHeight;
        if (changed && w >= 4 && h >= 4)
        {
            PushUndoSnapshot();
            AnnotationRenderer.ClearCache();
            _baseImage = ScreenCaptureService.CropBitmap(_baseImage, new Int32Rect(x, y, w, h));
            foreach (var item in _annotations)
            {
                item.Translate(-x, -y);
            }
            Width = _baseImage.PixelWidth;
            Height = _baseImage.PixelHeight;
            InvalidateMeasure();
            ImageDimensionsChanged?.Invoke();
            HistoryChanged?.Invoke();
            DocumentModified?.Invoke();
        }

        CancelCropInternal(notify: true);
    }

    public void CancelCrop() => CancelCropInternal(notify: true);

    public bool NudgeCropRect(int dx, int dy, bool resize, bool topLeftEdge = false)
    {
        if (!_isCropping || _baseImage == null) return false;
        var cur = new Int32Rect(
            (int)Math.Round(_cropRect.X),
            (int)Math.Round(_cropRect.Y),
            (int)Math.Round(_cropRect.Width),
            (int)Math.Round(_cropRect.Height));
        var next = ImageExportService.NudgeSelectionRect(
            cur, _baseImage.PixelWidth, _baseImage.PixelHeight, dx, dy, resize, topLeftEdge, minSize: 8);
        _cropRect = new WpfRect(next.X, next.Y, next.Width, next.Height);
        InvalidateVisual();
        return true;
    }

    public bool NudgeSelectedItem(int dx, int dy)
    {
        if (_selectedItem == null || _baseImage == null || _isCropping) return false;
        PushUndoSnapshot();
        _selectedItem.Translate(dx, dy);
        InvalidateVisual();
        HistoryChanged?.Invoke();
        DocumentModified?.Invoke();
        return true;
    }

    private void CancelCropInternal(bool notify)
    {
        if (!_isCropping) return;
        _isCropping = false;
        _cropDragHandle = HandleKind.None;
        if (_activeTool == EditorTool.Crop)
            _activeTool = EditorTool.Select;
        UpdateDefaultCursor();
        InvalidateVisual();
        if (notify)
            CropModeChanged?.Invoke(false);
    }

    private EditorSnapshot CaptureSnapshot()
    {
        return new EditorSnapshot
        {
            BaseImage = _baseImage!,
            Annotations = _annotations.Select(a => a.Clone()).ToList()
        };
    }

    private void PushUndoSnapshot(EditorSnapshot? preCaptured = null)
    {
        if (_baseImage == null) return;
        _undoStack.Push(preCaptured ?? CaptureSnapshot());
        _redoStack.Clear();

        // Cap undo history to keep memory footprint lean
        if (_undoStack.Count > 25)
        {
            var recent = _undoStack.Take(25).Reverse().ToList();
            _undoStack.Clear();
            foreach (var snap in recent) _undoStack.Push(snap);
        }
    }

    private void RestoreSnapshot(EditorSnapshot snapshot)
    {
        AnnotationRenderer.ClearCache();
        _baseImage = snapshot.BaseImage;
        _annotations.Clear();
        _annotations.AddRange(snapshot.Annotations.Select(a => a.Clone()));
        _selectedItem = null;
        _stepCounterOverride = 0;
        Width = _baseImage.PixelWidth;
        Height = _baseImage.PixelHeight;
        InvalidateMeasure();
        InvalidateVisual();
        StepCounterChanged?.Invoke(NextStepNumber);
    }

    private void UpdateDefaultCursor()
    {
        Cursor = _activeTool switch
        {
            EditorTool.Pen => WpfCursors.Pen,
            EditorTool.Highlighter => WpfCursors.Pen,
            EditorTool.Shape => WpfCursors.Cross,
            EditorTool.Redact => WpfCursors.Cross,
            EditorTool.Spotlight => WpfCursors.Cross,
            EditorTool.Text => WpfCursors.IBeam,
            EditorTool.StepMarker => WpfCursors.Hand,
            EditorTool.Magnifier => WpfCursors.Cross,
            EditorTool.Eraser => WpfCursors.None,
            EditorTool.Crop => WpfCursors.Cross,
            EditorTool.Ruler => WpfCursors.Cross,
            _ => WpfCursors.Arrow
        };
    }

    private double HandleHitRadius => Math.Max(8.0, 10.0 / _zoomFactor);

    protected override void OnMouseLeftButtonDown(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_baseImage == null) return;

        Focus();
        var pt = ClampToImage(e.GetPosition(this));

        if (_isCropping)
        {
            _cropDragHandle = HitTestCropHandle(pt);
            if (_cropDragHandle != HandleKind.None)
            {
                _cropDragStartPt = pt;
                _cropOrigRect = _cropRect;
                CaptureMouse();
            }
            e.Handled = true;
            return;
        }

        // Double-click existing text in Select or Text mode to edit it inline
        if (e.ClickCount == 2 && (_activeTool == EditorTool.Select || _activeTool == EditorTool.Text))
        {
            var hitText = FindTopmostSelectableAt(pt) as TextAnnotation;
            if (hitText != null)
            {
                TextPlacementRequested?.Invoke(hitText.Position, hitText);
                e.Handled = true;
                return;
            }
        }

        // Manipulate handles / body of already-selected item
        if (_selectedItem != null && _activeTool is EditorTool.Select or EditorTool.Shape or EditorTool.Redact or EditorTool.Magnifier or EditorTool.Spotlight or EditorTool.Text or EditorTool.StepMarker)
        {
            var handle = HitTestSelectedItemHandle(_selectedItem, pt);
            if (handle != HandleKind.None)
            {
                BeginSelectedItemDrag(_selectedItem, handle, pt);
                e.Handled = true;
                return;
            }
        }

        switch (_activeTool)
        {
            case EditorTool.Select:
            {
                var hit = FindTopmostSelectableAt(pt);
                _selectedItem = hit;
                if (hit != null)
                {
                    BeginSelectedItemDrag(hit, HandleKind.Body, pt);
                }
                InvalidateVisual();
                break;
            }

            case EditorTool.Pen:
            case EditorTool.Highlighter:
            {
                _selectedItem = null;
                _preInteractionSnapshot = CaptureSnapshot();
                bool isHi = _activeTool == EditorTool.Highlighter;
                _activeStroke = new StrokeAnnotation
                {
                    Color = isHi ? HighlighterColor : PenColor,
                    Thickness = isHi ? HighlighterThickness : PenThickness,
                    IsHighlighter = isHi,
                    Points = [pt]
                };
                _annotations.Add(_activeStroke);
                CaptureMouse();
                InvalidateVisual();
                break;
            }

            case EditorTool.Shape:
            {
                _selectedItem = null;
                _preInteractionSnapshot = CaptureSnapshot();
                _activeShape = new ShapeAnnotation
                {
                    Kind = ActiveShapeKind,
                    Start = pt,
                    End = pt,
                    StrokeColor = ShapeStrokeColor,
                    FillColor = (ActiveShapeKind is ShapeKind.Line or ShapeKind.Arrow) ? Colors.Transparent : ShapeFillColor,
                    Thickness = ShapeThickness
                };
                _annotations.Add(_activeShape);
                CaptureMouse();
                InvalidateVisual();
                break;
            }

            case EditorTool.Redact:
            {
                _selectedItem = null;
                _preInteractionSnapshot = CaptureSnapshot();
                _activeRedaction = new RedactionAnnotation
                {
                    Kind = ActiveRedactionKind,
                    Start = pt,
                    End = pt,
                    Strength = RedactionStrength
                };
                _annotations.Add(_activeRedaction);
                CaptureMouse();
                InvalidateVisual();
                break;
            }

            case EditorTool.Spotlight:
            {
                _selectedItem = null;
                _preInteractionSnapshot = CaptureSnapshot();
                _activeSpotlight = new SpotlightAnnotation
                {
                    Start = pt,
                    End = pt,
                    DimOpacity = Math.Clamp(SpotlightDimOpacity, 0.25, 0.90),
                    BorderColor = SpotlightBorderColor
                };
                _annotations.Add(_activeSpotlight);
                CaptureMouse();
                InvalidateVisual();
                break;
            }

            case EditorTool.Text:
            {
                var hitText = FindTopmostSelectableAt(pt) as TextAnnotation;
                if (hitText != null)
                {
                    _selectedItem = hitText;
                    BeginSelectedItemDrag(hitText, HandleKind.Body, pt);
                    InvalidateVisual();
                }
                else
                {
                    _selectedItem = null;
                    InvalidateVisual();
                    TextPlacementRequested?.Invoke(pt, null);
                }
                break;
            }

            case EditorTool.StepMarker:
            {
                var hitStep = FindTopmostSelectableAt(pt) as StepMarkerAnnotation;
                if (hitStep != null)
                {
                    _selectedItem = hitStep;
                    BeginSelectedItemDrag(hitStep, HandleKind.Body, pt);
                    InvalidateVisual();
                }
                else
                {
                    PushUndoSnapshot();
                    int num = NextStepNumber;
                    _stepCounterOverride = 0;
                    var marker = new StepMarkerAnnotation
                    {
                        Center = pt,
                        Number = num,
                        Color = StepMarkerColor,
                        Radius = StepMarkerRadius
                    };
                    _annotations.Add(marker);
                    _selectedItem = marker;
                    InvalidateVisual();
                    HistoryChanged?.Invoke();
                    StepCounterChanged?.Invoke(NextStepNumber);
                    DocumentModified?.Invoke();
                }
                break;
            }

            case EditorTool.Magnifier:
            {
                var hitMag = FindTopmostSelectableAt(pt) as MagnifierCalloutAnnotation;
                if (hitMag != null)
                {
                    _selectedItem = hitMag;
                    var h = HitTestSelectedItemHandle(hitMag, pt);
                    BeginSelectedItemDrag(hitMag, h != HandleKind.None ? h : HandleKind.MagnifierCallout, pt);
                    InvalidateVisual();
                }
                else
                {
                    _selectedItem = null;
                    _preInteractionSnapshot = CaptureSnapshot();
                    _activeMagnifier = new MagnifierCalloutAnnotation
                    {
                        SourceCenter = pt,
                        CalloutCenter = pt,
                        CalloutRadius = MagnifierRadius,
                        ZoomFactor = MagnifierZoom,
                        BorderColor = MagnifierBorderColor,
                        BorderThickness = 3.0
                    };
                    _annotations.Add(_activeMagnifier);
                    CaptureMouse();
                    InvalidateVisual();
                }
                break;
            }

            case EditorTool.Ruler:
            {
                _selectedItem = null;
                _isMeasuringRuler = true;
                _hasRulerMeasurement = true;
                _rulerStartPt = pt;
                _rulerEndPt = pt;
                CaptureMouse();
                InvalidateVisual();
                break;
            }

            case EditorTool.Eraser:
            {
                _selectedItem = null;
                _isErasing = true;
                _erasedAnyDuringDrag = false;
                _preInteractionSnapshot = CaptureSnapshot();
                _eraserCursorPos = pt;
                EraseAtPoint(pt);
                CaptureMouse();
                InvalidateVisual();
                break;
            }
        }

        e.Handled = true;
    }

    private void BeginSelectedItemDrag(AnnotationItem item, HandleKind handle, WpfPoint pt)
    {
        _dragHandle = handle;
        _dragStartPt = pt;
        _preInteractionSnapshot = CaptureSnapshot();

        switch (item)
        {
            case ShapeAnnotation s:
                _dragOrigStart = s.Start;
                _dragOrigEnd = s.End;
                break;
            case RedactionAnnotation r:
                _dragOrigStart = r.Start;
                _dragOrigEnd = r.End;
                break;
            case SpotlightAnnotation sp:
                _dragOrigStart = sp.Start;
                _dragOrigEnd = sp.End;
                break;
            case TextAnnotation t:
                _dragOrigStart = t.Position;
                _dragOrigEnd = t.Position;
                _dragOrigRadius = t.FontSize;
                _dragOrigBounds = t.GetBounds();
                break;
            case StepMarkerAnnotation sm:
                _dragOrigStart = sm.Center;
                _dragOrigEnd = sm.Center;
                _dragOrigRadius = sm.Radius;
                break;
            case StrokeAnnotation st:
                _dragOrigPoints = [.. st.Points];
                _dragOrigStart = st.Points.Count > 0 ? st.Points[0] : pt;
                _dragOrigEnd = _dragOrigStart;
                break;
            case MagnifierCalloutAnnotation mag:
                _dragOrigStart = mag.SourceCenter;
                _dragOrigEnd = mag.CalloutCenter;
                _dragOrigRadius = mag.CalloutRadius;
                break;
        }

        CaptureMouse();
    }

    protected override void OnMouseMove(WpfMouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_baseImage == null) return;

        var pt = ClampToImage(e.GetPosition(this));

        if (_activeTool == EditorTool.Eraser)
        {
            _eraserCursorPos = pt;
            InvalidateVisual();
        }

        if (_isCropping)
        {
            if (_cropDragHandle != HandleKind.None && IsMouseCaptured)
            {
                UpdateCropRect(pt);
                InvalidateVisual();
            }
            else
            {
                Cursor = CursorForHandle(HitTestCropHandle(pt));
            }
            return;
        }

        if (_isMeasuringRuler && IsMouseCaptured)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                double dx = pt.X - _rulerStartPt.X;
                double dy = pt.Y - _rulerStartPt.Y;
                double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                double len = Math.Sqrt(dx * dx + dy * dy);
                _rulerEndPt = ClampToImage(new WpfPoint(_rulerStartPt.X + Math.Cos(angle) * len, _rulerStartPt.Y + Math.Sin(angle) * len));
            }
            else
            {
                _rulerEndPt = pt;
            }
            InvalidateVisual();
            return;
        }

        if (_activeStroke != null && IsMouseCaptured)
        {
            var last = _activeStroke.Points[^1];
            double dx = pt.X - last.X;
            double dy = pt.Y - last.Y;
            if (dx * dx + dy * dy >= 2.25)
            {
                _activeStroke.Points.Add(pt);
                InvalidateVisual();
            }
            return;
        }

        if (_activeShape != null && IsMouseCaptured)
        {
            bool constrain = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _activeShape.End = constrain ? ConstrainShapeEnd(_activeShape.Kind, _activeShape.Start, pt) : pt;
            InvalidateVisual();
            return;
        }

        if (_activeRedaction != null && IsMouseCaptured)
        {
            _activeRedaction.End = pt;
            InvalidateVisual();
            return;
        }

        if (_activeSpotlight != null && IsMouseCaptured)
        {
            _activeSpotlight.End = pt;
            InvalidateVisual();
            return;
        }

        if (_activeMagnifier != null && IsMouseCaptured)
        {
            _activeMagnifier.CalloutCenter = pt;
            InvalidateVisual();
            return;
        }

        if (_selectedItem != null && _dragHandle != HandleKind.None && IsMouseCaptured)
        {
            ApplySelectedItemDrag(_selectedItem, pt);
            InvalidateVisual();
            return;
        }

        if (_isErasing && IsMouseCaptured)
        {
            EraseAtPoint(pt);
            InvalidateVisual();
            return;
        }

        // Hover cursor feedback
        if (_activeTool is EditorTool.Select or EditorTool.Shape or EditorTool.Redact or EditorTool.Text or EditorTool.Magnifier or EditorTool.Spotlight)
        {
            if (_selectedItem != null)
            {
                var h = HitTestSelectedItemHandle(_selectedItem, pt);
                if (h != HandleKind.None)
                {
                    Cursor = CursorForHandle(h);
                    return;
                }
            }

            if (_activeTool == EditorTool.Select)
                Cursor = FindTopmostSelectableAt(pt) != null ? WpfCursors.SizeAll : WpfCursors.Arrow;
            else if (_activeTool == EditorTool.Text)
                Cursor = FindTopmostSelectableAt(pt) is TextAnnotation ? WpfCursors.SizeAll : WpfCursors.IBeam;
            else
                Cursor = WpfCursors.Cross;
        }
    }

    protected override void OnMouseLeftButtonUp(WpfMouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;

        ReleaseMouseCapture();

        if (_isCropping)
        {
            _cropDragHandle = HandleKind.None;
            return;
        }

        if (_isMeasuringRuler)
        {
            _isMeasuringRuler = false;
            double dx = _rulerEndPt.X - _rulerStartPt.X;
            double dy = _rulerEndPt.Y - _rulerStartPt.Y;
            if (dx * dx + dy * dy < 9.0) _hasRulerMeasurement = false;
            InvalidateVisual();
            return;
        }

        if (_activeStroke != null)
        {
            PushUndoSnapshot(_preInteractionSnapshot);
            _activeStroke = null;
            _preInteractionSnapshot = null;
            HistoryChanged?.Invoke();
            DocumentModified?.Invoke();
            InvalidateVisual();
            return;
        }

        if (_activeShape != null)
        {
            double dx = _activeShape.End.X - _activeShape.Start.X;
            double dy = _activeShape.End.Y - _activeShape.Start.Y;
            if (dx * dx + dy * dy < 9.0)
            {
                _annotations.Remove(_activeShape);
            }
            else
            {
                PushUndoSnapshot(_preInteractionSnapshot);
                _selectedItem = _activeShape;
                HistoryChanged?.Invoke();
                DocumentModified?.Invoke();
            }
            _activeShape = null;
            _preInteractionSnapshot = null;
            InvalidateVisual();
            return;
        }

        if (_activeRedaction != null)
        {
            var r = _activeRedaction.NormalizedRect;
            if (r.Width < 4 || r.Height < 4)
            {
                _annotations.Remove(_activeRedaction);
            }
            else
            {
                PushUndoSnapshot(_preInteractionSnapshot);
                _selectedItem = _activeRedaction;
                HistoryChanged?.Invoke();
                DocumentModified?.Invoke();
            }
            _activeRedaction = null;
            _preInteractionSnapshot = null;
            InvalidateVisual();
            return;
        }

        if (_activeSpotlight != null)
        {
            var r = _activeSpotlight.NormalizedRect;
            if (r.Width < 8 || r.Height < 8)
            {
                _annotations.Remove(_activeSpotlight);
            }
            else
            {
                PushUndoSnapshot(_preInteractionSnapshot);
                _selectedItem = _activeSpotlight;
                HistoryChanged?.Invoke();
                DocumentModified?.Invoke();
            }
            _activeSpotlight = null;
            _preInteractionSnapshot = null;
            InvalidateVisual();
            return;
        }

        if (_activeMagnifier != null)
        {
            double dx = _activeMagnifier.CalloutCenter.X - _activeMagnifier.SourceCenter.X;
            double dy = _activeMagnifier.CalloutCenter.Y - _activeMagnifier.SourceCenter.Y;
            if (dx * dx + dy * dy < 24.0 * 24.0 && _baseImage != null)
            {
                // Single-click auto-placement: offset callout neatly beside the detail inside image bounds
                double r = _activeMagnifier.EffectiveCalloutRadius;
                double offset = r + _activeMagnifier.SourceRadius + 28.0;
                double cx = _activeMagnifier.SourceCenter.X + offset <= _baseImage.PixelWidth - r - 8
                    ? _activeMagnifier.SourceCenter.X + offset
                    : Math.Max(r + 8, _activeMagnifier.SourceCenter.X - offset);
                double cy = _activeMagnifier.SourceCenter.Y - offset * 0.55 >= r + 8
                    ? _activeMagnifier.SourceCenter.Y - offset * 0.55
                    : Math.Min(_baseImage.PixelHeight - r - 8, _activeMagnifier.SourceCenter.Y + offset * 0.55);
                _activeMagnifier.CalloutCenter = new WpfPoint(
                    Math.Clamp(cx, r + 4, Math.Max(r + 4, _baseImage.PixelWidth - r - 4)),
                    Math.Clamp(cy, r + 4, Math.Max(r + 4, _baseImage.PixelHeight - r - 4)));
            }

            PushUndoSnapshot(_preInteractionSnapshot);
            _selectedItem = _activeMagnifier;
            _activeMagnifier = null;
            _preInteractionSnapshot = null;
            HistoryChanged?.Invoke();
            DocumentModified?.Invoke();
            InvalidateVisual();
            return;
        }

        if (_selectedItem != null && _dragHandle != HandleKind.None)
        {
            bool moved = _selectedItem switch
            {
                ShapeAnnotation s => s.Start != _dragOrigStart || s.End != _dragOrigEnd,
                RedactionAnnotation r => r.Start != _dragOrigStart || r.End != _dragOrigEnd,
                SpotlightAnnotation sp => sp.Start != _dragOrigStart || sp.End != _dragOrigEnd,
                TextAnnotation t => t.Position != _dragOrigStart || Math.Abs(t.FontSize - _dragOrigRadius) > 0.2,
                StepMarkerAnnotation sm => sm.Center != _dragOrigStart || Math.Abs(sm.Radius - _dragOrigRadius) > 0.2,
                StrokeAnnotation st => st.Points.Count > 0 && st.Points[0] != _dragOrigStart,
                MagnifierCalloutAnnotation mag => mag.SourceCenter != _dragOrigStart || mag.CalloutCenter != _dragOrigEnd || Math.Abs(mag.CalloutRadius - _dragOrigRadius) > 0.5,
                _ => false
            };

            if (moved)
            {
                PushUndoSnapshot(_preInteractionSnapshot);
                HistoryChanged?.Invoke();
                DocumentModified?.Invoke();
            }
            _dragHandle = HandleKind.None;
            _preInteractionSnapshot = null;
            InvalidateVisual();
            return;
        }

        if (_isErasing)
        {
            _isErasing = false;
            if (_erasedAnyDuringDrag)
            {
                PushUndoSnapshot(_preInteractionSnapshot);
                HistoryChanged?.Invoke();
                DocumentModified?.Invoke();
            }
            _preInteractionSnapshot = null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(WpfMouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_eraserCursorPos.HasValue)
        {
            _eraserCursorPos = null;
            InvalidateVisual();
        }
    }

    private WpfPoint ClampToImage(WpfPoint pt)
    {
        if (_baseImage == null) return pt;
        return new WpfPoint(
            Math.Clamp(pt.X, 0, _baseImage.PixelWidth),
            Math.Clamp(pt.Y, 0, _baseImage.PixelHeight));
    }

    private void EraseAtPoint(WpfPoint pt)
    {
        double tol = Math.Max(10.0, 12.0 / _zoomFactor);
        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            if (_annotations[i].HitTest(pt, tol))
            {
                _annotations.RemoveAt(i);
                _erasedAnyDuringDrag = true;
            }
        }
    }

    private AnnotationItem? FindTopmostSelectableAt(WpfPoint pt)
    {
        double tol = Math.Max(8.0, 10.0 / _zoomFactor);
        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            var item = _annotations[i];
            if (item is ShapeAnnotation or RedactionAnnotation or SpotlightAnnotation or TextAnnotation or StepMarkerAnnotation or MagnifierCalloutAnnotation && item.HitTest(pt, tol))
                return item;
            // Pen / highlighter strokes are selectable and movable only with the Select tool
            if (_activeTool == EditorTool.Select && item is StrokeAnnotation && item.HitTest(pt, tol))
                return item;
        }
        return null;
    }

    private HandleKind HitTestSelectedItemHandle(AnnotationItem item, WpfPoint pt)
    {
        double r = HandleHitRadius;
        double rSq = r * r;

        if (item is TextAnnotation text)
        {
            var tb = text.GetBounds();
            if (StrokeAnnotation.DistanceSquared(pt, tb.BottomRight) <= rSq * 1.3)
                return HandleKind.TextResize;
            return text.HitTest(pt, r * 0.5) ? HandleKind.Body : HandleKind.None;
        }

        if (item is StepMarkerAnnotation sm)
        {
            var rp = new WpfPoint(sm.Center.X + sm.Radius + 4.0 / _zoomFactor, sm.Center.Y);
            if (StrokeAnnotation.DistanceSquared(pt, rp) <= rSq * 1.2)
                return HandleKind.StepResize;
            return sm.HitTest(pt, r * 0.4) ? HandleKind.Body : HandleKind.None;
        }

        if (item is StrokeAnnotation stroke)
            return stroke.HitTest(pt, r) || stroke.GetBounds().Contains(pt) ? HandleKind.Body : HandleKind.None;

        if (item is MagnifierCalloutAnnotation mag)
        {
            var resizePt = new WpfPoint(mag.CalloutCenter.X + mag.EffectiveCalloutRadius, mag.CalloutCenter.Y);
            if (StrokeAnnotation.DistanceSquared(pt, resizePt) <= rSq * 1.4)
                return HandleKind.MagnifierResize;
            double sr = mag.SourceRadius + r * 0.6;
            if (StrokeAnnotation.DistanceSquared(pt, mag.SourceCenter) <= sr * sr)
                return HandleKind.MagnifierSource;
            double cr = mag.EffectiveCalloutRadius + r * 0.4;
            if (StrokeAnnotation.DistanceSquared(pt, mag.CalloutCenter) <= cr * cr)
                return HandleKind.MagnifierCallout;
            if (mag.HitTest(pt, r))
                return HandleKind.Body;
            return HandleKind.None;
        }

        if (item is ShapeAnnotation shape && shape.Kind is ShapeKind.Line or ShapeKind.Arrow)
        {
            if (StrokeAnnotation.DistanceSquared(pt, shape.Start) <= rSq) return HandleKind.LineStart;
            if (StrokeAnnotation.DistanceSquared(pt, shape.End) <= rSq) return HandleKind.LineEnd;
            if (shape.HitTest(pt, r)) return HandleKind.Body;
            return HandleKind.None;
        }

        WpfRect rect = item switch
        {
            ShapeAnnotation s => s.NormalizedRect,
            RedactionAnnotation rd => rd.NormalizedRect,
            SpotlightAnnotation sp => sp.NormalizedRect,
            _ => WpfRect.Empty
        };

        if (rect.IsEmpty) return HandleKind.None;

        foreach (var (kind, hp) in GetRectHandles(rect))
        {
            if (StrokeAnnotation.DistanceSquared(pt, hp) <= rSq)
                return kind;
        }

        if (item.HitTest(pt, r) || rect.Contains(pt))
            return HandleKind.Body;

        return HandleKind.None;
    }

    private void ApplySelectedItemDrag(AnnotationItem item, WpfPoint current)
    {
        double dx = current.X - _dragStartPt.X;
        double dy = current.Y - _dragStartPt.Y;

        if (item is TextAnnotation text)
        {
            if (_dragHandle == HandleKind.TextResize)
            {
                double origH = Math.Max(8.0, _dragOrigBounds.Height);
                double newH = Math.Max(8.0, current.Y - _dragOrigBounds.Top);
                text.FontSize = Math.Clamp(Math.Round(_dragOrigRadius * (newH / origH)), 10.0, 120.0);
                return;
            }
            text.Position = new WpfPoint(_dragOrigStart.X + dx, _dragOrigStart.Y + dy);
            return;
        }

        if (item is StepMarkerAnnotation sm)
        {
            if (_dragHandle == HandleKind.StepResize)
            {
                double newR = Math.Sqrt(StrokeAnnotation.DistanceSquared(current, sm.Center));
                sm.Radius = Math.Clamp(Math.Round(newR), 10.0, 48.0);
                return;
            }
            sm.Center = new WpfPoint(_dragOrigStart.X + dx, _dragOrigStart.Y + dy);
            return;
        }

        if (item is StrokeAnnotation stroke && _dragOrigPoints != null)
        {
            for (int i = 0; i < stroke.Points.Count && i < _dragOrigPoints.Count; i++)
                stroke.Points[i] = new WpfPoint(_dragOrigPoints[i].X + dx, _dragOrigPoints[i].Y + dy);
            return;
        }

        if (item is MagnifierCalloutAnnotation mag)
        {
            switch (_dragHandle)
            {
                case HandleKind.MagnifierSource:
                    mag.SourceCenter = ClampToImage(new WpfPoint(_dragOrigStart.X + dx, _dragOrigStart.Y + dy));
                    break;
                case HandleKind.MagnifierCallout:
                    mag.CalloutCenter = ClampToImage(new WpfPoint(_dragOrigEnd.X + dx, _dragOrigEnd.Y + dy));
                    break;
                case HandleKind.MagnifierResize:
                    double newR = Math.Sqrt(StrokeAnnotation.DistanceSquared(current, mag.CalloutCenter));
                    mag.CalloutRadius = Math.Clamp(newR, 36.0, 180.0);
                    break;
                default:
                    mag.SourceCenter = new WpfPoint(_dragOrigStart.X + dx, _dragOrigStart.Y + dy);
                    mag.CalloutCenter = new WpfPoint(_dragOrigEnd.X + dx, _dragOrigEnd.Y + dy);
                    break;
            }
            return;
        }

        WpfPoint newStart, newEnd;
        if (_dragHandle == HandleKind.Body)
        {
            newStart = new WpfPoint(_dragOrigStart.X + dx, _dragOrigStart.Y + dy);
            newEnd = new WpfPoint(_dragOrigEnd.X + dx, _dragOrigEnd.Y + dy);
        }
        else if (_dragHandle == HandleKind.LineStart)
        {
            newStart = current;
            newEnd = _dragOrigEnd;
        }
        else if (_dragHandle == HandleKind.LineEnd)
        {
            newStart = _dragOrigStart;
            newEnd = current;
        }
        else
        {
            double left = Math.Min(_dragOrigStart.X, _dragOrigEnd.X);
            double right = Math.Max(_dragOrigStart.X, _dragOrigEnd.X);
            double top = Math.Min(_dragOrigStart.Y, _dragOrigEnd.Y);
            double bottom = Math.Max(_dragOrigStart.Y, _dragOrigEnd.Y);

            switch (_dragHandle)
            {
                case HandleKind.TopLeft: left = current.X; top = current.Y; break;
                case HandleKind.Top: top = current.Y; break;
                case HandleKind.TopRight: right = current.X; top = current.Y; break;
                case HandleKind.Right: right = current.X; break;
                case HandleKind.BottomRight: right = current.X; bottom = current.Y; break;
                case HandleKind.Bottom: bottom = current.Y; break;
                case HandleKind.BottomLeft: left = current.X; bottom = current.Y; break;
                case HandleKind.Left: left = current.X; break;
            }

            newStart = new WpfPoint(left, top);
            newEnd = new WpfPoint(right, bottom);
        }

        if (item is ShapeAnnotation s)
        {
            s.Start = newStart;
            s.End = newEnd;
        }
        else if (item is RedactionAnnotation rd)
        {
            rd.Start = newStart;
            rd.End = newEnd;
        }
        else if (item is SpotlightAnnotation sp)
        {
            sp.Start = newStart;
            sp.End = newEnd;
        }
    }

    private static WpfPoint ConstrainShapeEnd(ShapeKind kind, WpfPoint start, WpfPoint end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;

        if (kind is ShapeKind.Line or ShapeKind.Arrow)
        {
            double angle = Math.Atan2(dy, dx);
            double snapped = Math.Round(angle / (Math.PI / 4.0)) * (Math.PI / 4.0);
            double len = Math.Sqrt(dx * dx + dy * dy);
            return new WpfPoint(start.X + Math.Cos(snapped) * len, start.Y + Math.Sin(snapped) * len);
        }

        double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return new WpfPoint(
            start.X + Math.Sign(dx == 0 ? 1 : dx) * side,
            start.Y + Math.Sign(dy == 0 ? 1 : dy) * side);
    }

    private HandleKind HitTestCropHandle(WpfPoint pt)
    {
        double r = Math.Max(10.0, 12.0 / _zoomFactor);
        double rSq = r * r;

        foreach (var (kind, hp) in GetRectHandles(_cropRect))
        {
            if (StrokeAnnotation.DistanceSquared(pt, hp) <= rSq)
                return kind;
        }

        if (_cropRect.Contains(pt))
            return HandleKind.Body;

        return HandleKind.None;
    }

    private void UpdateCropRect(WpfPoint current)
    {
        if (_baseImage == null) return;
        double maxW = _baseImage.PixelWidth;
        double maxH = _baseImage.PixelHeight;
        const double minSize = 16.0;

        if (_cropDragHandle == HandleKind.Body)
        {
            double dx = current.X - _cropDragStartPt.X;
            double dy = current.Y - _cropDragStartPt.Y;
            double nx = Math.Clamp(_cropOrigRect.X + dx, 0, Math.Max(0, maxW - _cropOrigRect.Width));
            double ny = Math.Clamp(_cropOrigRect.Y + dy, 0, Math.Max(0, maxH - _cropOrigRect.Height));
            _cropRect = new WpfRect(nx, ny, _cropOrigRect.Width, _cropOrigRect.Height);
            return;
        }

        double l = _cropOrigRect.Left;
        double t = _cropOrigRect.Top;
        double r = _cropOrigRect.Right;
        double b = _cropOrigRect.Bottom;

        switch (_cropDragHandle)
        {
            case HandleKind.TopLeft: l = Math.Clamp(current.X, 0, r - minSize); t = Math.Clamp(current.Y, 0, b - minSize); break;
            case HandleKind.Top: t = Math.Clamp(current.Y, 0, b - minSize); break;
            case HandleKind.TopRight: r = Math.Clamp(current.X, l + minSize, maxW); t = Math.Clamp(current.Y, 0, b - minSize); break;
            case HandleKind.Right: r = Math.Clamp(current.X, l + minSize, maxW); break;
            case HandleKind.BottomRight: r = Math.Clamp(current.X, l + minSize, maxW); b = Math.Clamp(current.Y, t + minSize, maxH); break;
            case HandleKind.Bottom: b = Math.Clamp(current.Y, t + minSize, maxH); break;
            case HandleKind.BottomLeft: l = Math.Clamp(current.X, 0, r - minSize); b = Math.Clamp(current.Y, t + minSize, maxH); break;
            case HandleKind.Left: l = Math.Clamp(current.X, 0, r - minSize); break;
        }

        _cropRect = new WpfRect(l, t, Math.Max(minSize, r - l), Math.Max(minSize, b - t));
    }

    private static (HandleKind Kind, WpfPoint Point)[] GetRectHandles(WpfRect r) =>
    [
        (HandleKind.TopLeft, new WpfPoint(r.Left, r.Top)),
        (HandleKind.Top, new WpfPoint(r.Left + r.Width * 0.5, r.Top)),
        (HandleKind.TopRight, new WpfPoint(r.Right, r.Top)),
        (HandleKind.Right, new WpfPoint(r.Right, r.Top + r.Height * 0.5)),
        (HandleKind.BottomRight, new WpfPoint(r.Right, r.Bottom)),
        (HandleKind.Bottom, new WpfPoint(r.Left + r.Width * 0.5, r.Bottom)),
        (HandleKind.BottomLeft, new WpfPoint(r.Left, r.Bottom)),
        (HandleKind.Left, new WpfPoint(r.Left, r.Top + r.Height * 0.5))
    ];

    private static System.Windows.Input.Cursor CursorForHandle(HandleKind kind) => kind switch
    {
        HandleKind.TopLeft or HandleKind.BottomRight or HandleKind.TextResize => WpfCursors.SizeNWSE,
        HandleKind.StepResize => WpfCursors.SizeWE,
        HandleKind.TopRight or HandleKind.BottomLeft => WpfCursors.SizeNESW,
        HandleKind.Top or HandleKind.Bottom => WpfCursors.SizeNS,
        HandleKind.Left or HandleKind.Right or HandleKind.MagnifierResize => WpfCursors.SizeWE,
        HandleKind.LineStart or HandleKind.LineEnd => WpfCursors.Cross,
        HandleKind.Body or HandleKind.MagnifierSource or HandleKind.MagnifierCallout => WpfCursors.SizeAll,
        _ => WpfCursors.Arrow
    };

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_baseImage == null) return;

        var fullRect = new WpfRect(0, 0, _baseImage.PixelWidth, _baseImage.PixelHeight);

        DrawCheckerboard(dc, fullRect);

        RenderOptions.SetBitmapScalingMode(this, _zoomFactor > 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        dc.DrawImage(_baseImage, fullRect);

        dc.PushClip(new RectangleGeometry(fullRect));
        AnnotationRenderer.RenderAll(dc, _annotations, _baseImage);
        dc.Pop();

        if (_selectedItem != null && !_isCropping)
        {
            DrawSelectionOverlay(dc, _selectedItem);
        }

        if (_activeTool == EditorTool.Eraser && _eraserCursorPos.HasValue)
        {
            double inv = 1.0 / _zoomFactor;
            double radius = Math.Max(9.0 * inv, 6.0);
            var penOuter = new MediaPen(WpfBrushes.Black, 2.2 * inv);
            var penInner = new MediaPen(WpfBrushes.White, 1.3 * inv);
            dc.DrawEllipse(null, penOuter, _eraserCursorPos.Value, radius, radius);
            dc.DrawEllipse(null, penInner, _eraserCursorPos.Value, radius, radius);
        }

        if (_isCropping)
        {
            DrawCropOverlay(dc, fullRect);
        }

        if (_hasRulerMeasurement && _activeTool == EditorTool.Ruler)
        {
            DrawEditorRulerOverlay(dc);
        }
    }

    private void DrawEditorRulerOverlay(DrawingContext dc)
    {
        double inv = 1.0 / _zoomFactor;
        var p1 = _rulerStartPt;
        var p2 = _rulerEndPt;
        int dx = (int)Math.Round(Math.Abs(p2.X - p1.X));
        int dy = (int)Math.Round(Math.Abs(p2.Y - p1.Y));
        double diag = Math.Sqrt(dx * dx + dy * dy);
        if (diag < 2) return;

        var gold = new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xC8, 0x3D));
        var linePen = new MediaPen(gold, 2.0 * inv) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var haloPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0xB0, 0x00, 0x00, 0x00)), 4.0 * inv);

        if (dx > 6 && dy > 6)
        {
            var corner = new WpfPoint(p2.X, p1.Y);
            var dashPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), 1.2 * inv)
            {
                DashStyle = new DashStyle([3, 3], 0)
            };
            dc.DrawLine(dashPen, p1, corner);
            dc.DrawLine(dashPen, corner, p2);
        }

        dc.DrawLine(haloPen, p1, p2);
        dc.DrawLine(linePen, p1, p2);

        double r = 3.5 * inv;
        dc.DrawEllipse(gold, new MediaPen(WpfBrushes.Black, 1.2 * inv), p1, r, r);
        dc.DrawEllipse(gold, new MediaPen(WpfBrushes.Black, 1.2 * inv), p2, r, r);

        string label = dx == 0 ? $"{dy} px"
            : dy == 0 ? $"{dx} px"
            : $"{dx} × {dy} px  (L: {diag:0.#})";

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            label,
            System.Globalization.CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            12.0 * inv,
            WpfBrushes.White,
            dpi);

        double boxW = ft.Width + 14 * inv;
        double boxH = ft.Height + 8 * inv;
        double mx = (p1.X + p2.X) * 0.5 - boxW * 0.5;
        double my = (p1.Y + p2.Y) * 0.5 - boxH - 8 * inv;
        if (my < 4) my = (p1.Y + p2.Y) * 0.5 + 8 * inv;

        var pill = new WpfRect(mx, my, boxW, boxH);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(MediaColor.FromArgb(0xEE, 0x16, 0x1A, 0x24)),
            new MediaPen(gold, 1.3 * inv),
            pill, 5 * inv, 5 * inv);
        dc.DrawText(ft, new WpfPoint(pill.X + 7 * inv, pill.Y + 4 * inv));
    }

    private void DrawCheckerboard(DrawingContext dc, WpfRect rect)
    {
        var light = TryFindResource("CheckerLightBrush") as MediaBrush ?? WpfBrushes.LightGray;
        var dark = TryFindResource("CheckerDarkBrush") as MediaBrush ?? WpfBrushes.Gray;

        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new WpfRect(0, 0, 16, 16))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new WpfRect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new WpfRect(8, 8, 8, 8))));

        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new WpfRect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, rect);
    }

    private void DrawSelectionOverlay(DrawingContext dc, AnnotationItem item)
    {
        double inv = 1.0 / _zoomFactor;
        var accent = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
        var dashPen = new MediaPen(accent, 1.5 * inv) { DashStyle = new DashStyle([4, 3], 0) };
        var handlePen = new MediaPen(accent, 1.8 * inv);
        double hr = 5.0 * inv;

        if (item is ShapeAnnotation shape && shape.Kind is ShapeKind.Line or ShapeKind.Arrow)
        {
            dc.DrawLine(dashPen, shape.Start, shape.End);
            dc.DrawEllipse(WpfBrushes.White, handlePen, shape.Start, hr, hr);
            dc.DrawEllipse(WpfBrushes.White, handlePen, shape.End, hr, hr);
            return;
        }

        if (item is TextAnnotation text)
        {
            var b = text.GetBounds();
            dc.DrawRectangle(null, dashPen, b);
            dc.DrawEllipse(WpfBrushes.White, handlePen, b.BottomRight, hr, hr);
            return;
        }

        if (item is StepMarkerAnnotation sm)
        {
            dc.DrawEllipse(null, dashPen, sm.Center, sm.Radius + 4 * inv, sm.Radius + 4 * inv);
            dc.DrawEllipse(WpfBrushes.White, handlePen, new WpfPoint(sm.Center.X + sm.Radius + 4 * inv, sm.Center.Y), hr, hr);
            return;
        }

        if (item is StrokeAnnotation stroke)
        {
            dc.DrawRectangle(null, dashPen, stroke.GetBounds());
            return;
        }

        if (item is MagnifierCalloutAnnotation mag)
        {
            dc.DrawEllipse(null, dashPen, mag.SourceCenter, mag.SourceRadius + 4 * inv, mag.SourceRadius + 4 * inv);
            dc.DrawEllipse(null, dashPen, mag.CalloutCenter, mag.EffectiveCalloutRadius + 4 * inv, mag.EffectiveCalloutRadius + 4 * inv);
            var resizePt = new WpfPoint(mag.CalloutCenter.X + mag.EffectiveCalloutRadius, mag.CalloutCenter.Y);
            dc.DrawEllipse(WpfBrushes.White, handlePen, resizePt, hr, hr);
            return;
        }

        WpfRect r = item switch
        {
            ShapeAnnotation s => s.NormalizedRect,
            RedactionAnnotation rd => rd.NormalizedRect,
            SpotlightAnnotation sp => sp.NormalizedRect,
            _ => WpfRect.Empty
        };

        if (!r.IsEmpty)
        {
            dc.DrawRectangle(null, dashPen, r);
            foreach (var (_, pt) in GetRectHandles(r))
            {
                dc.DrawEllipse(WpfBrushes.White, handlePen, pt, hr, hr);
            }
        }
    }

    private void DrawCropOverlay(DrawingContext dc, WpfRect fullRect)
    {
        double inv = 1.0 / _zoomFactor;

        var outside = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(fullRect),
            new RectangleGeometry(_cropRect));
        dc.DrawGeometry(new SolidColorBrush(MediaColor.FromArgb(0x9A, 0x00, 0x00, 0x00)), null, outside);

        var gridPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x48, 0xFF, 0xFF, 0xFF)), 1.0 * inv);
        double w3 = _cropRect.Width / 3.0;
        double h3 = _cropRect.Height / 3.0;
        dc.DrawLine(gridPen, new WpfPoint(_cropRect.Left + w3, _cropRect.Top), new WpfPoint(_cropRect.Left + w3, _cropRect.Bottom));
        dc.DrawLine(gridPen, new WpfPoint(_cropRect.Left + w3 * 2, _cropRect.Top), new WpfPoint(_cropRect.Left + w3 * 2, _cropRect.Bottom));
        dc.DrawLine(gridPen, new WpfPoint(_cropRect.Left, _cropRect.Top + h3), new WpfPoint(_cropRect.Right, _cropRect.Top + h3));
        dc.DrawLine(gridPen, new WpfPoint(_cropRect.Left, _cropRect.Top + h3 * 2), new WpfPoint(_cropRect.Right, _cropRect.Top + h3 * 2));

        dc.DrawRectangle(null, new MediaPen(WpfBrushes.White, 1.8 * inv), _cropRect);

        var handlePen = new MediaPen(new SolidColorBrush(MediaColor.FromRgb(0x2F, 0x4B, 0xE0)), 1.8 * inv);
        double hr = 5.5 * inv;
        foreach (var (_, pt) in GetRectHandles(_cropRect))
        {
            dc.DrawEllipse(WpfBrushes.White, handlePen, pt, hr, hr);
        }

        // Crisp W × H pixel readout badge so 1px arrow adjustments are immediately visible
        int cw = Math.Max(1, (int)Math.Round(_cropRect.Width));
        int ch = Math.Max(1, (int)Math.Round(_cropRect.Height));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(
            $"{cw} × {ch}",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            12.0 * inv,
            WpfBrushes.White,
            dpi);
        double bw = ft.Width + 14 * inv;
        double bh = ft.Height + 8 * inv;
        double bx = Math.Clamp(_cropRect.Left + 6 * inv, 4 * inv, Math.Max(4 * inv, fullRect.Width - bw - 4 * inv));
        double by = _cropRect.Top - bh - 6 * inv;
        if (by < 4 * inv) by = _cropRect.Top + 6 * inv;
        var badgeRect = new WpfRect(bx, by, bw, bh);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(MediaColor.FromArgb(0xE8, 0x16, 0x19, 0x22)),
            new MediaPen(new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF)), 1.2 * inv),
            badgeRect, 5 * inv, 5 * inv);
        dc.DrawText(ft, new WpfPoint(badgeRect.X + 7 * inv, badgeRect.Y + 4 * inv));
    }
}
