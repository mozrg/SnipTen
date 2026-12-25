namespace SnipTen.Models;

public enum CaptureMode
{
    Rectangle = 0,
    Window = 1,
    Fullscreen = 2,
    Freeform = 3,
    Ruler = 4,
    Scrolling = 5
}

public enum EditorTool
{
    Select = 0,
    Pen = 1,
    Highlighter = 2,
    Shape = 3,
    Eraser = 4,
    Crop = 5,
    Text = 6,
    Redact = 7,
    StepMarker = 8,
    Ruler = 9,
    Magnifier = 10,
    Spotlight = 11
}

public enum ShapeKind
{
    Rectangle = 0,
    RoundedRectangle = 1,
    Ellipse = 2,
    Line = 3,
    Arrow = 4
}

public enum RedactionKind
{
    Pixelate = 0,
    Blur = 1
}

public enum AppThemePreference
{
    System = 0,
    Dark = 1,
    Light = 2
}

public enum PostCaptureBehavior
{
    OpenEditor = 0,
    QuietToast = 1,
    QuickMarkup = 2
}

public enum SaveImageFormat
{
    Png = 0,
    Jpeg = 1,
    Bmp = 2,
    Gif = 3,
    Tiff = 4,
    Ico = 5,
    Pdf = 6
}

public enum SecondaryHotkeyOption
{
    None = 0,
    CtrlShiftS = 1,
    AltS = 2,
    CtrlAltS = 3
}

public enum RepeatHotkeyOption
{
    None = 0,
    CtrlShiftR = 1,
    AltR = 2,
    ShiftPrintScreen = 3
}

public enum TrayLeftClickAction
{
    NewSnip = 0,
    OpenMenu = 1,
    OpenApp = 2,
    RecordVideo = 3,
    OpenHistory = 4
}

public enum WatermarkPosition
{
    BottomRight = 0,
    BottomLeft = 1,
    TopRight = 2,
    TopLeft = 3,
    Center = 4,
    Custom = 5
}

public enum StitchDirection
{
    Right = 0,
    Bottom = 1
}

public enum ColorPickerFormat
{
    HexWithHash = 0,
    HexNoHash = 1,
    Rgb = 2,
    Hsl = 3
}

public enum LoupeDisplayTrigger
{
    AlwaysOnCapture = 0,
    OnlyWhileSelecting = 1,
    ManualOnly = 2
}

public enum ShutterSoundPreset
{
    SoftShutter = 0,
    CalmClick = 1,
    SoftTap = 2,
    CustomFile = 3
}
