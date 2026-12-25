using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipTen.Services;

public sealed record ScrollOverlapResult(
    int NewRowsToAppend,
    int OverlapStartInNext,
    int StickyHeaderRows,
    int StickyFooterRows,
    bool IsIdenticalFrame,
    bool Matched);

/// <summary>
/// Pure-algorithmic vertical scrolling screenshot stitcher.
/// Automatically skips scrollbars (uses interior horizontal band), handles sticky headers/footers,
/// detects end-of-page when frames stop advancing, and stitches crisp pixel-aligned strips.
/// </summary>
public static class ScrollingCaptureService
{
    public const int DefaultMaxStitchedHeight = 22000;

    /// <summary>
    /// Computes how many new rows at the bottom of <paramref name="nextPixels"/> extend below <paramref name="prevPixels"/>.
    /// Both buffers are 32-bit BGRA with identical dimensions (w × h).
    /// </summary>
    public static ScrollOverlapResult AnalyzeConsecutiveFrames(
        byte[] prevPixels,
        byte[] nextPixels,
        int width,
        int height,
        bool skipStickyBars = true)
    {
        if (width < 24 || height < 24)
            return new ScrollOverlapResult(0, 0, 0, 0, IsIdenticalFrame: true, Matched: false);

        int stride = width * 4;
        // Exclude outermost 12% on left/right so scrollbars & drop-shadows don't fool overlap matching
        int xStart = Math.Clamp((int)(width * 0.10), 2, Math.Max(2, width / 4));
        int xEnd = Math.Clamp((int)(width * 0.88), xStart + 12, width - 2);
        int xStep = Math.Max(1, (xEnd - xStart) / 96);

        // 1. Check if frames are practically identical (reached bottom of scroll container)
        double fullDiff = ComputeBandMeanAbsDiff(prevPixels, nextPixels, stride, 0, 0, height, xStart, xEnd, xStep, rowStep: 2);
        if (fullDiff < 2.2)
            return new ScrollOverlapResult(0, 0, 0, 0, IsIdenticalFrame: true, Matched: true);

        // 2. Detect optional sticky top header (rows matching row-for-row from y=0 downward, capped at 32% of frame height)
        int stickyHeader = 0;
        int stickyFooter = 0;
        if (skipStickyBars)
        {
            int maxStickyHeader = Math.Min(height / 3, 240);
            while (stickyHeader < maxStickyHeader)
            {
                double rowDiff = ComputeRowMeanAbsDiff(prevPixels, nextPixels, stride, stickyHeader, stickyHeader, xStart, xEnd, xStep);
                if (rowDiff > 3.5) break;
                stickyHeader++;
            }
            if (stickyHeader < 16) stickyHeader = 0;

            int maxStickyFooter = Math.Min(height / 4, 180);
            while (stickyFooter < maxStickyFooter)
            {
                int y = height - 1 - stickyFooter;
                if (y <= stickyHeader + 24) break;
                double rowDiff = ComputeRowMeanAbsDiff(prevPixels, nextPixels, stride, y, y, xStart, xEnd, xStep);
                if (rowDiff > 3.5) break;
                stickyFooter++;
            }
            if (stickyFooter < 12) stickyFooter = 0;
        }

        int contentTop = stickyHeader;
        int contentBottom = height - stickyFooter; // exclusive
        int contentHeight = contentBottom - contentTop;
        if (contentHeight < 32)
            return new ScrollOverlapResult(0, 0, stickyHeader, stickyFooter, IsIdenticalFrame: true, Matched: false);

        // 4. Match a probe band near the bottom of prev's scrollable content against candidate positions in next
        int probeHeight = Math.Clamp(contentHeight / 5, 24, 96);
        int probeStartInPrev = contentBottom - probeHeight;

        // Candidate scroll distance `shift` (how many pixels content scrolled UP -> next[y - shift] ≈ prev[y])
        int maxShift = contentHeight - probeHeight - 2;
        if (maxShift < 4)
            return new ScrollOverlapResult(0, 0, stickyHeader, stickyFooter, IsIdenticalFrame: false, Matched: false);

        double bestScore = double.MaxValue;
        int bestShift = 0;

        // Coarse search (step 2) then fine refinement (±3 px)
        for (int shift = 4; shift <= maxShift; shift += 2)
        {
            int nextProbeStart = probeStartInPrev - shift;
            if (nextProbeStart < contentTop) break;

            double diff = ComputeBandMeanAbsDiff(
                prevPixels, nextPixels, stride,
                probeStartInPrev, nextProbeStart, probeHeight,
                xStart, xEnd, xStep, rowStep: 2);

            if (diff < bestScore)
            {
                bestScore = diff;
                bestShift = shift;
            }
        }

        int fineLo = Math.Max(2, bestShift - 3);
        int fineHi = Math.Min(maxShift, bestShift + 3);
        for (int shift = fineLo; shift <= fineHi; shift++)
        {
            int nextProbeStart = probeStartInPrev - shift;
            if (nextProbeStart < contentTop) break;

            double diff = ComputeBandMeanAbsDiff(
                prevPixels, nextPixels, stride,
                probeStartInPrev, nextProbeStart, probeHeight,
                xStart, xEnd, xStep, rowStep: 1);

            if (diff < bestScore)
            {
                bestScore = diff;
                bestShift = shift;
            }
        }

        // Verify match across a broader overlap region so flat/repeating stripes don't falsely snap to shift=2
        if (bestShift >= 4 && bestScore <= 14.0)
        {
            int verifyHeight = Math.Min(contentHeight - bestShift, 180);
            if (verifyHeight >= probeHeight)
            {
                int prevVerifyStart = contentBottom - verifyHeight;
                int nextVerifyStart = prevVerifyStart - bestShift;
                if (nextVerifyStart >= contentTop)
                {
                    double verifyDiff = ComputeBandMeanAbsDiff(
                        prevPixels, nextPixels, stride,
                        prevVerifyStart, nextVerifyStart, verifyHeight,
                        xStart, xEnd, xStep, rowStep: 2);

                    if (verifyDiff <= 16.0)
                    {
                        int appendStartInNext = contentBottom - bestShift;
                        return new ScrollOverlapResult(
                            NewRowsToAppend: bestShift,
                            OverlapStartInNext: appendStartInNext,
                            StickyHeaderRows: stickyHeader,
                            StickyFooterRows: stickyFooter,
                            IsIdenticalFrame: false,
                            Matched: true);
                    }
                }
            }
        }

        return new ScrollOverlapResult(0, 0, stickyHeader, stickyFooter, IsIdenticalFrame: false, Matched: false);
    }

    /// <summary>
    /// Stitches an ordered sequence of captured scrolling frames into a single crisp BitmapSource.
    /// </summary>
    public static BitmapSource StitchFrames(
        IReadOnlyList<BitmapSource> frames,
        int maxTotalHeight = DefaultMaxStitchedHeight,
        bool skipStickyBars = true)
    {
        if (frames == null || frames.Count == 0)
            throw new ArgumentException("At least one frame is required.", nameof(frames));

        var first = ScreenCaptureService.NormalizeTo96DpiBgra32(frames[0]);
        if (frames.Count == 1)
            return first;

        int width = first.PixelWidth;
        int height = first.PixelHeight;
        int stride = width * 4;

        byte[] prevPixels = CopyBgraPixels(first);

        // We keep the full first frame's pixels (trimmed of sticky footer ONLY if subsequent frames append below it)
        var strips = new List<(byte[] Pixels, int SourceRow, int RowCount)>
        {
            (prevPixels, 0, height)
        };
        int totalHeight = height;
        int lastStickyFooter = 0;

        for (int i = 1; i < frames.Count; i++)
        {
            if (totalHeight >= maxTotalHeight) break;

            var curr = ScreenCaptureService.NormalizeTo96DpiBgra32(frames[i]);
            if (curr.PixelWidth != width || curr.PixelHeight != height)
                continue;

            byte[] nextPixels = CopyBgraPixels(curr);
            var analysis = AnalyzeConsecutiveFrames(prevPixels, nextPixels, width, height, skipStickyBars);

            if (analysis.IsIdenticalFrame)
                continue;

            int newRows;
            int srcRow;
            if (analysis.Matched && analysis.NewRowsToAppend > 0)
            {
                // Trim sticky footer from previous tail before appending new scrolled content
                if (analysis.StickyFooterRows > 0 && strips.Count > 0)
                {
                    var last = strips[^1];
                    int trim = Math.Min(analysis.StickyFooterRows, Math.Max(0, last.RowCount - 1));
                    if (trim > 0)
                    {
                        strips[^1] = (last.Pixels, last.SourceRow, last.RowCount - trim);
                        totalHeight -= trim;
                    }
                }

                newRows = analysis.NewRowsToAppend + analysis.StickyFooterRows;
                srcRow = analysis.OverlapStartInNext;
                lastStickyFooter = analysis.StickyFooterRows;
            }
            else
            {
                // Fallback if page jumped past 100% of frame height (append full scrollable body)
                srcRow = analysis.StickyHeaderRows;
                newRows = height - srcRow;
                lastStickyFooter = analysis.StickyFooterRows;
            }

            if (srcRow < 0) srcRow = 0;
            if (srcRow + newRows > height) newRows = height - srcRow;
            if (totalHeight + newRows > maxTotalHeight)
                newRows = Math.Max(0, maxTotalHeight - totalHeight);

            if (newRows > 0)
            {
                strips.Add((nextPixels, srcRow, newRows));
                totalHeight += newRows;
                prevPixels = nextPixels;
            }
        }

        _ = lastStickyFooter;
        byte[] finalPixels = new byte[stride * totalHeight];
        int dstRow = 0;
        foreach (var (pixels, sourceRow, rowCount) in strips)
        {
            int copyBytes = rowCount * stride;
            Buffer.BlockCopy(pixels, sourceRow * stride, finalPixels, dstRow * stride, copyBytes);
            dstRow += rowCount;
        }

        var wb = new WriteableBitmap(width, totalHeight, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, width, totalHeight), finalPixels, stride, 0);
        wb.Freeze();
        return wb;
    }

    private static byte[] CopyBgraPixels(BitmapSource bmp)
    {
        int stride = bmp.PixelWidth * 4;
        byte[] buf = new byte[stride * bmp.PixelHeight];
        bmp.CopyPixels(buf, stride, 0);
        return buf;
    }

    private static double ComputeRowMeanAbsDiff(
        byte[] a, byte[] b, int stride, int rowA, int rowB, int xStart, int xEnd, int xStep)
    {
        long sum = 0;
        int samples = 0;
        int offA = rowA * stride;
        int offB = rowB * stride;
        for (int x = xStart; x < xEnd; x += xStep)
        {
            int iA = offA + x * 4;
            int iB = offB + x * 4;
            sum += Math.Abs(a[iA] - b[iB])
                 + Math.Abs(a[iA + 1] - b[iB + 1])
                 + Math.Abs(a[iA + 2] - b[iB + 2]);
            samples += 3;
        }
        return samples > 0 ? (double)sum / samples : 255.0;
    }

    private static double ComputeBandMeanAbsDiff(
        byte[] a, byte[] b, int stride,
        int startRowA, int startRowB, int rowCount,
        int xStart, int xEnd, int xStep, int rowStep)
    {
        long sum = 0;
        int samples = 0;
        for (int r = 0; r < rowCount; r += rowStep)
        {
            int offA = (startRowA + r) * stride;
            int offB = (startRowB + r) * stride;
            for (int x = xStart; x < xEnd; x += xStep)
            {
                int iA = offA + x * 4;
                int iB = offB + x * 4;
                sum += Math.Abs(a[iA] - b[iB])
                     + Math.Abs(a[iA + 1] - b[iB + 1])
                     + Math.Abs(a[iA + 2] - b[iB + 2]);
                samples += 3;
            }
        }
        return samples > 0 ? (double)sum / samples : 255.0;
    }
}
