using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public static class AnnotationRenderer
{
    private readonly record struct RedactionCacheKey(
        int ImageHash,
        int X, int Y, int W, int H,
        RedactionKind Kind,
        int Strength);

    private static readonly Dictionary<RedactionCacheKey, BitmapSource> RedactionCache = [];

    public static void ClearCache() => RedactionCache.Clear();

    public static void RenderAll(DrawingContext dc, IEnumerable<AnnotationItem> annotations, BitmapSource? baseImage = null)
    {
        var list = annotations as IList<AnnotationItem> ?? annotations.ToList();

        // 1. Redactions first (blur/pixelate underlying pixels)
        foreach (var item in list)
        {
            if (item is RedactionAnnotation redaction)
                RenderRedaction(dc, redaction, baseImage);
        }

        // 2. Unified Spotlight dim overlay with clean cutouts for all spotlight regions
        List<SpotlightAnnotation>? spotlights = null;
        foreach (var item in list)
        {
            if (item is SpotlightAnnotation sp && sp.NormalizedRect.Width >= 2 && sp.NormalizedRect.Height >= 2)
            {
                spotlights ??= [];
                spotlights.Add(sp);
            }
        }
        if (spotlights != null && spotlights.Count > 0)
        {
            RenderSpotlights(dc, spotlights, baseImage);
        }

        // 3. All other foreground annotations (strokes, shapes, text, step markers, magnifiers) pop crisply on top
        foreach (var item in list)
        {
            if (item is RedactionAnnotation or SpotlightAnnotation)
                continue;
            RenderItem(dc, item, baseImage);
        }
    }

    public static void RenderItem(DrawingContext dc, AnnotationItem item, BitmapSource? baseImage = null)
    {
        switch (item)
        {
            case RedactionAnnotation redaction:
                RenderRedaction(dc, redaction, baseImage);
                break;
            case SpotlightAnnotation spotlight:
                RenderSpotlights(dc, [spotlight], baseImage);
                break;
            case StrokeAnnotation stroke:
                RenderStroke(dc, stroke);
                break;
            case ShapeAnnotation shape:
                RenderShape(dc, shape);
                break;
            case TextAnnotation text:
                RenderText(dc, text);
                break;
            case StepMarkerAnnotation marker:
                RenderStepMarker(dc, marker);
                break;
            case MagnifierCalloutAnnotation magnifier:
                RenderMagnifierCallout(dc, magnifier, baseImage);
                break;
        }
    }

    private static void RenderSpotlights(DrawingContext dc, IReadOnlyList<SpotlightAnnotation> spotlights, BitmapSource? baseImage)
    {
        double canvasW = baseImage != null ? baseImage.PixelWidth : 4096;
        double canvasH = baseImage != null ? baseImage.PixelHeight : 4096;

        Geometry scrim = new RectangleGeometry(new WpfRect(0, 0, canvasW, canvasH));
        foreach (var sp in spotlights)
        {
            var r = sp.NormalizedRect;
            double rad = Math.Clamp(sp.CornerRadius, 0, Math.Min(r.Width, r.Height) * 0.25);
            var hole = new RectangleGeometry(r, rad, rad);
            scrim = new CombinedGeometry(GeometryCombineMode.Exclude, scrim, hole);
        }
        scrim.Freeze();

        double dim = Math.Clamp(spotlights[^1].DimOpacity, 0.20, 0.92);
        byte alpha = (byte)Math.Clamp((int)Math.Round(dim * 255.0), 30, 235);
        var scrimBrush = new SolidColorBrush(MediaColor.FromArgb(alpha, 0x06, 0x08, 0x0E));
        scrimBrush.Freeze();
        dc.DrawGeometry(scrimBrush, null, scrim);

        // Crisp subtle frame around every highlighted cutout
        foreach (var sp in spotlights)
        {
            var r = sp.NormalizedRect;
            double rad = Math.Clamp(sp.CornerRadius, 0, Math.Min(r.Width, r.Height) * 0.25);
            var borderBrush = new SolidColorBrush(sp.BorderColor);
            borderBrush.Freeze();
            var borderPen = new MediaPen(borderBrush, 2.0);
            borderPen.Freeze();
            dc.DrawRoundedRectangle(null, borderPen, r, rad, rad);
        }
    }

    private static void RenderMagnifierCallout(DrawingContext dc, MagnifierCalloutAnnotation mag, BitmapSource? baseImage)
    {
        double zoom = mag.EffectiveZoom;
        double calloutR = mag.EffectiveCalloutRadius;
        double srcR = mag.SourceRadius;
        var sc = mag.SourceCenter;
        var cc = mag.CalloutCenter;

        // 1. External bitangent cone & connector lines from source circle to magnified callout circle
        double dx = sc.X - cc.X;
        double dy = sc.Y - cc.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > Math.Abs(calloutR - srcR) + 4.0)
        {
            double ux = dx / dist;
            double uy = dy / dist;
            double vx = -uy;
            double vy = ux;
            double cosB = Math.Clamp((calloutR - srcR) / dist, -0.99, 0.99);
            double sinB = Math.Sqrt(Math.Max(0.0, 1.0 - cosB * cosB));

            double n1x = cosB * ux + sinB * vx;
            double n1y = cosB * uy + sinB * vy;
            double n2x = cosB * ux - sinB * vx;
            double n2y = cosB * uy - sinB * vy;

            var s1 = new WpfPoint(sc.X + srcR * n1x, sc.Y + srcR * n1y);
            var s2 = new WpfPoint(sc.X + srcR * n2x, sc.Y + srcR * n2y);
            var e1 = new WpfPoint(cc.X + calloutR * n1x, cc.Y + calloutR * n1y);
            var e2 = new WpfPoint(cc.X + calloutR * n2x, cc.Y + calloutR * n2y);

            var beamGeo = new StreamGeometry();
            using (var ctx = beamGeo.Open())
            {
                ctx.BeginFigure(s1, isFilled: true, isClosed: true);
                ctx.LineTo(e1, true, false);
                ctx.LineTo(e2, true, false);
                ctx.LineTo(s2, true, false);
            }
            beamGeo.Freeze();

            var beamFill = new SolidColorBrush(MediaColor.FromArgb(0x24, mag.BorderColor.R, mag.BorderColor.G, mag.BorderColor.B));
            beamFill.Freeze();
            dc.DrawGeometry(beamFill, null, beamGeo);

            var lineBrush = new SolidColorBrush(MediaColor.FromArgb(0xC8, mag.BorderColor.R, mag.BorderColor.G, mag.BorderColor.B));
            lineBrush.Freeze();
            var tangentPen = new MediaPen(lineBrush, Math.Max(1.4, mag.BorderThickness * 0.55));
            tangentPen.Freeze();
            dc.DrawLine(tangentPen, s1, e1);
            dc.DrawLine(tangentPen, s2, e2);
        }

        // 2. Source detail ring on original image
        var srcHaloPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x90, 0x00, 0x00, 0x00)), 4.0);
        srcHaloPen.Freeze();
        var srcRingBrush = new SolidColorBrush(mag.BorderColor);
        srcRingBrush.Freeze();
        var srcRingPen = new MediaPen(srcRingBrush, Math.Max(2.0, mag.BorderThickness * 0.72));
        srcRingPen.Freeze();
        dc.DrawEllipse(null, srcHaloPen, sc, srcR, srcR);
        dc.DrawEllipse(null, srcRingPen, sc, srcR, srcR);

        // 3. Soft multi-ring drop shadow beneath the enlarged callout lens
        var shadowOuter = new SolidColorBrush(MediaColor.FromArgb(0x28, 0x00, 0x00, 0x00));
        var shadowInner = new SolidColorBrush(MediaColor.FromArgb(0x4C, 0x00, 0x00, 0x00));
        shadowOuter.Freeze();
        shadowInner.Freeze();
        dc.DrawEllipse(shadowOuter, null, new WpfPoint(cc.X + 2.5, cc.Y + 5.0), calloutR + 5.5, calloutR + 5.5);
        dc.DrawEllipse(shadowInner, null, new WpfPoint(cc.X + 1.5, cc.Y + 3.0), calloutR + 2.0, calloutR + 2.0);

        // 4. Magnified circular lens content (zero-allocation exact affine DrawImage inside ellipse clip!)
        var clipEllipse = new EllipseGeometry(cc, calloutR, calloutR);
        clipEllipse.Freeze();
        dc.PushClip(clipEllipse);
        try
        {
            var backdrop = new SolidColorBrush(MediaColor.FromRgb(0x14, 0x16, 0x1E));
            backdrop.Freeze();
            dc.DrawEllipse(backdrop, null, cc, calloutR + 1, calloutR + 1);

            if (baseImage != null)
            {
                double destX = cc.X - sc.X * zoom;
                double destY = cc.Y - sc.Y * zoom;
                var destRect = new WpfRect(destX, destY, baseImage.PixelWidth * zoom, baseImage.PixelHeight * zoom);
                dc.DrawImage(baseImage, destRect);
            }
        }
        finally
        {
            dc.Pop();
        }

        // 5. Crisp inner white highlight + outer accent ring on the callout lens
        var innerWhitePen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), 1.4);
        innerWhitePen.Freeze();
        var outerRingPen = new MediaPen(srcRingBrush, Math.Clamp(mag.BorderThickness, 2.0, 6.0));
        outerRingPen.Freeze();
        dc.DrawEllipse(null, innerWhitePen, cc, Math.Max(1.0, calloutR - 1.2), Math.Max(1.0, calloutR - 1.2));
        dc.DrawEllipse(null, outerRingPen, cc, calloutR, calloutR);
    }

    private static void RenderStepMarker(DrawingContext dc, StepMarkerAnnotation marker)
    {
        double r = Math.Clamp(marker.Radius, 10, 40);

        // Subtle drop shadow
        var shadowBrush = new SolidColorBrush(MediaColor.FromArgb(0x66, 0x00, 0x00, 0x00));
        shadowBrush.Freeze();
        dc.DrawEllipse(shadowBrush, null, new WpfPoint(marker.Center.X + 1.5, marker.Center.Y + 2.0), r + 1.0, r + 1.0);

        // Filled badge with crisp white outer ring
        var fillBrush = new SolidColorBrush(marker.Color);
        fillBrush.Freeze();
        var ringPen = new MediaPen(System.Windows.Media.Brushes.White, Math.Max(2.0, r * 0.13));
        ringPen.Freeze();
        dc.DrawEllipse(fillBrush, ringPen, marker.Center, r, r);

        // Auto-contrast centered bold number
        double lum = (0.299 * marker.Color.R + 0.587 * marker.Color.G + 0.114 * marker.Color.B) / 255.0;
        var textBrush = lum > 0.68 ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;

        string label = marker.Number.ToString(CultureInfo.InvariantCulture);
        double fontSize = label.Length >= 2 ? r * 0.95 : r * 1.18;

        var typeface = new Typeface(
            new System.Windows.Media.FontFamily("Segoe UI"),
            FontStyles.Normal,
            FontWeights.Bold,
            FontStretches.Normal);

        var ft = new FormattedText(
            label,
            CultureInfo.InvariantCulture,
            System.Windows.FlowDirection.LeftToRight,
            typeface,
            fontSize,
            textBrush,
            1.0);

        var textPos = new WpfPoint(
            marker.Center.X - ft.Width * 0.5,
            marker.Center.Y - ft.Height * 0.5 - 0.5);
        dc.DrawText(ft, textPos);
    }

    private static void RenderText(DrawingContext dc, TextAnnotation text)
    {
        if (string.IsNullOrEmpty(text.Text)) return;

        var ft = text.BuildFormattedText();
        if (text.HasBackgroundPill)
        {
            double lum = (0.299 * text.Color.R + 0.587 * text.Color.G + 0.114 * text.Color.B) / 255.0;
            var pillColor = lum > 0.55
                ? MediaColor.FromArgb(0xCC, 0x14, 0x14, 0x14)
                : MediaColor.FromArgb(0xD8, 0xFF, 0xFF, 0xFF);
            var pillBrush = new SolidColorBrush(pillColor);
            pillBrush.Freeze();

            var bgRect = new WpfRect(
                text.Position.X - 8,
                text.Position.Y - 4,
                Math.Max(12, ft.WidthIncludingTrailingWhitespace) + 16,
                Math.Max(text.FontSize, ft.Height) + 8);
            dc.DrawRoundedRectangle(pillBrush, null, bgRect, 6, 6);
        }
        else
        {
            // Subtle shadow for readability on mixed light/dark screenshots
            var shadowBrush = new SolidColorBrush(MediaColor.FromArgb(0x90, 0x00, 0x00, 0x00));
            shadowBrush.Freeze();
            var shadowFt = text.BuildFormattedText();
            shadowFt.SetForegroundBrush(shadowBrush);
            dc.DrawText(shadowFt, new WpfPoint(text.Position.X + 1.2, text.Position.Y + 1.2));
        }

        dc.DrawText(ft, text.Position);
    }

    private static void RenderRedaction(DrawingContext dc, RedactionAnnotation redaction, BitmapSource? baseImage)
    {
        var r = redaction.NormalizedRect;
        if (r.Width < 2 || r.Height < 2) return;

        if (baseImage == null)
        {
            var fallback = new SolidColorBrush(MediaColor.FromArgb(0xD0, 0x20, 0x20, 0x20));
            fallback.Freeze();
            dc.DrawRectangle(fallback, null, r);
            return;
        }

        int x = Math.Clamp((int)Math.Floor(r.X), 0, Math.Max(0, baseImage.PixelWidth - 1));
        int y = Math.Clamp((int)Math.Floor(r.Y), 0, Math.Max(0, baseImage.PixelHeight - 1));
        int right = Math.Clamp((int)Math.Ceiling(r.Right), x + 1, baseImage.PixelWidth);
        int bottom = Math.Clamp((int)Math.Ceiling(r.Bottom), y + 1, baseImage.PixelHeight);
        int w = right - x;
        int h = bottom - y;
        if (w < 2 || h < 2) return;

        int strength = Math.Clamp(redaction.Strength, 4, 36);
        var key = new RedactionCacheKey(baseImage.GetHashCode(), x, y, w, h, redaction.Kind, strength);

        if (!RedactionCache.TryGetValue(key, out var processed))
        {
            if (RedactionCache.Count > 64) RedactionCache.Clear();
            processed = BuildRedactedRegionBitmap(baseImage, x, y, w, h, redaction.Kind, strength);
            RedactionCache[key] = processed;
        }

        dc.DrawImage(processed, new WpfRect(x, y, w, h));
    }

    private static BitmapSource BuildRedactedRegionBitmap(
        BitmapSource source, int x, int y, int w, int h, RedactionKind kind, int strength)
    {
        int stride = w * 4;
        byte[] pixels = new byte[stride * h];
        source.CopyPixels(new Int32Rect(x, y, w, h), pixels, stride, 0);

        if (kind == RedactionKind.Pixelate)
        {
            ApplyPixelateInPlace(pixels, w, h, strength);
        }
        else
        {
            ApplyFastBoxBlurInPlace(pixels, w, h, Math.Max(2, strength));
        }

        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
        wb.Freeze();
        return wb;
    }

    private static void ApplyPixelateInPlace(byte[] pixels, int w, int h, int blockSize)
    {
        int bs = Math.Clamp(blockSize, 4, 48);
        int stride = w * 4;

        for (int by = 0; by < h; by += bs)
        {
            int yEnd = Math.Min(by + bs, h);
            for (int bx = 0; bx < w; bx += bs)
            {
                int xEnd = Math.Min(bx + bs, w);
                long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                int count = 0;

                for (int py = by; py < yEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < xEnd; px++)
                    {
                        int idx = row + px * 4;
                        sumB += pixels[idx];
                        sumG += pixels[idx + 1];
                        sumR += pixels[idx + 2];
                        sumA += pixels[idx + 3];
                        count++;
                    }
                }

                byte avgB = (byte)(sumB / count);
                byte avgG = (byte)(sumG / count);
                byte avgR = (byte)(sumR / count);
                byte avgA = (byte)(sumA / count);

                for (int py = by; py < yEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < xEnd; px++)
                    {
                        int idx = row + px * 4;
                        pixels[idx] = avgB;
                        pixels[idx + 1] = avgG;
                        pixels[idx + 2] = avgR;
                        pixels[idx + 3] = avgA;
                    }
                }
            }
        }
    }

    private static void ApplyFastBoxBlurInPlace(byte[] pixels, int w, int h, int radius)
    {
        int r = Math.Clamp(radius, 2, 32);
        byte[] temp = new byte[pixels.Length];

        // 3 separable box blur passes closely approximate a smooth Gaussian blur in O(N)
        for (int pass = 0; pass < 3; pass++)
        {
            BoxBlurHorizontal(pixels, temp, w, h, r);
            BoxBlurVertical(temp, pixels, w, h, r);
        }
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        int stride = w * 4;
        int window = r * 2 + 1;

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int sumB = 0, sumG = 0, sumR = 0, sumA = 0;

            for (int k = -r; k <= r; k++)
            {
                int sx = Math.Clamp(k, 0, w - 1);
                int idx = row + sx * 4;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int x = 0; x < w; x++)
            {
                int dstIdx = row + x * 4;
                dst[dstIdx] = (byte)(sumB / window);
                dst[dstIdx + 1] = (byte)(sumG / window);
                dst[dstIdx + 2] = (byte)(sumR / window);
                dst[dstIdx + 3] = (byte)(sumA / window);

                int remX = Math.Clamp(x - r, 0, w - 1);
                int addX = Math.Clamp(x + r + 1, 0, w - 1);
                int remIdx = row + remX * 4;
                int addIdx = row + addX * 4;

                sumB += src[addIdx] - src[remIdx];
                sumG += src[addIdx + 1] - src[remIdx + 1];
                sumR += src[addIdx + 2] - src[remIdx + 2];
                sumA += src[addIdx + 3] - src[remIdx + 3];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        int stride = w * 4;
        int window = r * 2 + 1;

        for (int x = 0; x < w; x++)
        {
            int col = x * 4;
            int sumB = 0, sumG = 0, sumR = 0, sumA = 0;

            for (int k = -r; k <= r; k++)
            {
                int sy = Math.Clamp(k, 0, h - 1);
                int idx = sy * stride + col;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int y = 0; y < h; y++)
            {
                int dstIdx = y * stride + col;
                dst[dstIdx] = (byte)(sumB / window);
                dst[dstIdx + 1] = (byte)(sumG / window);
                dst[dstIdx + 2] = (byte)(sumR / window);
                dst[dstIdx + 3] = (byte)(sumA / window);

                int remY = Math.Clamp(y - r, 0, h - 1);
                int addY = Math.Clamp(y + r + 1, 0, h - 1);
                int remIdx = remY * stride + col;
                int addIdx = addY * stride + col;

                sumB += src[addIdx] - src[remIdx];
                sumG += src[addIdx + 1] - src[remIdx + 1];
                sumR += src[addIdx + 2] - src[remIdx + 2];
                sumA += src[addIdx + 3] - src[remIdx + 3];
            }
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

        double maxHead = Math.Max(3.0, Math.Min(48.0, len * 0.65));
        double minHead = Math.Min(14.0, maxHead);
        double headLen = Math.Clamp(shape.Thickness * 4.2, minHead, maxHead);
        double headWidth = headLen * 0.72;

        var shaftEnd = new WpfPoint(
            shape.End.X - ux * (headLen * 0.55),
            shape.End.Y - uy * (headLen * 0.55));
        dc.DrawLine(pen, shape.Start, shaftEnd);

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
