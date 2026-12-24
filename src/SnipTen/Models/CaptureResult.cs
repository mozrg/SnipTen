using System.Windows.Media.Imaging;

namespace SnipTen.Models;

public sealed class CaptureResult
{
    public required BitmapSource Image { get; init; }
    public CaptureMode Mode { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string? AutoSavedPath { get; set; }
    public bool CopiedToClipboard { get; set; }
    public List<AnnotationItem>? InitialAnnotations { get; init; }
}
