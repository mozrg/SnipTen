using System.Windows.Media.Imaging;

namespace SnipTen.Models;

public sealed class CaptureResult
{
    public required BitmapSource Image { get; init; }
    public CaptureMode Mode { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public List<string> AutoSavedPaths { get; set; } = [];

    public string? AutoSavedPath
    {
        get => AutoSavedPaths.Count > 0 ? AutoSavedPaths[0] : null;
        set
        {
            AutoSavedPaths.Clear();
            if (!string.IsNullOrWhiteSpace(value))
                AutoSavedPaths.Add(value);
        }
    }

    public bool CopiedToClipboard { get; set; }
    public List<AnnotationItem>? InitialAnnotations { get; init; }
}
