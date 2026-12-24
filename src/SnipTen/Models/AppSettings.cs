using System.IO;

namespace SnipTen.Models;

public sealed class AppSettings
{
    public string Language { get; set; } = "ru";
    public AppThemePreference Theme { get; set; } = AppThemePreference.System;
    public CaptureMode LastCaptureMode { get; set; } = CaptureMode.Rectangle;
    public int DelaySeconds { get; set; } = 0;

    public bool CaptureOnPrintScreen { get; set; } = true;
    public SecondaryHotkeyOption SecondaryHotkey { get; set; } = SecondaryHotkeyOption.CtrlShiftS;

    public PostCaptureBehavior PostCaptureBehavior { get; set; } = PostCaptureBehavior.OpenEditor;
    public int ToastDurationSeconds { get; set; } = 5;
    public bool SmoothScrolling { get; set; } = true;
    public bool EnableAnimations { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool AutoCopyToClipboard { get; set; } = true;
    public bool AutoCopyAfterEdits { get; set; } = true;
    public bool AutoSaveScreenshots { get; set; } = true;
    public string AutoSaveFolder { get; set; } = GetDefaultScreenshotsFolder();
    public SaveImageFormat DefaultSaveFormat { get; set; } = SaveImageFormat.Png;

    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool HideWindowDuringCapture { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    // Remembered drawing preferences
    public string PenColor { get; set; } = "#FFEF4444";
    public double PenThickness { get; set; } = 4.0;
    public string HighlighterColor { get; set; } = "#FFFFEB3B";
    public double HighlighterThickness { get; set; } = 22.0;
    public ShapeKind LastShapeKind { get; set; } = ShapeKind.Arrow;
    public string ShapeStrokeColor { get; set; } = "#FFEF4444";
    public string ShapeFillColor { get; set; } = "#00000000";
    public double ShapeThickness { get; set; } = 4.0;

    // Remembered editor window geometry
    public double EditorWidth { get; set; } = 1080;
    public double EditorHeight { get; set; } = 720;

    public static string GetDefaultScreenshotsFolder()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
        {
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
        return Path.Combine(pictures, "Screenshots");
    }

    public AppSettings Clone()
    {
        return (AppSettings)MemberwiseClone();
    }
}
