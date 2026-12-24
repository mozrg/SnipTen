using System.Windows;
using System.Windows.Media;
using SnipTen.Models;
using MediaBrush = System.Windows.Media.Brush;
using MediaPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public static class AnnotationRenderer
{
    public static void RenderAll(DrawingContext dc, IEnumerable<AnnotationItem> annotations)
    {
        foreach (var item in annotations)
        {
            RenderItem(dc, item);
        }
    }

    public static void RenderItem(DrawingContext dc, AnnotationItem item)
    {
        switch (item)
        {
            case StrokeAnnotation stroke:
                RenderStroke(dc, stroke);
                break;
            case ShapeAnnotation shape:
                RenderShape(dc, shape);
                break;
        }
    }

    private static void RenderStroke(DrawingContext dc, StrokeAnnotation stroke)
    {
        if (stroke.Points.Count == 0) return;

        var brush = new SolidColorBrush(stroke.Color);
        brush.Freeze();

        var cap = stroke.IsHighlighter ? PenLineCap.Square : PenLineCap.Round;
        var pen = new MediaPen(brush, stroke.Thickness)
        {
            StartLineCap = cap,
            EndLineCap = cap,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        bool pushedOpacity = stroke.IsHighlighter;
        if (pushedOpacity)
            dc.PushOpacity(stroke.Opacity);

        try
        {
            if (stroke.Points.Count == 1)
            {
                var pt = stroke.Points[0];
                if (stroke.IsHighlighter)
                {
                    double half = stroke.Thickness / 2.0;
                    dc.DrawRectangle(brush, null, new WpfRect(pt.X - half, pt.Y - half, stroke.Thickness, stroke.Thickness));
                }
                else
                {
                    dc.DrawEllipse(brush, null, pt, stroke.Thickness / 2.0, stroke.Thickness / 2.0);
                }
                return;
            }

            var geometry = BuildSmoothStrokeGeometry(stroke.Points);
            dc.DrawGeometry(null, pen, geometry);
        }
        finally
        {
            if (pushedOpacity)
                dc.Pop();
        }
    }

    private static StreamGeometry BuildSmoothStrokeGeometry(IReadOnlyList<WpfPoint> pts)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        ctx.BeginFigure(pts[0], isFilled: false, isClosed: false);

        if (pts.Count == 2)
        {
            ctx.LineTo(pts[1], isStroked: true, isSmoothJoin: true);
        }
        else
        {
            for (int i = 1; i < pts.Count - 1; i++)
            {
                var mid = new WpfPoint(
                    (pts[i].X + pts[i + 1].X) * 0.5,
                    (pts[i].Y + pts[i + 1].Y) * 0.5);
                ctx.QuadraticBezierTo(pts[i], mid, isStroked: true, isSmoothJoin: true);
            }
            ctx.LineTo(pts[^1], isStroked: true, isSmoothJoin: true);
        }

        geometry.Freeze();
        return geometry;
    }

    private static void RenderShape(DrawingContext dc, ShapeAnnotation shape)
    {
        MediaBrush? fillBrush = null;
        if (shape.FillColor.A > 0)
        {
            var sb = new SolidColorBrush(shape.FillColor);
            sb.Freeze();
            fillBrush = sb;
        }

        MediaPen? pen = null;
        if (shape.StrokeColor.A > 0 && shape.Thickness > 0)
        {
            var sb = new SolidColorBrush(shape.StrokeColor);
            sb.Freeze();
            pen = new MediaPen(sb, shape.Thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
        }

        switch (shape.Kind)
        {
            case ShapeKind.Rectangle:
                dc.DrawRectangle(fillBrush, pen, shape.NormalizedRect);
                break;

            case ShapeKind.RoundedRectangle:
            {
                var r = shape.NormalizedRect;
                double radius = Math.Min(16.0, Math.Min(r.Width, r.Height) * 0.25);
                dc.DrawRoundedRectangle(fillBrush, pen, r, radius, radius);
                break;
            }

            case ShapeKind.Ellipse:
            {
                var r = shape.NormalizedRect;
                var center = new WpfPoint(r.X + r.Width / 2.0, r.Y + r.Height / 2.0);
                dc.DrawEllipse(fillBrush, pen, center, r.Width / 2.0, r.Height / 2.0);
                break;
            }

            case ShapeKind.Line:
                if (pen != null)
                    dc.DrawLine(pen, shape.Start, shape.End);
                break;

            case ShapeKind.Arrow:
                RenderArrow(dc, shape, pen);
                break;
        }
    }

    private static void RenderArrow(DrawingContext dc, ShapeAnnotation shape, MediaPen? pen)
    {
        if (pen == null) return;

        var dx = shape.End.X - shape.Start.X;
        var dy = shape.End.Y - shape.Start.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1.0)
        {
            dc.DrawLine(pen, shape.Start, shape.End);
            return;
        }

        double ux = dx / len;
        double uy = dy / len;

        double headLen = Math.Clamp(shape.Thickness * 4.2, 14.0, Math.Min(48.0, len * 0.65));
        double headWidth = headLen * 0.72;

        // Shorten shaft slightly so rounded line cap doesn't poke past sharp arrow tip
        var shaftEnd = new WpfPoint(
            shape.End.X - ux * (headLen * 0.55),
            shape.End.Y - uy * (headLen * 0.55));
        dc.DrawLine(pen, shape.Start, shaftEnd);

        // Filled sharp triangle arrowhead
        var baseCenter = new WpfPoint(shape.End.X - ux * headLen, shape.End.Y - uy * headLen);
        var perpX = -uy * (headWidth * 0.5);
        var perpY = ux * (headWidth * 0.5);

        var leftWing = new WpfPoint(baseCenter.X + perpX, baseCenter.Y + perpY);
        var rightWing = new WpfPoint(baseCenter.X - perpX, baseCenter.Y - perpY);

        var arrowHead = new StreamGeometry();
        using (var ctx = arrowHead.Open())
        {
            ctx.BeginFigure(shape.End, isFilled: true, isClosed: true);
            ctx.LineTo(leftWing, isStroked: false, isSmoothJoin: false);
            ctx.LineTo(rightWing, isStroked: false, isSmoothJoin: false);
        }
        arrowHead.Freeze();

        var fillBrush = new SolidColorBrush(shape.StrokeColor);
        fillBrush.Freeze();
        dc.DrawGeometry(fillBrush, null, arrowHead);
    }
}
