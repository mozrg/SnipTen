using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Models;

public abstract class AnnotationItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public abstract AnnotationItem Clone();
    public abstract void Translate(double dx, double dy);
    public abstract WpfRect GetBounds();
    public abstract bool HitTest(WpfPoint point, double tolerance);
}

public sealed class StrokeAnnotation : AnnotationItem
{
    public List<WpfPoint> Points { get; set; } = [];
    public MediaColor Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 4.0;
    public bool IsHighlighter { get; set; }
    public double Opacity => IsHighlighter ? 0.42 : 1.0;

    public override AnnotationItem Clone()
    {
        return new StrokeAnnotation
        {
            Id = Id,
            Points = [.. Points],
            Color = Color,
            Thickness = Thickness,
            IsHighlighter = IsHighlighter
        };
    }

    public override void Translate(double dx, double dy)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            Points[i] = new WpfPoint(Points[i].X + dx, Points[i].Y + dy);
        }
    }

    public override WpfRect GetBounds()
    {
        if (Points.Count == 0) return WpfRect.Empty;

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var pt in Points)
        {
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
        }
        double pad = Thickness * 0.6;
        return new WpfRect(minX - pad, minY - pad, (maxX - minX) + pad * 2, (maxY - minY) + pad * 2);
    }

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        if (Points.Count == 0) return false;
        double threshold = Math.Max(tolerance, Thickness * 0.55 + tolerance * 0.4);
        double thresholdSq = threshold * threshold;

        if (Points.Count == 1)
        {
            return DistanceSquared(point, Points[0]) <= thresholdSq;
        }

        for (int i = 0; i < Points.Count - 1; i++)
        {
            if (DistanceToSegmentSquared(point, Points[i], Points[i + 1]) <= thresholdSq)
                return true;
        }
        return false;
    }

    internal static double DistanceSquared(WpfPoint a, WpfPoint b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    internal static double DistanceToSegmentSquared(WpfPoint p, WpfPoint a, WpfPoint b)
    {
        double abx = b.X - a.X;
        double aby = b.Y - a.Y;
        double lenSq = abx * abx + aby * aby;
        if (lenSq < 1e-6) return DistanceSquared(p, a);

        double t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lenSq;
        t = Math.Clamp(t, 0.0, 1.0);
        var proj = new WpfPoint(a.X + t * abx, a.Y + t * aby);
        return DistanceSquared(p, proj);
    }
}

public sealed class ShapeAnnotation : AnnotationItem
{
    public ShapeKind Kind { get; set; } = ShapeKind.Rectangle;
    public WpfPoint Start { get; set; }
    public WpfPoint End { get; set; }
    public MediaColor StrokeColor { get; set; } = Colors.Red;
    public MediaColor FillColor { get; set; } = Colors.Transparent;
    public double Thickness { get; set; } = 4.0;

    public WpfRect NormalizedRect
    {
        get
        {
            double x = Math.Min(Start.X, End.X);
            double y = Math.Min(Start.Y, End.Y);
            double w = Math.Abs(End.X - Start.X);
            double h = Math.Abs(End.Y - Start.Y);
            return new WpfRect(x, y, w, h);
        }
    }

    public override AnnotationItem Clone()
    {
        return new ShapeAnnotation
        {
            Id = Id,
            Kind = Kind,
            Start = Start,
            End = End,
            StrokeColor = StrokeColor,
            FillColor = FillColor,
            Thickness = Thickness
        };
    }

    public override void Translate(double dx, double dy)
    {
        Start = new WpfPoint(Start.X + dx, Start.Y + dy);
        End = new WpfPoint(End.X + dx, End.Y + dy);
    }

    public override WpfRect GetBounds()
    {
        var rect = NormalizedRect;
        double pad = Math.Max(Thickness, Kind == ShapeKind.Arrow ? Thickness * 3.5 : Thickness) + 4;
        return new WpfRect(rect.X - pad, rect.Y - pad, rect.Width + pad * 2, rect.Height + pad * 2);
    }

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        double tol = Math.Max(tolerance, Thickness * 0.6 + 6);
        switch (Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
                return StrokeAnnotation.DistanceToSegmentSquared(point, Start, End) <= tol * tol;

            case ShapeKind.Ellipse:
            {
                var r = NormalizedRect;
                if (r.Width < 1 || r.Height < 1)
                    return StrokeAnnotation.DistanceSquared(point, Start) <= tol * tol;

                double cx = r.X + r.Width / 2.0;
                double cy = r.Y + r.Height / 2.0;
                double rx = r.Width / 2.0;
                double ry = r.Height / 2.0;

                if (FillColor.A > 0)
                {
                    double nx = (point.X - cx) / (rx + tol);
                    double ny = (point.Y - cy) / (ry + tol);
                    return nx * nx + ny * ny <= 1.0;
                }

                double ox = (point.X - cx) / (rx + tol);
                double oy = (point.Y - cy) / (ry + tol);
                bool insideOuter = ox * ox + oy * oy <= 1.0;

                double irx = Math.Max(1, rx - tol);
                double iry = Math.Max(1, ry - tol);
                double ix = (point.X - cx) / irx;
                double iy = (point.Y - cy) / iry;
                bool outsideInner = (rx <= tol || ry <= tol) || (ix * ix + iy * iy >= 1.0);
                return insideOuter && outsideInner;
            }

            default:
            {
                var r = NormalizedRect;
                var outer = new WpfRect(r.X - tol, r.Y - tol, r.Width + tol * 2, r.Height + tol * 2);
                if (!outer.Contains(point)) return false;
                if (FillColor.A > 0) return true;

                if (r.Width <= tol * 2 || r.Height <= tol * 2) return true;
                var inner = new WpfRect(r.X + tol, r.Y + tol, r.Width - tol * 2, r.Height - tol * 2);
                return !inner.Contains(point);
            }
        }
    }
}

public sealed class TextAnnotation : AnnotationItem
{
    public WpfPoint Position { get; set; }
    public string Text { get; set; } = string.Empty;
    public MediaColor Color { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public double FontSize { get; set; } = 24.0;
    public bool IsBold { get; set; } = true;
    public bool HasBackgroundPill { get; set; }

    public FormattedText BuildFormattedText()
    {
        var typeface = new Typeface(
            new System.Windows.Media.FontFamily("Segoe UI"),
            FontStyles.Normal,
            IsBold ? FontWeights.Bold : FontWeights.Normal,
            FontStretches.Normal);

        var brush = new SolidColorBrush(Color);
        brush.Freeze();

        return new FormattedText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            typeface,
            Math.Clamp(FontSize, 10, 120),
            brush,
            1.0);
    }

    public override AnnotationItem Clone()
    {
        return new TextAnnotation
        {
            Id = Id,
            Position = Position,
            Text = Text,
            Color = Color,
            FontSize = FontSize,
            IsBold = IsBold,
            HasBackgroundPill = HasBackgroundPill
        };
    }

    public override void Translate(double dx, double dy)
    {
        Position = new WpfPoint(Position.X + dx, Position.Y + dy);
    }

    public override WpfRect GetBounds()
    {
        var ft = BuildFormattedText();
        double padX = HasBackgroundPill ? 10 : 4;
        double padY = HasBackgroundPill ? 6 : 2;
        return new WpfRect(
            Position.X - padX,
            Position.Y - padY,
            Math.Max(18, ft.WidthIncludingTrailingWhitespace) + padX * 2,
            Math.Max(FontSize, ft.Height) + padY * 2);
    }

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        var b = GetBounds();
        var expanded = new WpfRect(b.X - tolerance, b.Y - tolerance, b.Width + tolerance * 2, b.Height + tolerance * 2);
        return expanded.Contains(point);
    }
}

public sealed class RedactionAnnotation : AnnotationItem
{
    public RedactionKind Kind { get; set; } = RedactionKind.Pixelate;
    public WpfPoint Start { get; set; }
    public WpfPoint End { get; set; }
    public int Strength { get; set; } = 12;

    public WpfRect NormalizedRect
    {
        get
        {
            double x = Math.Min(Start.X, End.X);
            double y = Math.Min(Start.Y, End.Y);
            double w = Math.Abs(End.X - Start.X);
            double h = Math.Abs(End.Y - Start.Y);
            return new WpfRect(x, y, w, h);
        }
    }

    public override AnnotationItem Clone()
    {
        return new RedactionAnnotation
        {
            Id = Id,
            Kind = Kind,
            Start = Start,
            End = End,
            Strength = Strength
        };
    }

    public override void Translate(double dx, double dy)
    {
        Start = new WpfPoint(Start.X + dx, Start.Y + dy);
        End = new WpfPoint(End.X + dx, End.Y + dy);
    }

    public override WpfRect GetBounds() => NormalizedRect;

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        var r = NormalizedRect;
        var expanded = new WpfRect(r.X - tolerance, r.Y - tolerance, r.Width + tolerance * 2, r.Height + tolerance * 2);
        return expanded.Contains(point);
    }
}

public sealed class StepMarkerAnnotation : AnnotationItem
{
    public WpfPoint Center { get; set; }
    public int Number { get; set; } = 1;
    public MediaColor Color { get; set; } = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    public double Radius { get; set; } = 16.0;

    public override AnnotationItem Clone()
    {
        return new StepMarkerAnnotation
        {
            Id = Id,
            Center = Center,
            Number = Number,
            Color = Color,
            Radius = Radius
        };
    }

    public override void Translate(double dx, double dy)
    {
        Center = new WpfPoint(Center.X + dx, Center.Y + dy);
    }

    public override WpfRect GetBounds()
    {
        double pad = Radius + 3;
        return new WpfRect(Center.X - pad, Center.Y - pad, pad * 2, pad * 2);
    }

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        double r = Radius + tolerance;
        return StrokeAnnotation.DistanceSquared(point, Center) <= r * r;
    }
}

public sealed class MagnifierCalloutAnnotation : AnnotationItem
{
    public WpfPoint SourceCenter { get; set; }
    public WpfPoint CalloutCenter { get; set; }
    public double CalloutRadius { get; set; } = 78.0;
    public double ZoomFactor { get; set; } = 2.5;
    public MediaColor BorderColor { get; set; } = MediaColor.FromRgb(0x60, 0xCD, 0xFF);
    public double BorderThickness { get; set; } = 3.0;

    public double EffectiveZoom => Math.Clamp(ZoomFactor, 1.5, 5.0);
    public double EffectiveCalloutRadius => Math.Clamp(CalloutRadius, 36.0, 180.0);
    public double SourceRadius => Math.Clamp(EffectiveCalloutRadius / EffectiveZoom, 10.0, 90.0);

    public override AnnotationItem Clone()
    {
        return new MagnifierCalloutAnnotation
        {
            Id = Id,
            SourceCenter = SourceCenter,
            CalloutCenter = CalloutCenter,
            CalloutRadius = CalloutRadius,
            ZoomFactor = ZoomFactor,
            BorderColor = BorderColor,
            BorderThickness = BorderThickness
        };
    }

    public override void Translate(double dx, double dy)
    {
        SourceCenter = new WpfPoint(SourceCenter.X + dx, SourceCenter.Y + dy);
        CalloutCenter = new WpfPoint(CalloutCenter.X + dx, CalloutCenter.Y + dy);
    }

    public override WpfRect GetBounds()
    {
        double sr = SourceRadius + 4;
        double cr = EffectiveCalloutRadius + BorderThickness + 6;
        var sRect = new WpfRect(SourceCenter.X - sr, SourceCenter.Y - sr, sr * 2, sr * 2);
        var cRect = new WpfRect(CalloutCenter.X - cr, CalloutCenter.Y - cr, cr * 2, cr * 2);
        sRect.Union(cRect);
        return sRect;
    }

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        double cr = EffectiveCalloutRadius + tolerance;
        if (StrokeAnnotation.DistanceSquared(point, CalloutCenter) <= cr * cr)
            return true;

        double sr = SourceRadius + tolerance;
        if (StrokeAnnotation.DistanceSquared(point, SourceCenter) <= sr * sr)
            return true;

        double lineTol = Math.Max(tolerance, 8.0);
        return StrokeAnnotation.DistanceToSegmentSquared(point, SourceCenter, CalloutCenter) <= lineTol * lineTol;
    }
}

public sealed class SpotlightAnnotation : AnnotationItem
{
    public WpfPoint Start { get; set; }
    public WpfPoint End { get; set; }
    public double DimOpacity { get; set; } = 0.62;
    public MediaColor BorderColor { get; set; } = MediaColor.FromRgb(0x60, 0xCD, 0xFF);
    public double CornerRadius { get; set; } = 6.0;

    public WpfRect NormalizedRect
    {
        get
        {
            double x = Math.Min(Start.X, End.X);
            double y = Math.Min(Start.Y, End.Y);
            double w = Math.Abs(End.X - Start.X);
            double h = Math.Abs(End.Y - Start.Y);
            return new WpfRect(x, y, w, h);
        }
    }

    public override AnnotationItem Clone()
    {
        return new SpotlightAnnotation
        {
            Id = Id,
            Start = Start,
            End = End,
            DimOpacity = DimOpacity,
            BorderColor = BorderColor,
            CornerRadius = CornerRadius
        };
    }

    public override void Translate(double dx, double dy)
    {
        Start = new WpfPoint(Start.X + dx, Start.Y + dy);
        End = new WpfPoint(End.X + dx, End.Y + dy);
    }

    public override WpfRect GetBounds() => NormalizedRect;

    public override bool HitTest(WpfPoint point, double tolerance)
    {
        var r = NormalizedRect;
        var expanded = new WpfRect(r.X - tolerance, r.Y - tolerance, r.Width + tolerance * 2, r.Height + tolerance * 2);
        return expanded.Contains(point);
    }
}

public sealed class EditorSnapshot
{
    public required BitmapSource BaseImage { get; init; }
    public required List<AnnotationItem> Annotations { get; init; }

    public EditorSnapshot DeepClone()
    {
        return new EditorSnapshot
        {
            BaseImage = BaseImage,
            Annotations = Annotations.Select(a => a.Clone()).ToList()
        };
    }
}
