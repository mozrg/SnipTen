using SnipTen.Models;
using SnipTen.Services;
using Xunit;
using WpfPoint = System.Windows.Point;

namespace SnipTen.Tests;

public sealed class VirtualScreenMapperTests
{
    [Fact]
    public void MixedDpiTwoMonitors_LeftSecondary100PercentAndPrimary150Percent_MapsRoundTrip()
    {
        // Monitor 2 (left, 100%): (-1920, 0) .. (0, 1080)
        // Monitor 1 (primary, 150%): (0, 0) .. (2560, 1440)
        // Virtual screen physical bounds: Left=-1920, Top=0, Width=4480, Height=1440
        // Suppose overlay HWND has WPF DPI scale 1.5 -> ActualWidth=4480/1.5, ActualHeight=1440/1.5
        const int vLeft = -1920, vTop = 0, vW = 4480, vH = 1440;
        double canvasW = vW / 1.5;
        double canvasH = vH / 1.5;

        // Point on left secondary monitor (100% DPI)
        var ptSecondary = VirtualScreenMapper.PhysicalToCanvas(-960, 540, vLeft, vTop, vW, vH, canvasW, canvasH);
        var backSecondary = VirtualScreenMapper.CanvasToPhysical(ptSecondary.X, ptSecondary.Y, vLeft, vTop, vW, vH, canvasW, canvasH);
        Assert.InRange(backSecondary.X, -960.01, -959.99);
        Assert.InRange(backSecondary.Y, 539.99, 540.01);

        // Point on primary monitor (150% DPI)
        var ptPrimary = VirtualScreenMapper.PhysicalToCanvas(1280, 720, vLeft, vTop, vW, vH, canvasW, canvasH);
        var backPrimary = VirtualScreenMapper.CanvasToPhysical(ptPrimary.X, ptPrimary.Y, vLeft, vTop, vW, vH, canvasW, canvasH);
        Assert.InRange(backPrimary.X, 1279.99, 1280.01);
        Assert.InRange(backPrimary.Y, 719.99, 720.01);

        // Monitor boundary (X=0) lands at exact proportion 1920 / 4480 of canvasW
        var seam = VirtualScreenMapper.PhysicalToCanvas(0, 0, vLeft, vTop, vW, vH, canvasW, canvasH);
        Assert.InRange(seam.X, (1920.0 / 4480.0) * canvasW - 0.01, (1920.0 / 4480.0) * canvasW + 0.01);
    }

    [Fact]
    public void CropRectAcrossNegativeOriginAndInvertedDragMatchesExactBitmapPixels()
    {
        // Secondary monitor above & left: virtual origin (-1920, -1080), total 3840 x 2160
        var crop = VirtualScreenMapper.PhysicalPointsToBitmapCropRect(
            new WpfPoint(-100, -200),
            new WpfPoint(-900, -700),
            virtualLeft: -1920,
            virtualTop: -1080,
            bitmapWidth: 3840,
            bitmapHeight: 2160);

        Assert.Equal(1020, crop.X); // -900 - (-1920)
        Assert.Equal(380, crop.Y);  // -700 - (-1080)
        Assert.Equal(800, crop.Width);
        Assert.Equal(500, crop.Height);
    }

    [Fact]
    public void ClampRegionToVirtualScreenHandlesMonitorDisconnectGracefully()
    {
        // Saved region was on a disconnected second monitor at X=2400; current virtual width is 1920
        var saved = new SavedRegion { X = 2400, Y = 100, Width = 500, Height = 300 };
        var clamped = VirtualScreenMapper.ClampRegionToVirtualScreen(saved, virtualWidth: 1920, virtualHeight: 1080);

        Assert.True(clamped.X >= 0 && clamped.X + clamped.Width <= 1920);
        Assert.True(clamped.Y >= 0 && clamped.Y + clamped.Height <= 1080);
        Assert.True(clamped.Width >= 8 && clamped.Height >= 8);
    }
}
