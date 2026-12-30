using System.IO;

namespace SnipTen.Models;

public sealed class SavedRegion
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsValid => Width >= 8 && Height >= 8;
}

public sealed class AppSettings
{
    public string Language { get; set; } = "ru";
    public AppThemePreference Theme { get; set; } = AppThemePreference.System;
    public CaptureMode LastCaptureMode { get; set; } = CaptureMode.Rectangle;
    public int DelaySeconds { get; set; } = 0;

    public bool CaptureOnPrintScreen { get; set; } = true;
    // Legacy dropdown properties kept for seamless migration from v1.0.0 settings.json
    public SecondaryHotkeyOption SecondaryHotkey { get; set; } = SecondaryHotkeyOption.CtrlShiftS;
    public RepeatHotkeyOption RepeatRegionHotkey { get; set; } = RepeatHotkeyOption.CtrlShiftR;

    // Custom free-form global hotkeys (v1.0.1+)
    public HotkeyBinding? CustomCaptureHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 }; // Ctrl+Shift+S
    public HotkeyBinding? CustomRepeatHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };  // Ctrl+Shift+R
    public HotkeyBinding? CustomRulerHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x4D };   // Ctrl+Shift+M
    public HotkeyBinding? CustomQrHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x51 };      // Ctrl+Shift+Q
    public HotkeyBinding? CustomVideoHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x56 };   // Ctrl+Shift+V
    public HotkeyBinding? CustomVideoPauseHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x50 }; // Ctrl+Shift+P
    public HotkeyBinding? CustomScrollingHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x4C };  // Ctrl+Shift+L

    public bool ShowMagnifierLoupe { get; set; } = true;
    public int LoupeGridSize { get; set; } = 11; // Odd value 5..111 (5 = 26x max zoom, 111 = 1.2x widest zoom-out)
    public bool LoupeShowCrosshair { get; set; } = true;
    public bool ShowHexColorPicker { get; set; } = true;
    public ColorPickerFormat ColorCopyFormat { get; set; } = ColorPickerFormat.HexWithHash;
    public LoupeDisplayTrigger LoupeShowTrigger { get; set; } = LoupeDisplayTrigger.AlwaysOnCapture;
    public bool LoupeShowCoordinates { get; set; } = true;
    public bool LoupeShowHint { get; set; } = true;

    // Scrolling capture settings
    public int ScrollStepNotches { get; set; } = 4; // 2=small, 4=normal, 6=large, 8=extra large
    public int ScrollStepDelayMs { get; set; } = 300;
    public int ScrollMaxFrames { get; set; } = 32;
    public int ScrollMaxHeightPx { get; set; } = 22000;
    public bool ScrollAutoStopAtEnd { get; set; } = true;
    public bool ScrollSkipStickyHeaders { get; set; } = true;

    // Capture enhancements (v1.0.14+)
    public bool GameDndMode { get; set; } = false;
    public bool IncludeCursorInScreenshots { get; set; } = false;
    public bool PlayShutterSound { get; set; } = false;
    public ShutterSoundPreset ShutterSoundPreset { get; set; } = ShutterSoundPreset.SoftShutter;
    public string CustomShutterSoundPath { get; set; } = "";

    // Personal data auto-redaction button & workflow (enabled by default)
    public bool AutoRedactPersonalDataEnabled { get; set; } = true;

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
    public List<SaveImageFormat> EnabledSaveFormats { get; set; } = [SaveImageFormat.Png];

    // File naming template, year-month auto-subfolders, and old-file auto-cleanup
    public string FileNameTemplate { get; set; } = "";
    public bool OrganizeByYearMonth { get; set; } = false;
    public bool AutoCleanupEnabled { get; set; } = false;
    public int AutoCleanupDays { get; set; } = 30;
    public bool AutoCleanupUseRecycleBin { get; set; } = true;

    // Quick watermark settings (1-click in editor or optional auto-apply)
    public bool WatermarkAutoApply { get; set; } = false;
    public string WatermarkText { get; set; } = "SnipTen";
    public string WatermarkImagePath { get; set; } = "";
    public WatermarkPosition WatermarkPosition { get; set; } = WatermarkPosition.BottomRight;
    public double WatermarkCustomX { get; set; } = 0.88;
    public double WatermarkCustomY { get; set; } = 0.90;
    public int WatermarkOpacity { get; set; } = 45;
    public int WatermarkFontSize { get; set; } = 18;

    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool HideWindowDuringCapture { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool RunAsAdminForGames { get; set; } = false;

    // Window bounds, layout & mode memory persistence
    public bool RememberWindowBounds { get; set; } = true;
    public bool RememberCaptureMode { get; set; } = true;
    public bool RememberQuickMarkupOnOverlay { get; set; } = false;
    public bool RememberEditorTools { get; set; } = true;
    public bool RememberVideoEditorOptions { get; set; } = true;
    public bool RememberLastSettingsTab { get; set; } = false;
    public string LastSettingsTab { get; set; } = "General";
    public bool VideoTrimFastCopy { get; set; } = true;
    public bool VideoTrimMuteExport { get; set; } = false;
    public double VideoTrimSpeed { get; set; } = 1.0;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double EditorWidth { get; set; } = 1080;
    public double EditorHeight { get; set; } = 720;
    public bool EditorMaximized { get; set; } = false;

    // Settings window bounds persistence (works when opened from tray or main window)
    public double? SettingsWindowLeft { get; set; }
    public double? SettingsWindowTop { get; set; }
    public double? SettingsWindowWidth { get; set; }
    public double? SettingsWindowHeight { get; set; }

    // Last captured physical region for Repeat Last Region hotkey
    public SavedRegion? LastCaptureRegion { get; set; }

    // Remembered drawing & editor preferences
    public EditorTool LastEditorTool { get; set; } = EditorTool.Pen;
    public string PenColor { get; set; } = "#FFEF4444";
    public double PenThickness { get; set; } = 4.0;
    public string HighlighterColor { get; set; } = "#FFFFEB3B";
    public double HighlighterThickness { get; set; } = 22.0;
    public ShapeKind LastShapeKind { get; set; } = ShapeKind.Arrow;
    public string ShapeStrokeColor { get; set; } = "#FFEF4444";
    public string ShapeFillColor { get; set; } = "#00000000";
    public double ShapeThickness { get; set; } = 4.0;

    // Text tool preferences
    public string TextColor { get; set; } = "#FFEF4444";
    public double TextFontSize { get; set; } = 24.0;
    public bool TextBold { get; set; } = true;
    public bool TextBackgroundPill { get; set; } = false;

    // Blur / Pixelate preferences
    public RedactionKind LastRedactionKind { get; set; } = RedactionKind.Pixelate;
    public int RedactionStrength { get; set; } = 12;

    // Step marker preferences
    public string StepMarkerColor { get; set; } = "#FFEF4444";
    public double StepMarkerRadius { get; set; } = 16.0;

    // Magnifier callout preferences
    public string MagnifierColor { get; set; } = "#FF60CDFF";
    public double MagnifierZoom { get; set; } = 2.5;
    public double MagnifierRadius { get; set; } = 78.0;

    // Spotlight tool preferences
    public int SpotlightDimPercent { get; set; } = 62;
    public string SpotlightBorderColor { get; set; } = "#FF60CDFF";

    // Stitch / collage preferences
    public int StitchGapPx { get; set; } = 8;
    public Services.StitchBackground StitchBackground { get; set; } = Services.StitchBackground.Dark;
    public bool StitchBeforeAfterBadges { get; set; } = false;

    // Quick Markup preferences
    public string QuickMarkupColor { get; set; } = "#FFEF4444";
    public double QuickMarkupThickness { get; set; } = 5.0;

    // OCR & Translation preferences
    public string OcrLanguageTag { get; set; } = "auto";
    public bool OcrEnhanceContrast { get; set; } = true;
    public string TranslateTargetLanguage { get; set; } = "";

    // Beautify Export preferences
    public int BeautifyPresetIndex { get; set; } = 0;
    public string BeautifyCustomColor { get; set; } = "#FF7B6CF6";
    public int BeautifyPadding { get; set; } = 52;
    public int BeautifyCornerRadius { get; set; } = 14;
    public int BeautifyShadowPercent { get; set; } = 60;
    public int BeautifyAspectIndex { get; set; } = 0; // 0=Auto, 1=16:9, 2=4:3, 3=1:1

    // Video Recording Addon preferences (optional module)
    public Services.VideoCaptureMode VideoCaptureMode { get; set; } = Services.VideoCaptureMode.SelectRegion;
    public string VideoTargetDisplay { get; set; } = ""; // "" = Primary monitor, "\\.\DISPLAYx", or "ALL"
    public string VideoTargetWindowProcess { get; set; } = ""; // "" = pick window on screen at start
    public string VideoTargetWindowTitle { get; set; } = "";
    public Services.VideoCaptureBackend VideoCaptureBackend { get; set; } = Services.VideoCaptureBackend.Auto;
    public int VideoStartDelaySeconds { get; set; } = 0;
    public string VideoSaveFolder { get; set; } = GetDefaultVideosFolder();
    public Services.VideoOutputFormat VideoFormat { get; set; } = Services.VideoOutputFormat.Mp4;
    public int VideoFps { get; set; } = 30;
    public Services.VideoQuality VideoQuality { get; set; } = Services.VideoQuality.High;
    public Services.VideoRateControlMode VideoRateControlMode { get; set; } = Services.VideoRateControlMode.QualityVbr;
    public int VideoCustomQp { get; set; } = 12; // 0 = Lossless, 10..14 = Screen-accurate, 40 = Compact
    public int VideoCustomBitrateMbps { get; set; } = 0; // 0 = Auto/Uncapped in QualityVbr; 2..150 Mbps target or peak cap
    public Services.VideoChromaFormat VideoChromaFormat { get; set; } = Services.VideoChromaFormat.Yuv420;
    public Services.VideoColorRange VideoColorRange { get; set; } = Services.VideoColorRange.Full;
    public int VideoKeyframeIntervalSeconds { get; set; } = 2;
    public Services.VideoHardwareEncoder VideoHardwareEncoder { get; set; } = Services.VideoHardwareEncoder.Auto;
    public Services.VideoEncoderPreset VideoEncoderPreset { get; set; } = Services.VideoEncoderPreset.Veryfast;
    public bool VideoExcludeWindowTitleBar { get; set; } = true;
    public int VideoAudioBitrateKbps { get; set; } = 192;
    public bool VideoRecordSystemAudio { get; set; } = true;
    public int VideoSystemAudioVolumePercent { get; set; } = 100;
    public bool VideoRecordMicrophone { get; set; } = false;
    public int VideoMicrophoneVolumePercent { get; set; } = 100;
    public string VideoMicrophoneDeviceId { get; set; } = ""; // "" = Windows default capture device
    public bool VideoDrawCursor { get; set; } = true;
    public bool VideoShowRecordingFrame { get; set; } = true;
    public bool VideoShowFloatingBar { get; set; } = false;
    public bool VideoOpenTrimAfterRecord { get; set; } = false;
    public bool VideoHighlightClicks { get; set; } = false;
    public bool VideoShowKeystrokes { get; set; } = false;
    public Services.KeystrokeOverlayPosition VideoKeystrokePosition { get; set; } = Services.KeystrokeOverlayPosition.BottomCenter;
    public double VideoKeystrokeCustomX { get; set; } = 0.50;
    public double VideoKeystrokeCustomY { get; set; } = 0.88;
    public bool VideoCopyToClipboard { get; set; } = true;
    public bool VideoShowStartToast { get; set; } = true;
    public bool VideoShowToast { get; set; } = true;
    public int VideoAutoStopMinutes { get; set; } = 0; // 0 = disabled, 1..240 minutes

    // Tray menu & icon customization
    public TrayLeftClickAction TrayLeftClickAction { get; set; } = TrayLeftClickAction.NewSnip;
    public bool TrayShowHeader { get; set; } = true;
    public bool TrayCompactMode { get; set; } = false;
    public bool TrayShowNewSnip { get; set; } = true;
    public bool TrayShowScrolling { get; set; } = true;
    public bool TrayShowRecordVideo { get; set; } = true;
    public bool TrayShowRepeatLast { get; set; } = true;
    public bool TrayShowRuler { get; set; } = true;
    public bool TrayShowQrScan { get; set; } = true;
    public bool TrayShowDelay3 { get; set; } = true;
    public bool TrayShowDelay5 { get; set; } = true;
    public bool TrayShowHistory { get; set; } = true;
    public bool TrayShowOpenApp { get; set; } = true;
    public bool TrayShowOpenFolder { get; set; } = true;
    public bool TrayShowRestartAdmin { get; set; } = true;

    public void EnsureHotkeysInitialized(bool migratedFromLegacy)
    {
        if (migratedFromLegacy)
        {
            CustomCaptureHotkey = SecondaryHotkey switch
            {
                SecondaryHotkeyOption.CtrlShiftS => new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x53 },
                SecondaryHotkeyOption.AltS => new HotkeyBinding { Alt = true, VirtualKey = 0x53 },
                SecondaryHotkeyOption.CtrlAltS => new HotkeyBinding { Ctrl = true, Alt = true, VirtualKey = 0x53 },
                _ => new HotkeyBinding()
            };
            CustomRepeatHotkey = RepeatRegionHotkey switch
            {
                RepeatHotkeyOption.CtrlShiftR => new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x52 },
                RepeatHotkeyOption.AltR => new HotkeyBinding { Alt = true, VirtualKey = 0x52 },
                RepeatHotkeyOption.ShiftPrintScreen => new HotkeyBinding { Shift = true, VirtualKey = 0x2C },
                _ => new HotkeyBinding()
            };
        }

        CustomCaptureHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x53 };
        CustomRepeatHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x52 };
        CustomRulerHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x4D };
        CustomQrHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x51 };
        CustomVideoHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x56 };
        CustomVideoPauseHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x50 };
        CustomScrollingHotkey ??= new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x4C };
    }

    public List<SaveImageFormat> GetEffectiveSaveFormats()
    {
        if (EnabledSaveFormats == null || EnabledSaveFormats.Count == 0)
            return [DefaultSaveFormat];
        return EnabledSaveFormats.Distinct().ToList();
    }

    public void EnsureDefaultsValid()
    {
        if (string.IsNullOrWhiteSpace(Language))
            Language = "ru";
        if (string.IsNullOrWhiteSpace(AutoSaveFolder))
            AutoSaveFolder = GetDefaultScreenshotsFolder();
        if (string.IsNullOrWhiteSpace(VideoSaveFolder))
            VideoSaveFolder = GetDefaultVideosFolder();
        if (EnabledSaveFormats == null || EnabledSaveFormats.Count == 0)
            EnabledSaveFormats = [DefaultSaveFormat];
        ToastDurationSeconds = Math.Clamp(ToastDurationSeconds, 0, 120);
        VideoFps = VideoFps is 15 or 24 or 30 or 60 or 90 or 120 ? VideoFps : 30;
        VideoStartDelaySeconds = VideoStartDelaySeconds is 0 or 3 or 5 ? VideoStartDelaySeconds : 0;
        VideoAudioBitrateKbps = VideoAudioBitrateKbps is 128 or 192 or 256 or 320 ? VideoAudioBitrateKbps : 192;
        if (!Enum.IsDefined(VideoQuality))
            VideoQuality = Services.VideoQuality.High;
        if (!Enum.IsDefined(VideoEncoderPreset))
            VideoEncoderPreset = Services.VideoEncoderPreset.Veryfast;
        if (!Enum.IsDefined(VideoRateControlMode))
            VideoRateControlMode = Services.VideoRateControlMode.QualityVbr;
        VideoCustomQp = Math.Clamp(VideoCustomQp, 0, 40);
        VideoCustomBitrateMbps = VideoCustomBitrateMbps <= 0 ? 0 : Math.Clamp(VideoCustomBitrateMbps, 2, 150);
        if (!Enum.IsDefined(VideoChromaFormat))
            VideoChromaFormat = Services.VideoChromaFormat.Yuv420;
        if (!Enum.IsDefined(VideoColorRange))
            VideoColorRange = Services.VideoColorRange.Full;
        VideoKeyframeIntervalSeconds = VideoKeyframeIntervalSeconds is 1 or 2 or 3 or 5 ? VideoKeyframeIntervalSeconds : 2;

        // Migrate legacy v1.0.8/v1.0.9 VideoCaptureMode values seamlessly:
        // 2 (PrimaryMonitor) -> Display + Primary ("")
        // 3 (AllMonitors)    -> Display + All Monitors ("ALL")
        int rawMode = (int)VideoCaptureMode;
        if (rawMode == 2)
        {
            VideoCaptureMode = Services.VideoCaptureMode.Display;
            if (string.IsNullOrWhiteSpace(VideoTargetDisplay))
                VideoTargetDisplay = "";
        }
        else if (rawMode == 3)
        {
            VideoCaptureMode = Services.VideoCaptureMode.Display;
            VideoTargetDisplay = "ALL";
        }
        else if (!Enum.IsDefined(VideoCaptureMode))
        {
            VideoCaptureMode = Services.VideoCaptureMode.SelectRegion;
        }

        if (!Enum.IsDefined(VideoKeystrokePosition))
            VideoKeystrokePosition = Services.KeystrokeOverlayPosition.BottomCenter;
        if (!Enum.IsDefined(VideoHardwareEncoder))
            VideoHardwareEncoder = Services.VideoHardwareEncoder.Auto;
        VideoSystemAudioVolumePercent = Math.Clamp(VideoSystemAudioVolumePercent, 10, 200);
        VideoMicrophoneVolumePercent = Math.Clamp(VideoMicrophoneVolumePercent, 10, 200);
        if (!Enum.IsDefined(TrayLeftClickAction))
            TrayLeftClickAction = TrayLeftClickAction.NewSnip;
        if (!Enum.IsDefined(WatermarkPosition))
            WatermarkPosition = WatermarkPosition.BottomRight;
        if (!Enum.IsDefined(ColorCopyFormat))
            ColorCopyFormat = ColorPickerFormat.HexWithHash;
        if (!Enum.IsDefined(LoupeShowTrigger))
            LoupeShowTrigger = LoupeDisplayTrigger.AlwaysOnCapture;
        if (!Enum.IsDefined(ShutterSoundPreset))
            ShutterSoundPreset = ShutterSoundPreset.SoftShutter;
        CustomShutterSoundPath ??= "";
        if (PostCaptureBehavior == PostCaptureBehavior.QuickMarkup)
            PostCaptureBehavior = PostCaptureBehavior.OpenEditor;
        LoupeGridSize = Math.Clamp(LoupeGridSize, 5, 111);
        if (LoupeGridSize % 2 == 0) LoupeGridSize = Math.Min(111, LoupeGridSize + 1);
        ScrollStepNotches = Math.Clamp(ScrollStepNotches, 1, 12);
        ScrollStepDelayMs = Math.Clamp(ScrollStepDelayMs, 100, 1500);
        ScrollMaxFrames = Math.Clamp(ScrollMaxFrames, 5, 120);
        ScrollMaxHeightPx = Math.Clamp(ScrollMaxHeightPx, 4000, 45000);
        VideoKeystrokeCustomX = Math.Clamp(double.IsFinite(VideoKeystrokeCustomX) ? VideoKeystrokeCustomX : 0.50, 0.04, 0.96);
        VideoKeystrokeCustomY = Math.Clamp(double.IsFinite(VideoKeystrokeCustomY) ? VideoKeystrokeCustomY : 0.88, 0.04, 0.96);
        WatermarkCustomX = Math.Clamp(double.IsFinite(WatermarkCustomX) ? WatermarkCustomX : 0.88, 0.04, 0.96);
        WatermarkCustomY = Math.Clamp(double.IsFinite(WatermarkCustomY) ? WatermarkCustomY : 0.90, 0.04, 0.96);
        VideoAutoStopMinutes = Math.Clamp(VideoAutoStopMinutes, 0, 240);
        AutoCleanupDays = Math.Clamp(AutoCleanupDays, 1, 365);
        WatermarkOpacity = Math.Clamp(WatermarkOpacity, 10, 100);
        WatermarkFontSize = Math.Clamp(WatermarkFontSize, 10, 72);
        SpotlightDimPercent = Math.Clamp(SpotlightDimPercent, 25, 90);
        StitchGapPx = StitchGapPx is 0 or 8 or 16 or 24 ? StitchGapPx : 8;
        if (!Enum.IsDefined(StitchBackground))
            StitchBackground = Services.StitchBackground.Dark;

        FileNameTemplate ??= "";
        WatermarkText ??= "";
        WatermarkImagePath ??= "";
        VideoTargetDisplay ??= "";
        VideoTargetWindowProcess ??= "";
        VideoTargetWindowTitle ??= "";
        VideoMicrophoneDeviceId ??= "";
        LastSettingsTab = string.IsNullOrWhiteSpace(LastSettingsTab) ? "General" : LastSettingsTab;
        VideoTrimSpeed = VideoTrimSpeed is 0.5 or 1.0 or 1.5 or 2.0 ? VideoTrimSpeed : 1.0;
    }

    public void ResetHotkeysToDefault()
    {
        CaptureOnPrintScreen = true;
        CustomCaptureHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x53 };
        CustomRepeatHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x52 };
        CustomRulerHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x4D };
        CustomQrHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x51 };
        CustomVideoHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x56 };
        CustomVideoPauseHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x50 };
        CustomScrollingHotkey = new HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x4C };
    }

    public void ResetTrayToDefault()
    {
        TrayLeftClickAction = TrayLeftClickAction.NewSnip;
        TrayShowHeader = true;
        TrayCompactMode = false;
        TrayShowNewSnip = true;
        TrayShowScrolling = true;
        TrayShowRecordVideo = true;
        TrayShowRepeatLast = true;
        TrayShowRuler = true;
        TrayShowQrScan = true;
        TrayShowDelay3 = true;
        TrayShowDelay5 = true;
        TrayShowHistory = true;
        TrayShowOpenApp = true;
        TrayShowOpenFolder = true;
        TrayShowRestartAdmin = true;
    }

    public void ResetWindowBoundsToDefault()
    {
        WindowLeft = null;
        WindowTop = null;
        EditorWidth = 1080;
        EditorHeight = 720;
        EditorMaximized = false;
        SettingsWindowLeft = null;
        SettingsWindowTop = null;
        SettingsWindowWidth = null;
        SettingsWindowHeight = null;
    }

    public static string GetDefaultVideosFolder()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(videos))
            return GetDefaultScreenshotsFolder();
        return Path.Combine(videos, "SnipTen");
    }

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
        var copy = (AppSettings)MemberwiseClone();
        copy.EnabledSaveFormats = [.. GetEffectiveSaveFormats()];
        copy.CustomCaptureHotkey = CustomCaptureHotkey?.Clone();
        copy.CustomRepeatHotkey = CustomRepeatHotkey?.Clone();
        copy.CustomRulerHotkey = CustomRulerHotkey?.Clone();
        copy.CustomQrHotkey = CustomQrHotkey?.Clone();
        copy.CustomVideoHotkey = CustomVideoHotkey?.Clone();
        copy.CustomVideoPauseHotkey = CustomVideoPauseHotkey?.Clone();
        copy.CustomScrollingHotkey = CustomScrollingHotkey?.Clone();
        if (LastCaptureRegion != null)
        {
            copy.LastCaptureRegion = new SavedRegion
            {
                X = LastCaptureRegion.X,
                Y = LastCaptureRegion.Y,
                Width = LastCaptureRegion.Width,
                Height = LastCaptureRegion.Height
            };
        }
        return copy;
    }
}
