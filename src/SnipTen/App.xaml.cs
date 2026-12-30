using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Services;
using SnipTen.Views;
using WpfApplication = System.Windows.Application;

namespace SnipTen;

public partial class App : WpfApplication
{
    private const string SingleInstanceMutexName = "Global\\SnipTen_SnippingTool_Win10_Mutex";
    private const string WakeEventName = "Global\\SnipTen_SnippingTool_Win10_Wake";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeListenerCts;

    private SettingsService _settingsService = null!;
    private CaptureHistoryService _historyService = null!;
    private LocalizationService _localization = null!;
    private ThemeService _theme = null!;
    private UpdateService _updateService = null!;
    private TrayIconService _trayIcon = null!;
    private GlobalKeyboardHook _keyboardHook = null!;
    private ElevatedGamePrintScreenFallback? _clipboardFallback;

    // Lazy-initialized so launching --minimized keeps background RAM ultra-low!
    private MainWindow? _mainWindow;
    private ToastNotificationWindow? _activeToast;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private UpdateWindow? _updateWindow;
    private VideoRecordingService? _activeRecorder;
    private RecordingControlBarWindow? _activeRecordingBar;
    private RecordingRegionFrameWindow? _activeRecordingFrame;
    private RecordingInputOverlayWindow? _activeInputOverlay;
    private DispatcherTimer? _recordingAutoStopTimer;
    private bool _isStoppingRecording;
    private readonly List<PinnedImageWindow> _pinnedWindows = [];

    private bool _isCapturing;
    private bool _isExiting;
    private PostCaptureBehavior _lastNonQuickBehavior = PostCaptureBehavior.OpenEditor;
    private CancellationTokenSource? _updateSchedulerCts;
    private DateTime _lastUpdateCheckUtc = DateTime.MinValue;
    private string? _notifiedUpdateTag;
    private UpdateInfo? _pendingDeferredUpdate;
    private int _isCheckingUpdateNow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        SetupExceptionLogging();
        ElevationService.WaitForPreviousProcessIfRequested(e.Args);

        bool earlyPreviewMode = e.Args.Any(a => a.StartsWith("--preview-", StringComparison.OrdinalIgnoreCase));
        if (!earlyPreviewMode)
        {
            bool createdNew = TryAcquireSingleInstanceMutex();
            if (!createdNew)
            {
                // If user explicitly launched SnipTen as Administrator while a non-admin instance was running in tray,
                // cleanly take over instead of silently exiting!
                if (ElevationService.IsRunningAsAdmin && ElevationService.TryReplaceExistingNonAdminInstances())
                {
                    createdNew = TryAcquireSingleInstanceMutex();
                }
            }

            if (!createdNew)
            {
                try
                {
                    using var existingEvent = EventWaitHandle.OpenExisting(WakeEventName);
                    existingEvent.Set();
                }
                catch { }
                Shutdown();
                return;
            }

            try
            {
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
                StartWakeListener();
            }
            catch { }
        }

        _settingsService = new SettingsService();
        _historyService = new CaptureHistoryService();
        _localization = new LocalizationService();
        _theme = new ThemeService();
        _updateService = new UpdateService();

        ApplyMotionSettings();
        if (_settingsService.Current.PostCaptureBehavior != PostCaptureBehavior.QuickMarkup)
            _lastNonQuickBehavior = _settingsService.Current.PostCaptureBehavior;
        _localization.ApplyLanguage(_settingsService.Current.Language);
        _theme.ApplyTheme(_settingsService.Current.Theme);

        _trayIcon = new TrayIconService(Dispatcher, () => _settingsService.Current);
        _trayIcon.UpdateLocalization(_localization);
        _trayIcon.CaptureRequested += delay => _ = BeginCaptureAsync(GetEffectiveInitialCaptureMode(), delay, instantFullscreen: false);
        _trayIcon.ScrollingCaptureRequested += () => _ = BeginCaptureAsync(CaptureMode.Scrolling, 0, instantFullscreen: false, allowPersistMode: false);
        _trayIcon.VideoRecordRequested += () => _ = BeginVideoRecordingFlowAsync();
        _trayIcon.RepeatLastRegionRequested += () => _ = RepeatLastRegionAsync();
        _trayIcon.RulerRequested += () => _ = BeginCaptureAsync(CaptureMode.Ruler, 0, instantFullscreen: false, allowPersistMode: false);
        _trayIcon.QrScanRequested += () => _ = BeginCaptureAsync(CaptureMode.Rectangle, 0, instantFullscreen: false, directQrMode: true, allowPersistMode: false);
        _trayIcon.HistoryRequested += ShowHistoryWindow;
        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        bool startSnip = e.Args.Any(a => a.Equals("--snip", StringComparison.OrdinalIgnoreCase));
        bool previewSettings = e.Args.Any(a => a.Equals("--preview-settings", StringComparison.OrdinalIgnoreCase));
        bool previewToast = e.Args.Any(a => a.Equals("--preview-toast", StringComparison.OrdinalIgnoreCase));
        bool previewTray = e.Args.Any(a => a.Equals("--preview-tray", StringComparison.OrdinalIgnoreCase));
        bool previewTrayRec = e.Args.Any(a => a.Equals("--preview-tray-rec", StringComparison.OrdinalIgnoreCase));
        bool previewHistory = e.Args.Any(a => a.Equals("--preview-history", StringComparison.OrdinalIgnoreCase));
        bool previewTrim = e.Args.Any(a => a.Equals("--preview-trim", StringComparison.OrdinalIgnoreCase));
        bool previewKeyPos = e.Args.Any(a => a.Equals("--preview-keypos", StringComparison.OrdinalIgnoreCase));
        bool previewOcr = e.Args.Any(a => a.Equals("--preview-ocr", StringComparison.OrdinalIgnoreCase));
        bool previewBeautify = e.Args.Any(a => a.Equals("--preview-beautify", StringComparison.OrdinalIgnoreCase));
        bool previewQr = e.Args.Any(a => a.Equals("--preview-qr", StringComparison.OrdinalIgnoreCase));
        bool previewUpdate = e.Args.Any(a => a.Equals("--preview-update", StringComparison.OrdinalIgnoreCase));
        string? previewTab = e.Args
            .FirstOrDefault(a => a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase))?
            .Substring(6);
        bool isPreviewMode = previewSettings || previewToast || previewTray || previewTrayRec || previewHistory || previewTrim || previewKeyPos || previewOcr || previewBeautify || previewQr || previewUpdate;

        // Clean up any legacy SnipTenAutoStart elevated scheduled task from v1.0.4/v1.0.5
        if (!isPreviewMode)
        {
            Task.Run(ElevationService.RemoveLegacyElevatedAutostartTask);
        }

        _trayIcon.OpenMainWindowRequested += BringMainWindowToFront;
        _trayIcon.OpenScreenshotsFolderRequested += OpenScreenshotsFolder;
        _trayIcon.OpenSettingsRequested += ShowSettingsWindow;
        _trayIcon.RestartAsAdminRequested += RestartAsAdminInteractive;
        _trayIcon.ExitRequested += ExitApplication;

        _localization.LanguageChanged += () => _trayIcon.UpdateLocalization(_localization);

        _keyboardHook = new GlobalKeyboardHook(Dispatcher);
        _keyboardHook.ApplySettings(_settingsService.Current);
        _keyboardHook.HotkeyTriggered += () =>
        {
            _ = BeginCaptureAsync(GetEffectiveInitialCaptureMode(), delaySeconds: 0, instantFullscreen: false);
        };
        _keyboardHook.RepeatRegionTriggered += () => _ = RepeatLastRegionAsync();
        _keyboardHook.RulerTriggered += () => _ = BeginCaptureAsync(CaptureMode.Ruler, delaySeconds: 0, instantFullscreen: false, allowPersistMode: false);
        _keyboardHook.QrScanTriggered += () => _ = BeginCaptureAsync(CaptureMode.Rectangle, delaySeconds: 0, instantFullscreen: false, directQrMode: true, allowPersistMode: false);
        _keyboardHook.VideoRecordTriggered += () => _ = BeginVideoRecordingFlowAsync();
        _keyboardHook.VideoPauseResumeTriggered += ToggleActiveRecordingPauseResume;
        _keyboardHook.ScrollingCaptureTriggered += () => _ = BeginCaptureAsync(CaptureMode.Scrolling, delaySeconds: 0, instantFullscreen: false, allowPersistMode: false);
        _keyboardHook.Install();

        // Fallback for non-elevated mode: if an elevated game blocks WH_KEYBOARD_LL on PrintScreen and Windows copies
        // the raw fullscreen frame to clipboard, SnipTen still auto-saves it and shows a toast.
        _clipboardFallback = new ElevatedGamePrintScreenFallback(
            Dispatcher,
            () => !_isCapturing && !_isExiting && _settingsService.Current.CaptureOnPrintScreen);
        _clipboardFallback.ElevatedGamePrintScreenCaptured += OnElevatedGamePrintScreenCaptured;
        _clipboardFallback.Start();

        Task.Run(DragOutService.CleanupOldDragFiles);

        string? imageFileArg = e.Args.FirstOrDefault(a =>
            !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a));

        if (previewSettings)
        {
            ShowSettingsWindow(previewTab);
        }
        else if (previewToast)
        {
            var snap = ScreenCaptureService.CaptureVirtualScreen();
            ShowToastNotification(new CaptureResult
            {
                Image = snap.FullScreenBitmap,
                Mode = CaptureMode.Fullscreen,
                CopiedToClipboard = true,
                AutoSavedPath = "Снимок экрана.png"
            });
        }
        else if (previewTray || previewTrayRec)
        {
            ActiveRecordingSessionView? mockRec = previewTrayRec
                ? new ActiveRecordingSessionView(
                    GetElapsed: () => TimeSpan.FromSeconds(74),
                    IsPaused: () => false,
                    FormatBadge: "MP4 • 60",
                    TogglePauseResume: () => { },
                    StopAndSave: () => { },
                    Cancel: () => { })
                : null;
            var menu = new TrayMenuWindow(
                _ => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                () => { },
                ExitApplication,
                mockRec,
                _settingsService.Current);
            menu.Show();
        }
        else if (previewHistory)
        {
            ShowHistoryWindow();
        }
        else if (previewTrim && !string.IsNullOrEmpty(imageFileArg))
        {
            OpenVideoTrimWindow(imageFileArg);
        }
        else if (previewKeyPos)
        {
            var picker = new KeystrokePositionPickerWindow(
                ScreenCaptureService.GetPrimaryMonitorPhysicalRect(),
                _settingsService.Current.VideoKeystrokeCustomX,
                _settingsService.Current.VideoKeystrokeCustomY,
                _localization);
            picker.Show();
        }
        else if (previewOcr && !string.IsNullOrEmpty(imageFileArg))
        {
            OpenOcrWindow(LoadBitmapForPreview(imageFileArg));
        }
        else if (previewBeautify && !string.IsNullOrEmpty(imageFileArg))
        {
            OpenBeautifyWindow(LoadBitmapForPreview(imageFileArg), _ => { });
        }
        else if (previewQr && !string.IsNullOrEmpty(imageFileArg))
        {
            OpenQrWindow(LoadBitmapForPreview(imageFileArg));
        }
        else if (previewUpdate)
        {
            var sampleInfo = new UpdateInfo
            {
                Version = new Version(UpdateService.CurrentVersion.Major, UpdateService.CurrentVersion.Minor, UpdateService.CurrentVersion.Build + 1),
                TagName = $"v{UpdateService.CurrentVersion.Major}.{UpdateService.CurrentVersion.Minor}.{UpdateService.CurrentVersion.Build + 1}",
                ReleasePageUrl = UpdateService.RepoUrl,
                AssetFileName = "SnipTenSetup.exe",
                AssetSizeBytes = 7_800_000,
                ReleaseNotes =
                    "- Новый нативный движок NVENC без лишней нагрузки на GPU: запись видео в играх стала в 3–4 раза компактнее при сохранении чёткой картинки.\n" +
                    "- Добавлено аппаратное кэширование обновлений и параллельная загрузка метаданных: проверка новых версий выполняется почти мгновенно при старте.\n" +
                    "- Улучшена плавность 60 FPS и точность цвета в записи видео: устранены микрозадержки захвата и подёргивания кадров в динамичных сценах.\n" +
                    "- Обновлён интерфейс окна обновления: список изменений разбит по понятным категориям с выделением заголовков.\n" +
                    "- Исправлено зависание выпадающих списков при прокрутке страницы в Параметрах и установщике."
            };
            ShowUpdateWindow(sampleInfo, fromBackground: false);
        }
        else if (!string.IsNullOrEmpty(imageFileArg))
        {
            var mw = GetOrCreateMainWindow();
            mw.Show();
            mw.LoadImageFromFile(imageFileArg);
        }
        else if (startSnip)
        {
            _ = BeginCaptureAsync(GetEffectiveInitialCaptureMode(), 0, instantFullscreen: false);
        }
        else if (startMinimized)
        {
            // Trim initial startup Working Set aggressively when starting silently in tray
            MemoryOptimizer.TrimMemoryDelayed(1000, aggressive: true);
        }
        else
        {
            GetOrCreateMainWindow().Show();
        }

        if (!isPreviewMode)
        {
            if (_settingsService.Current.AutoCheckUpdates)
                StartBackgroundUpdateScheduler(immediateStartupCheck: true);
            StartStartupAutoCleanupIfEnabled();
        }
    }

    private void StartStartupAutoCleanupIfEnabled()
    {
        var s = _settingsService.Current;
        if (!s.AutoCleanupEnabled) return;
        string shotFolder = s.AutoSaveFolder;
        string vidFolder = s.VideoSaveFolder;
        int days = s.AutoCleanupDays;
        bool recycle = s.AutoCleanupUseRecycleBin;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(6000);
                if (_isExiting) return;
                FileOrganizationService.CleanupOldMediaFiles([shotFolder, vidFolder], days, recycle);
            }
            catch { }
        });
    }

    private bool ShouldSuppressToastNotification()
    {
        var s = _settingsService.Current;
        if (s.ToastDurationSeconds <= 0) return true;
        if (s.GameDndMode && NativeMethods.IsForegroundFullscreenApp()) return true;
        return false;
    }

    private BitmapSource ApplyAutoWatermarkIfEnabled(BitmapSource image)
    {
        var s = _settingsService.Current;
        if (!s.WatermarkAutoApply || !WatermarkService.HasContent(s))
            return image;
        return WatermarkService.ApplyWatermark(image, s);
    }

    private bool TryAcquireSingleInstanceMutex()
    {
        try
        {
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }
            return createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            // Mutex already owned by an elevated SnipTen instance
            _singleInstanceMutex = null;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private MainWindow GetOrCreateMainWindow()
    {
        if (_mainWindow != null) return _mainWindow;

        _mainWindow = new MainWindow(_settingsService, _localization, _theme);
        _mainWindow.NewCaptureRequested += (mode, delay, instantFull) => _ = BeginCaptureAsync(mode, delay, instantFull);
        _mainWindow.VideoRecordRequested += () => _ = BeginVideoRecordingFlowAsync();
        _mainWindow.RepeatLastRegionRequested += () => _ = RepeatLastRegionAsync();
        _mainWindow.PinFloatingImageRequested += PinFloatingImage;
        _mainWindow.OcrImageRequested += OpenOcrWindow;
        _mainWindow.QrScanImageRequested += OpenQrWindow;
        _mainWindow.BeautifyExportRequested += OpenBeautifyWindow;
        _mainWindow.CompressImageRequested += OpenCompressImageWindow;
        _mainWindow.HistoryRequested += ShowHistoryWindow;
        _mainWindow.OpenSettingsRequested += ShowSettingsWindow;
        _mainWindow.OpenScreenshotsFolderRequested += OpenScreenshotsFolder;
        _mainWindow.Closed += (_, _) =>
        {
            if (!_isExiting && (_mainWindow.AllowTrueClose || !_settingsService.Current.MinimizeToTrayOnClose))
                ExitApplication();
        };
        MainWindow = _mainWindow;
        return _mainWindow;
    }

    private void ApplyMotionSettings()
    {
        UiMotionSettings.SmoothScrollingEnabled = _settingsService.Current.SmoothScrolling;
        UiMotionSettings.AnimationsEnabled = _settingsService.Current.EnableAnimations;
    }

    private void StartWakeListener()
    {
        _wakeListenerCts = new CancellationTokenSource();
        var token = _wakeListenerCts.Token;
        var wakeHandle = _wakeEvent;
        if (wakeHandle == null) return;

        Task.Run(() =>
        {
            try
            {
                var handles = new WaitHandle[] { wakeHandle, token.WaitHandle };
                while (!token.IsCancellationRequested && !_isExiting)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 0 && !_isExiting)
                    {
                        Dispatcher.BeginInvoke(BringMainWindowToFront);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (ObjectDisposedException) { }
            catch { }
        }, token);
    }

    private async Task RepeatLastRegionAsync()
    {
        var saved = _settingsService.Current.LastCaptureRegion;
        if (saved == null || !saved.IsValid)
        {
            await BeginCaptureAsync(GetEffectiveInitialCaptureMode(), delaySeconds: 0, instantFullscreen: false);
            return;
        }

        if (_isCapturing || _isExiting) return;
        _isCapturing = true;
        _keyboardHook.IsSuppressed = true;

        bool wasMainVisible = _mainWindow?.IsVisible == true;
        WindowState prevState = _mainWindow?.WindowState ?? WindowState.Normal;
        IntPtr prevForeground = NativeMethods.GetForegroundWindow();

        try
        {
            if (_activeToast != null)
            {
                try { _activeToast.Close(); } catch { }
                _activeToast = null;
            }

            if (wasMainVisible && _settingsService.Current.HideWindowDuringCapture)
            {
                _mainWindow?.Hide();
                await Task.Delay(45);
            }

            var snapshot = ScreenCaptureService.CaptureVirtualScreen(
                enumerateWindowsImmediately: false,
                includeCursor: _settingsService.Current.IncludeCursorInScreenshots);
            int x = Math.Clamp(saved.X, 0, Math.Max(0, snapshot.VirtualWidth - 8));
            int y = Math.Clamp(saved.Y, 0, Math.Max(0, snapshot.VirtualHeight - 8));
            int w = Math.Clamp(saved.Width, 8, snapshot.VirtualWidth - x);
            int h = Math.Clamp(saved.Height, 8, snapshot.VirtualHeight - y);

            var cropped = ApplyAutoWatermarkIfEnabled(
                ScreenCaptureService.CropBitmap(snapshot.FullScreenBitmap, new Int32Rect(x, y, w, h)));
            ShutterSoundService.PlayIfEnabled(_settingsService.Current);

            var result = new CaptureResult
            {
                Image = cropped,
                Mode = CaptureMode.Rectangle,
                Timestamp = DateTime.Now
            };

            if (_settingsService.Current.AutoCopyToClipboard)
                result.CopiedToClipboard = ImageExportService.CopyToClipboard(cropped);

            if (_settingsService.Current.AutoSaveScreenshots)
            {
                result.AutoSavedPaths = ImageExportService.AutoSaveAll(cropped, _settingsService.Current, snapshot.ForegroundAppName, CaptureMode.Rectangle);
                if (!string.IsNullOrEmpty(result.AutoSavedPath))
                    _historyService.RecordImage(result.AutoSavedPath, cropped.PixelWidth, cropped.PixelHeight);
            }

            if (_settingsService.Current.PostCaptureBehavior == PostCaptureBehavior.OpenEditor)
                OpenResultInEditor(result);
            else
                ShowToastNotification(result);
        }
        catch (Exception ex)
        {
            LogError("RepeatLastRegion failed", ex);
            RestoreMainWindowIfNeeded(wasMainVisible, prevState);
        }
        finally
        {
            _keyboardHook.IsSuppressed = false;
            _isCapturing = false;
            MemoryOptimizer.TrimMemoryDelayed(500, aggressive: true);
        }
    }

    private CaptureMode GetEffectiveInitialCaptureMode()
    {
        var s = _settingsService.Current;
        if (!s.RememberCaptureMode) return CaptureMode.Rectangle;
        return s.LastCaptureMode == CaptureMode.Ruler ? CaptureMode.Rectangle : s.LastCaptureMode;
    }

    private async Task BeginCaptureAsync(CaptureMode initialMode, int delaySeconds, bool instantFullscreen, bool directQrMode = false, bool allowPersistMode = true)
    {
        if (_isCapturing || _isExiting) return;
        _isCapturing = true;
        _keyboardHook.IsSuppressed = true;

        bool wasMainVisible = _mainWindow?.IsVisible == true;
        WindowState prevState = _mainWindow?.WindowState ?? WindowState.Normal;
        IntPtr prevForeground = NativeMethods.GetForegroundWindow();

        try
        {
            if (_activeToast != null)
            {
                try { _activeToast.Close(); } catch { }
                _activeToast = null;
            }

            if (wasMainVisible && _settingsService.Current.HideWindowDuringCapture)
            {
                _mainWindow?.Hide();
                if (delaySeconds == 0)
                    await Task.Delay(45);
            }

            if (delaySeconds > 0)
            {
                var countdown = new DelayCountdownWindow(delaySeconds, _localization);
                bool? completed = countdown.ShowDialog();
                if (completed != true || countdown.WasCancelled)
                {
                    RestoreMainWindowIfNeeded(wasMainVisible, prevState);
                    return;
                }
            }

            var snapshot = ScreenCaptureService.CaptureVirtualScreen(
                enumerateWindowsImmediately: initialMode == CaptureMode.Window,
                includeCursor: _settingsService.Current.IncludeCursorInScreenshots);

            BitmapSource? capturedBitmap = null;
            List<AnnotationItem>? inlineAnnotations = null;
            CaptureMode usedMode = initialMode;
            CaptureOverlayOutcome outcome = CaptureOverlayOutcome.StandardCapture;
            Int32Rect videoPhysicalRect = Int32Rect.Empty;
            Int32Rect scrollingPhysicalRect = Int32Rect.Empty;

            bool useQuickMarkup = _settingsService.Current.RememberCaptureMode
                && _settingsService.Current.RememberQuickMarkupOnOverlay;

            if (instantFullscreen && initialMode == CaptureMode.Fullscreen && !directQrMode)
            {
                capturedBitmap = snapshot.FullScreenBitmap;
            }
            else
            {
                var overlay = new CaptureOverlayWindow(snapshot, _settingsService.Current, initialMode, useQuickMarkup, _localization, directQrMode);
                overlay.ModeOrQuickMarkupChanged += (newMode, quickMarkup) =>
                {
                    if (!_settingsService.Current.RememberCaptureMode) return;
                    if (allowPersistMode && !directQrMode && newMode != CaptureMode.Ruler)
                        _settingsService.Current.LastCaptureMode = newMode;
                    _settingsService.Current.RememberQuickMarkupOnOverlay = quickMarkup;
                    _settingsService.Save();
                    _mainWindow?.RefreshAfterSettingsChange();
                };

                bool? ok = overlay.ShowDialog();
                _settingsService.Save();

                if (ok == true)
                {
                    outcome = overlay.Outcome;
                    videoPhysicalRect = overlay.VideoPhysicalRect;
                    scrollingPhysicalRect = overlay.ScrollingPhysicalRect;
                    if (overlay.CapturedImage != null)
                    {
                        capturedBitmap = overlay.CapturedImage;
                        inlineAnnotations = overlay.InlineAnnotations;
                        usedMode = overlay.UsedCaptureMode;
                        if (_settingsService.Current.RememberCaptureMode && allowPersistMode && !directQrMode && usedMode != CaptureMode.Ruler)
                            _settingsService.Current.LastCaptureMode = usedMode;
                        if (overlay.CapturedRegion != null && overlay.CapturedRegion.IsValid)
                            _settingsService.Current.LastCaptureRegion = overlay.CapturedRegion;
                        _settingsService.Save();
                        _mainWindow?.RefreshAfterSettingsChange();
                    }
                    else if (outcome == CaptureOverlayOutcome.StartScrollingCapture &&
                             _settingsService.Current.RememberCaptureMode && allowPersistMode && !directQrMode)
                    {
                        _settingsService.Current.LastCaptureMode = CaptureMode.Scrolling;
                        _settingsService.Save();
                        _mainWindow?.RefreshAfterSettingsChange();
                    }
                }
            }

            if (outcome == CaptureOverlayOutcome.StartScrollingCapture &&
                scrollingPhysicalRect.Width >= 64 && scrollingPhysicalRect.Height >= 64)
            {
                capturedBitmap = await RunScrollingCaptureAsync(scrollingPhysicalRect);
                usedMode = CaptureMode.Scrolling;
                outcome = capturedBitmap != null ? CaptureOverlayOutcome.StandardCapture : CaptureOverlayOutcome.Cancelled;
            }

            if (outcome == CaptureOverlayOutcome.InstallVideoAddon)
            {
                _keyboardHook.IsSuppressed = false;
                _isCapturing = false;
                _ = BeginVideoRecordingFlowAsync();
                return;
            }

            if (outcome == CaptureOverlayOutcome.StartVideoRecording && videoPhysicalRect.Width >= 32 && videoPhysicalRect.Height >= 32)
            {
                _keyboardHook.IsSuppressed = false;
                _isCapturing = false;
                StartVideoRecordingInRegion(videoPhysicalRect);
                return;
            }

            if (capturedBitmap == null || outcome == CaptureOverlayOutcome.Cancelled)
            {
                RestoreMainWindowIfNeeded(wasMainVisible, prevState);
                if (!wasMainVisible)
                    NativeMethods.TryRestoreForegroundWindow(prevForeground);
                return;
            }

            ShutterSoundService.PlayIfEnabled(_settingsService.Current);
            if (outcome is not (CaptureOverlayOutcome.QuickOcr or CaptureOverlayOutcome.QuickQr))
                capturedBitmap = ApplyAutoWatermarkIfEnabled(capturedBitmap);

            if (outcome == CaptureOverlayOutcome.QuickPin)
            {
                if (_settingsService.Current.AutoCopyToClipboard)
                    ImageExportService.CopyToClipboard(capturedBitmap);
                if (_settingsService.Current.AutoSaveScreenshots)
                    ImageExportService.AutoSave(capturedBitmap, _settingsService.Current, snapshot.ForegroundAppName, usedMode);
                PinFloatingImage(capturedBitmap);
                return;
            }

            if (outcome == CaptureOverlayOutcome.QuickOcr)
            {
                if (_settingsService.Current.AutoCopyToClipboard)
                    ImageExportService.CopyToClipboard(capturedBitmap);
                OpenOcrWindow(capturedBitmap);
                return;
            }

            if (outcome == CaptureOverlayOutcome.QuickQr)
            {
                OpenQrWindow(capturedBitmap);
                return;
            }

            if (outcome == CaptureOverlayOutcome.QuickSaveAs)
            {
                HandleQuickSaveAs(capturedBitmap);
                return;
            }

            if (outcome == CaptureOverlayOutcome.QuickCopy)
            {
                bool copied = ImageExportService.CopyToClipboard(capturedBitmap);
                var autoSavedPaths = _settingsService.Current.AutoSaveScreenshots
                    ? ImageExportService.AutoSaveAll(capturedBitmap, _settingsService.Current, snapshot.ForegroundAppName, usedMode)
                    : [];
                if (autoSavedPaths.Count > 0)
                    _historyService.RecordImage(autoSavedPaths[0], capturedBitmap.PixelWidth, capturedBitmap.PixelHeight);

                ShowToastNotification(new CaptureResult
                {
                    Image = capturedBitmap,
                    Mode = usedMode,
                    Timestamp = DateTime.Now,
                    CopiedToClipboard = copied,
                    AutoSavedPaths = autoSavedPaths
                });
                if (!wasMainVisible)
                    NativeMethods.TryRestoreForegroundWindow(prevForeground);
                return;
            }

            BitmapSource clipboardSource = (outcome == CaptureOverlayOutcome.QuickOpenEditor && inlineAnnotations?.Count > 0)
                ? ImageExportService.RenderComposite(capturedBitmap, inlineAnnotations)
                : capturedBitmap;

            var result = new CaptureResult
            {
                Image = capturedBitmap,
                Mode = usedMode,
                Timestamp = DateTime.Now,
                InitialAnnotations = outcome == CaptureOverlayOutcome.QuickOpenEditor ? inlineAnnotations : null
            };

            if (_settingsService.Current.AutoCopyToClipboard)
                result.CopiedToClipboard = ImageExportService.CopyToClipboard(clipboardSource);

            if (_settingsService.Current.AutoSaveScreenshots)
            {
                result.AutoSavedPaths = ImageExportService.AutoSaveAll(clipboardSource, _settingsService.Current, snapshot.ForegroundAppName, usedMode);
                if (!string.IsNullOrEmpty(result.AutoSavedPath))
                    _historyService.RecordImage(result.AutoSavedPath, clipboardSource.PixelWidth, clipboardSource.PixelHeight);
            }

            if (outcome == CaptureOverlayOutcome.QuickOpenEditor ||
                _settingsService.Current.PostCaptureBehavior == PostCaptureBehavior.OpenEditor)
            {
                OpenResultInEditor(result);
            }
            else
            {
                ShowToastNotification(result);
                if (!wasMainVisible)
                    NativeMethods.TryRestoreForegroundWindow(prevForeground);
            }
        }
        catch (Exception ex)
        {
            LogError("Capture failed", ex);
            RestoreMainWindowIfNeeded(wasMainVisible, prevState);
        }
        finally
        {
            _keyboardHook.IsSuppressed = false;
            _isCapturing = false;
            MemoryOptimizer.TrimMemoryDelayed(500, aggressive: true);
        }
    }

    private async Task<BitmapSource?> RunScrollingCaptureAsync(Int32Rect physRect)
    {
        var s = _settingsService.Current;
        int wheelDelta = -120 * Math.Clamp(s.ScrollStepNotches, 1, 12);
        int delayMs = Math.Clamp(s.ScrollStepDelayMs, 100, 1500);
        int maxFrames = Math.Clamp(s.ScrollMaxFrames, 5, 120);
        int maxHeight = Math.Clamp(s.ScrollMaxHeightPx, 4000, 45000);
        bool autoStop = s.ScrollAutoStopAtEnd;
        bool skipSticky = s.ScrollSkipStickyHeaders;
        int delaySlices = Math.Max(2, (int)Math.Ceiling(delayMs / 50.0));

        bool stopRequested = false;
        var frames = new List<BitmapSource>();
        var hud = new ScrollingCaptureHudWindow(physRect, () => stopRequested = true);
        hud.Show();

        try
        {
            await Task.Delay(140);
            int centerX = physRect.X + physRect.Width / 2;
            int centerY = physRect.Y + physRect.Height / 2;
            NativeMethods.SetCursorPos(centerX, centerY);

            var first = ScreenCaptureService.CapturePhysicalRectBitmap(physRect, includeCursor: false);
            frames.Add(first);
            int estimatedHeight = first.PixelHeight;
            hud.UpdateProgress(frames.Count, first.PixelWidth, estimatedHeight);

            byte[] prevPixels = new byte[first.PixelWidth * 4 * first.PixelHeight];
            first.CopyPixels(prevPixels, first.PixelWidth * 4, 0);

            int identicalStreak = 0;

            for (int step = 1; step < maxFrames; step++)
            {
                if (stopRequested || _isExiting || NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE))
                    break;

                NativeMethods.SetCursorPos(centerX, centerY);
                NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_WHEEL, 0, 0, wheelDelta, UIntPtr.Zero);

                // Wait for smooth scrolling / web rendering to settle while polling Esc
                for (int w = 0; w < delaySlices; w++)
                {
                    if (stopRequested || _isExiting || NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE))
                        break;
                    await Task.Delay(50);
                }
                if (stopRequested || _isExiting || NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE))
                    break;

                var next = ScreenCaptureService.CapturePhysicalRectBitmap(physRect, includeCursor: false);
                byte[] nextPixels = new byte[next.PixelWidth * 4 * next.PixelHeight];
                next.CopyPixels(nextPixels, next.PixelWidth * 4, 0);

                var analysis = ScrollingCaptureService.AnalyzeConsecutiveFrames(
                    prevPixels, nextPixels, next.PixelWidth, next.PixelHeight, skipStickyBars: skipSticky);
                if (analysis.IsIdenticalFrame)
                {
                    identicalStreak++;
                    if (autoStop && identicalStreak >= 2)
                        break;
                    continue;
                }

                identicalStreak = 0;
                frames.Add(next);
                prevPixels = nextPixels;
                estimatedHeight += analysis.Matched && analysis.NewRowsToAppend > 0
                    ? analysis.NewRowsToAppend
                    : (next.PixelHeight - analysis.StickyHeaderRows);
                hud.UpdateProgress(frames.Count, next.PixelWidth, Math.Min(estimatedHeight, maxHeight));

                if (estimatedHeight >= maxHeight)
                    break;
            }

            return frames.Count > 0 ? ScrollingCaptureService.StitchFrames(frames, maxHeight, skipSticky) : null;
        }
        catch (Exception ex)
        {
            LogError("ScrollingCapture failed", ex);
            return frames.Count > 0 ? ScrollingCaptureService.StitchFrames(frames, maxHeight, skipSticky) : null;
        }
        finally
        {
            try { hud.Close(); } catch { }
        }
    }

    private async Task BeginVideoRecordingFlowAsync()
    {
        if (_isExiting) return;

        // Pressing the video hotkey while already recording stops & saves cleanly!
        if (_activeRecorder != null)
        {
            _ = StopAndSaveActiveRecordingAsync();
            return;
        }

        if (_isCapturing) return;

        // Prompt 1-click SHA-256 verified addon download if not installed or tampered
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out _))
        {
            var addonWin = new VideoAddonWindow(_localization, _theme);
            if (_mainWindow?.IsVisible == true)
                addonWin.Owner = _mainWindow;
            bool? installed = addonWin.ShowDialog();
            if (installed != true || !addonWin.InstalledSuccessfully)
                return;
        }

        _isCapturing = true;
        _keyboardHook.IsSuppressed = true;
        bool wasMainVisible = _mainWindow?.IsVisible == true;
        WindowState prevState = _mainWindow?.WindowState ?? WindowState.Normal;

        try
        {
            if (_activeToast != null)
            {
                try { _activeToast.Close(); } catch { }
                _activeToast = null;
            }

            if (wasMainVisible && _settingsService.Current.HideWindowDuringCapture)
            {
                _mainWindow?.Hide();
                await Task.Delay(45);
            }

            var s = _settingsService.Current;
            Int32Rect targetRect = Int32Rect.Empty;

            if (s.VideoCaptureMode == VideoCaptureMode.SelectRegion)
            {
                var snapshot = ScreenCaptureService.CaptureVirtualScreen(enumerateWindowsImmediately: false);
                var overlay = new CaptureOverlayWindow(
                    snapshot, s, CaptureMode.Rectangle,
                    quickMarkupEnabled: false, _localization, directQrMode: false, videoSelectMode: true);

                bool? ok = overlay.ShowDialog();
                if (ok == true && overlay.Outcome == CaptureOverlayOutcome.StartVideoRecording &&
                    overlay.VideoPhysicalRect.Width >= 32 && overlay.VideoPhysicalRect.Height >= 32)
                {
                    targetRect = overlay.VideoPhysicalRect;
                }
            }
            else if (s.VideoCaptureMode == VideoCaptureMode.Window)
            {
                if (WindowEnumerator.TryFindWindowPhysicalRect(
                        s.VideoTargetWindowProcess,
                        s.VideoTargetWindowTitle,
                        out var winRect,
                        excludeTitleBar: s.VideoExcludeWindowTitleBar))
                {
                    targetRect = winRect;
                }
                else
                {
                    // Either "Pick window by clicking" is selected, or the configured window isn't open — let user click it!
                    var snapshot = ScreenCaptureService.CaptureVirtualScreen(enumerateWindowsImmediately: true);
                    var overlay = new CaptureOverlayWindow(
                        snapshot, s, CaptureMode.Window,
                        quickMarkupEnabled: false, _localization, directQrMode: false, videoSelectMode: true);

                    bool? ok = overlay.ShowDialog();
                    if (ok == true && overlay.Outcome == CaptureOverlayOutcome.StartVideoRecording &&
                        overlay.VideoPhysicalRect.Width >= 32 && overlay.VideoPhysicalRect.Height >= 32)
                    {
                        targetRect = overlay.VideoPhysicalRect;
                    }
                }
            }
            else
            {
                // OBS-style Display Capture (Primary, specific monitor, or All Monitors)
                targetRect = ScreenCaptureService.ResolveDisplayPhysicalRect(s.VideoTargetDisplay);
            }

            if (targetRect.Width >= 32 && targetRect.Height >= 32)
            {
                if (s.VideoStartDelaySeconds > 0)
                {
                    var countdown = new DelayCountdownWindow(s.VideoStartDelaySeconds, _localization);
                    bool? completed = countdown.ShowDialog();
                    if (completed != true || countdown.WasCancelled)
                    {
                        RestoreMainWindowIfNeeded(wasMainVisible, prevState);
                        return;
                    }
                }

                _keyboardHook.IsSuppressed = false;
                _isCapturing = false;
                StartVideoRecordingInRegion(targetRect);
                return;
            }

            RestoreMainWindowIfNeeded(wasMainVisible, prevState);
        }
        catch (Exception ex)
        {
            LogError("Video region selection failed", ex);
            RestoreMainWindowIfNeeded(wasMainVisible, prevState);
        }
        finally
        {
            _keyboardHook.IsSuppressed = false;
            _isCapturing = false;
        }
    }

    private void StartVideoRecordingInRegion(Int32Rect physRect)
    {
        if (_isExiting || _activeRecorder != null || _isStoppingRecording) return;

        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
        {
            System.Windows.MessageBox.Show(
                _localization["VideoAddonIntegrityError"],
                _localization["AppTitle"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var s = _settingsService.Current;
        string prefix = _localization.CurrentLanguage == "en" ? "Recording" : "Видео";
        string videoFolder = string.IsNullOrWhiteSpace(s.VideoSaveFolder)
            ? AppSettings.GetDefaultVideosFolder()
            : s.VideoSaveFolder;
        var opts = new VideoRecordingOptions(
            PhysicalLeft: physRect.X,
            PhysicalTop: physRect.Y,
            PhysicalWidth: physRect.Width,
            PhysicalHeight: physRect.Height,
            Format: s.VideoFormat,
            Fps: s.VideoFps,
            RecordSystemAudio: s.VideoRecordSystemAudio,
            RecordMicrophone: s.VideoRecordMicrophone,
            DrawMouseCursor: s.VideoDrawCursor,
            OutputFolder: videoFolder,
            FilePrefix: prefix,
            Quality: s.VideoQuality,
            Preset: s.VideoEncoderPreset,
            AudioBitrateKbps: s.VideoAudioBitrateKbps,
            ShowRecordingFrame: s.VideoShowRecordingFrame,
            Backend: s.VideoCaptureBackend,
            MicrophoneDeviceId: string.IsNullOrWhiteSpace(s.VideoMicrophoneDeviceId) ? null : s.VideoMicrophoneDeviceId,
            KeystrokePosition: s.VideoKeystrokePosition,
            KeystrokeCustomX: s.VideoKeystrokeCustomX,
            KeystrokeCustomY: s.VideoKeystrokeCustomY,
            FileNameTemplate: s.FileNameTemplate,
            OrganizeByYearMonth: s.OrganizeByYearMonth,
            ForegroundAppName: NativeMethods.GetForegroundProcessFriendlyName(),
            HardwareEncoder: s.VideoHardwareEncoder,
            SystemAudioVolumePercent: s.VideoSystemAudioVolumePercent,
            MicrophoneVolumePercent: s.VideoMicrophoneVolumePercent,
            RateControlMode: s.VideoRateControlMode,
            CustomQp: s.VideoCustomQp,
            CustomBitrateMbps: s.VideoCustomBitrateMbps,
            ChromaFormat: s.VideoChromaFormat,
            ColorRange: s.VideoColorRange,
            KeyframeIntervalSeconds: s.VideoKeyframeIntervalSeconds);

        var recorder = new VideoRecordingService(opts, ffmpegPath);
        if (!recorder.Start(out string? err))
        {
            recorder.Dispose();
            System.Windows.MessageBox.Show(
                $"{_localization["VideoStartError"]}\n{err}",
                _localization["AppTitle"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _activeRecorder = recorder;

        if (s.VideoShowRecordingFrame && ShouldShowRecordingFrameForRegion(opts))
        {
            _activeRecordingFrame = new RecordingRegionFrameWindow(
                opts.PhysicalLeft, opts.PhysicalTop, opts.PhysicalWidth, opts.PhysicalHeight);
            _activeRecordingFrame.Show();
        }

        if (s.VideoHighlightClicks)
        {
            _activeInputOverlay = new RecordingInputOverlayWindow(
                opts.PhysicalLeft, opts.PhysicalTop, opts.PhysicalWidth, opts.PhysicalHeight,
                highlightClicks: true, showKeystrokes: false, keyboardHook: null);
            _activeInputOverlay.Show();
        }

        // Keystrokes are captured silently into the video timeline and burned in via FFmpeg libass on save,
        // so nothing pops up on screen to distract the user while recording!
        _keyboardHook.KeystrokeMonitor = s.VideoShowKeystrokes
            ? OnRecordingKeystroke
            : null;

        string fmtBadge = opts.Format == VideoOutputFormat.Gif
            ? $"GIF • {Math.Clamp(opts.Fps, 10, 20)}"
            : $"{opts.Format.ToString().ToUpperInvariant()} • {opts.Fps}";

        if (s.VideoShowStartToast && !ShouldSuppressToastNotification())
        {
            try { _activeToast?.Close(); } catch { }
            string stopHintKey = s.CustomVideoHotkey?.FormatDisplay(_localization["HotkeyNone"]) ?? "Ctrl + Shift + V";
            string sub = string.Format(_localization["VideoStartedToastSubtitle"], stopHintKey);
            string meta = $"{fmtBadge} • {opts.PhysicalWidth} × {opts.PhysicalHeight}";
            _activeToast = ToastNotificationWindow.CreateRecordingStartedToast(
                _localization["VideoStartedToastTitle"],
                sub,
                meta,
                _localization,
                durationSeconds: Math.Clamp(s.ToastDurationSeconds, 1, 10));
            _activeToast.Closed += (_, _) => _activeToast = null;
            _activeToast.Show();
        }

        var sessionView = new ActiveRecordingSessionView(
            GetElapsed: () => _activeRecorder?.Elapsed ?? TimeSpan.Zero,
            IsPaused: () => _activeRecorder?.IsPaused == true,
            FormatBadge: fmtBadge,
            TogglePauseResume: ToggleActiveRecordingPauseResume,
            StopAndSave: () => _ = StopAndSaveActiveRecordingAsync(),
            Cancel: CancelActiveRecording);

        // Update tray icon with red REC indicator & live tray menu controls!
        _trayIcon.SetActiveRecording(sessionView);

        // Optional Auto-Stop recording safety timer (0 = disabled)
        _recordingAutoStopTimer?.Stop();
        _recordingAutoStopTimer = null;
        if (s.VideoAutoStopMinutes > 0)
        {
            var limit = TimeSpan.FromMinutes(s.VideoAutoStopMinutes);
            _recordingAutoStopTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _recordingAutoStopTimer.Tick += (_, _) =>
            {
                if (_activeRecorder == null || _isStoppingRecording)
                {
                    _recordingAutoStopTimer?.Stop();
                    return;
                }
                if (_activeRecorder.Elapsed >= limit)
                {
                    _recordingAutoStopTimer?.Stop();
                    _ = StopAndSaveActiveRecordingAsync();
                }
            };
            _recordingAutoStopTimer.Start();
        }

        // Floating control bar is OFF by default so nothing gets in the way — only shown if explicitly enabled in Video Settings
        if (s.VideoShowFloatingBar)
        {
            _activeRecordingBar = new RecordingControlBarWindow(
                recorder,
                opts,
                _localization,
                onTogglePause: ToggleActiveRecordingPauseResume,
                onStopAndSave: () => _ = StopAndSaveActiveRecordingAsync(),
                onCancel: CancelActiveRecording);
            _activeRecordingBar.Show();
        }
    }

    private static bool ShouldShowRecordingFrameForRegion(VideoRecordingOptions opts)
    {
        // Never place a full-monitor transparent WPF layered window over full-screen displays/games:
        // its 2px outer border would be off-screen anyway AND it breaks Windows DirectFlip/MPO, costing game FPS.
        try
        {
            foreach (var mon in ScreenCaptureService.ListDisplayMonitors())
            {
                var b = mon.PhysicalBounds;
                if (opts.PhysicalLeft <= b.X + 4 &&
                    opts.PhysicalTop <= b.Y + 4 &&
                    opts.PhysicalWidth >= b.Width - 8 &&
                    opts.PhysicalHeight >= b.Height - 8)
                {
                    return false;
                }
            }
        }
        catch { }
        return true;
    }

    private void ToggleActiveRecordingPauseResume()
    {
        if (_activeRecorder == null || _isStoppingRecording) return;
        if (_activeRecorder.IsPaused)
        {
            _activeRecorder.Resume();
            _activeRecordingFrame?.SetPausedVisual(false);
        }
        else
        {
            _activeRecorder.Pause();
            _activeRecordingFrame?.SetPausedVisual(true);
        }
        _trayIcon.RefreshRecordingTrayVisuals();
    }

    private async Task StopAndSaveActiveRecordingAsync()
    {
        if (_activeRecorder == null || _isStoppingRecording) return;
        _isStoppingRecording = true;

        var recorder = _activeRecorder;
        var opts = recorder.Options;
        bool willReencode = recorder.RequiresReencodeOnStop;
        _activeRecordingBar?.ShowFinalizingState();
        CleanupRecordingOverlaysOnly();
        _trayIcon.SetActiveRecording(null);

        ToastNotificationWindow? finalizingToast = null;
        if (willReencode && _settingsService.Current.VideoShowToast && !ShouldSuppressToastNotification())
        {
            try { _activeToast?.Close(); } catch { }
            finalizingToast = ToastNotificationWindow.CreateRecordingStartedToast(
                _localization["VideoFinalizing"],
                _localization["VideoTrimWorking"],
                $"{opts.Format.ToString().ToUpperInvariant()} • {opts.PhysicalWidth} × {opts.PhysicalHeight}",
                _localization,
                durationSeconds: 120);
            _activeToast = finalizingToast;
            finalizingToast.Closed += (_, _) => { if (_activeToast == finalizingToast) _activeToast = null; };
            finalizingToast.Show();
        }

        try
        {
            var result = await recorder.StopAndFinalizeAsync();
            if (finalizingToast != null)
            {
                try { finalizingToast.Close(); } catch { }
            }
            _activeRecorder = null;
            recorder.Dispose();
            try { _activeRecordingBar?.Close(); } catch { }
            _activeRecordingBar = null;

            if (result.Success && !string.IsNullOrWhiteSpace(result.OutputPath))
            {
                _historyService.RecordVideo(result.OutputPath, result.Duration, opts.PhysicalWidth, opts.PhysicalHeight);

                if (_settingsService.Current.VideoCopyToClipboard)
                {
                    try
                    {
                        var files = new System.Collections.Specialized.StringCollection { result.OutputPath };
                        System.Windows.Clipboard.SetFileDropList(files);
                    }
                    catch { }
                }

                if (_settingsService.Current.VideoOpenTrimAfterRecord && VideoAddonService.IsInstalled())
                {
                    OpenVideoTrimWindow(result.OutputPath);
                }
                else if (_settingsService.Current.VideoShowToast && !ShouldSuppressToastNotification())
                {
                    try { _activeToast?.Close(); } catch { }
                    _activeToast = new ToastNotificationWindow(
                        result.OutputPath,
                        result.Duration,
                        _localization,
                        _settingsService.Current.ToastDurationSeconds,
                        onTrimVideo: OpenVideoTrimWindow,
                        onCompressVideo: path => OpenCompressFileWindow(path, isVideo: true));
                    _activeToast.Closed += (_, _) => _activeToast = null;
                    _activeToast.Show();
                }
            }
            else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                LogError($"Video finalize failed: {result.ErrorMessage}", new Exception(result.ErrorMessage));
            }
        }
        finally
        {
            _isStoppingRecording = false;
            MemoryOptimizer.TrimMemoryDelayed(500, aggressive: true);
        }
    }

    private void CancelActiveRecording()
    {
        if (_activeRecorder == null || _isStoppingRecording) return;
        _isStoppingRecording = true;
        try
        {
            CleanupRecordingOverlaysOnly();
            try { _activeRecordingBar?.Close(); } catch { }
            _activeRecordingBar = null;
            _trayIcon.SetActiveRecording(null);
            _activeRecorder.Cancel();
            _activeRecorder.Dispose();
            _activeRecorder = null;
        }
        finally
        {
            _isStoppingRecording = false;
            MemoryOptimizer.TrimMemoryDelayed(400, aggressive: true);
        }
    }

    private void OnRecordingKeystroke(string label)
    {
        _activeRecorder?.RecordKeystroke(label);
    }

    private void CleanupRecordingOverlaysOnly()
    {
        try { _recordingAutoStopTimer?.Stop(); } catch { }
        _recordingAutoStopTimer = null;
        if (_keyboardHook != null)
            _keyboardHook.KeystrokeMonitor = null;
        try { _activeRecordingFrame?.Close(); } catch { }
        _activeRecordingFrame = null;
        try { _activeInputOverlay?.Close(); } catch { }
        _activeInputOverlay = null;
    }

    private void ShowHistoryWindow()
    {
        if (_isExiting) return;
        if (_historyWindow != null)
        {
            _historyWindow.RefreshList();
            _historyWindow.Activate();
            return;
        }

        _historyWindow = new HistoryWindow(
            _historyService,
            _localization,
            _theme,
            onOpenImageInEditor: path =>
            {
                var mw = GetOrCreateMainWindow();
                mw.Show();
                mw.LoadImageFromFile(path);
                mw.Activate();
            },
            onTrimVideo: OpenVideoTrimWindow,
            onCompressFile: OpenCompressFileWindow);

        if (_mainWindow?.IsVisible == true)
            _historyWindow.Owner = _mainWindow;

        _historyWindow.Closed += (_, _) =>
        {
            _historyWindow = null;
            if (_mainWindow == null || !_mainWindow.IsVisible)
                MemoryOptimizer.TrimMemoryDelayed(400, aggressive: true);
        };
        _historyWindow.Show();
        _historyWindow.Activate();
    }

    private void OpenVideoTrimWindow(string videoPath)
    {
        if (_isExiting || !File.Exists(videoPath)) return;
        if (!VideoAddonService.IsInstalled()) return;

        var win = new VideoTrimWindow(
            videoPath,
            _localization,
            _theme,
            onVideoTrimmed: (path, dur) => _historyService.RecordVideo(path, dur),
            onOpenCompress: path => OpenCompressFileWindow(path, isVideo: true),
            onOpenFrameInEditor: frameBmp =>
            {
                OpenResultInEditor(new CaptureResult
                {
                    Image = frameBmp,
                    Mode = CaptureMode.Rectangle,
                    Timestamp = DateTime.Now
                });
            },
            settings: _settingsService.Current,
            onSaveSettings: () => _settingsService.Save());
        if (_mainWindow?.IsVisible == true)
            win.Owner = _mainWindow;
        win.Show();
        win.Activate();
    }

    private void OpenCompressImageWindow(BitmapSource image, string? sourcePath)
    {
        if (_isExiting) return;
        var win = new CompressMediaWindow(
            image,
            sourcePath,
            isVideo: false,
            _settingsService.Current,
            _localization,
            _theme,
            onCompressedSaved: (path, _) => _historyService.RecordImage(path, image.PixelWidth, image.PixelHeight));
        if (_mainWindow?.IsVisible == true)
            win.Owner = _mainWindow;
        win.Show();
        win.Activate();
    }

    private void OpenCompressFileWindow(string filePath, bool isVideo)
    {
        if (_isExiting || !File.Exists(filePath)) return;
        if (isVideo && !VideoAddonService.IsInstalled()) return;

        var win = new CompressMediaWindow(
            sourceBitmap: null,
            sourceFilePath: filePath,
            isVideo: isVideo,
            _settingsService.Current,
            _localization,
            _theme,
            onCompressedSaved: (path, vid) =>
            {
                if (vid) _historyService.RecordVideo(path, TimeSpan.Zero);
                else _historyService.RecordImage(path, 0, 0);
            });
        if (_mainWindow?.IsVisible == true)
            win.Owner = _mainWindow;
        win.Show();
        win.Activate();
    }

    private void PinFloatingImage(BitmapSource image)
    {
        if (_isExiting) return;
        var pinWin = new PinnedImageWindow(
            image,
            img => OpenResultInEditor(new CaptureResult { Image = img }),
            OpenOcrWindow);
        _pinnedWindows.Add(pinWin);
        pinWin.Closed += (_, _) => _pinnedWindows.Remove(pinWin);
        pinWin.Show();
        pinWin.Activate();
    }

    private void OpenOcrWindow(BitmapSource image)
    {
        if (_isExiting) return;
        var ocrWin = new OcrResultWindow(image, _settingsService.Current, _localization, _theme, () => _settingsService.Save());
        if (_mainWindow?.IsVisible == true)
            ocrWin.Owner = _mainWindow;
        ocrWin.Show();
        ocrWin.Activate();
    }

    private void OpenQrWindow(BitmapSource image)
    {
        if (_isExiting) return;
        var qrWin = new QrResultWindow(image, _localization, _theme);
        if (_mainWindow?.IsVisible == true)
            qrWin.Owner = _mainWindow;
        qrWin.Show();
        qrWin.Activate();
    }

    private void OpenBeautifyWindow(BitmapSource image, Action<BitmapSource> applyToEditor)
    {
        if (_isExiting) return;
        var bw = new BeautifyExportWindow(image, _settingsService.Current, _localization, _theme, () => _settingsService.Save(), applyToEditor);
        if (_mainWindow?.IsVisible == true)
            bw.Owner = _mainWindow;
        bw.Show();
        bw.Activate();
    }

    private static BitmapSource LoadBitmapForPreview(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void HandleQuickSaveAs(BitmapSource image)
    {
        if (_settingsService.Current.AutoCopyToClipboard)
            ImageExportService.CopyToClipboard(image);

        var selectedFormats = _settingsService.Current.GetEffectiveSaveFormats();
        bool multiMode = selectedFormats.Count > 1;

        string prefix = _localization.CurrentLanguage == "en" ? "Screenshot" : "Снимок экрана";
        string filter = _localization["ImageFilter"];
        int filterIndex = selectedFormats[0] switch
        {
            SaveImageFormat.Jpeg => 2,
            SaveImageFormat.Bmp => 3,
            SaveImageFormat.Gif => 4,
            SaveImageFormat.Tiff => 5,
            SaveImageFormat.Ico => 6,
            SaveImageFormat.Pdf => 7,
            _ => 1
        };

        if (multiMode)
        {
            string labelList = string.Join(", ", selectedFormats.Select(ImageExportService.GetDisplayLabel));
            string firstExt = ImageExportService.GetExtension(selectedFormats[0]);
            filter = $"{_localization["SaveMultiFilterPrefix"]} ({labelList})|*{firstExt}|{filter}";
            filterIndex = 1;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = _localization["DialogSaveTitle"],
            Filter = filter,
            FilterIndex = filterIndex,
            FileName = $"{prefix} {DateTime.Now:yyyy-MM-dd HHmmss}",
            InitialDirectory = Directory.Exists(_settingsService.Current.AutoSaveFolder)
                ? _settingsService.Current.AutoSaveFolder
                : AppSettings.GetDefaultScreenshotsFolder(),
            AddExtension = true
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                string? savedPath;
                if (multiMode && dlg.FilterIndex == 1)
                {
                    var paths = ImageExportService.SaveToMultipleFormats(image, dlg.FileName, selectedFormats);
                    savedPath = paths.FirstOrDefault();
                }
                else
                {
                    var fmt = ImageExportService.FormatFromExtension(dlg.FileName);
                    ImageExportService.SaveToFile(image, dlg.FileName, fmt);
                    savedPath = dlg.FileName;
                }

                ShowToastNotification(new CaptureResult
                {
                    Image = image,
                    AutoSavedPath = savedPath,
                    CopiedToClipboard = _settingsService.Current.AutoCopyToClipboard
                });
            }
            catch (Exception ex)
            {
                LogError("QuickSaveAs failed", ex);
            }
        }
    }

    private void OpenResultInEditor(CaptureResult result)
    {
        var mw = GetOrCreateMainWindow();
        mw.LoadCaptureResult(result);
        BringMainWindowToFront();
    }

    private void ShowToastNotification(CaptureResult result)
    {
        try { _activeToast?.Close(); } catch { }
        _activeToast = null;

        // 0 seconds or Game DND mode in fullscreen suppresses floating toast notifications
        if (ShouldSuppressToastNotification())
            return;

        _activeToast = new ToastNotificationWindow(
            result,
            _localization,
            _settingsService.Current.ToastDurationSeconds,
            OpenResultInEditor,
            PinFloatingImage);
        _activeToast.Closed += (_, _) => _activeToast = null;
        _activeToast.Show();
    }

    private void StartBackgroundUpdateScheduler(bool immediateStartupCheck)
    {
        StopBackgroundUpdateScheduler();
        if (!_settingsService.Current.AutoCheckUpdates)
            return;

        _updateSchedulerCts = new CancellationTokenSource();
        _ = RunBackgroundUpdateLoopAsync(_updateSchedulerCts.Token, immediateStartupCheck);
    }

    private void StopBackgroundUpdateScheduler()
    {
        try { _updateSchedulerCts?.Cancel(); } catch { }
        try { _updateSchedulerCts?.Dispose(); } catch { }
        _updateSchedulerCts = null;
        _pendingDeferredUpdate = null;
    }

    private async Task RunBackgroundUpdateLoopAsync(CancellationToken ct, bool immediateStartupCheck)
    {
        try
        {
            // Almost immediate startup check (~150 ms so first UI frame paints smoothly without blocking)
            if (immediateStartupCheck)
                await Task.Delay(150, ct);

            bool firstAttemptDone = false;
            while (!ct.IsCancellationRequested && !_isExiting)
            {
                if (!_settingsService.Current.AutoCheckUpdates)
                    return;

                // If an update was deferred while user was in a fullscreen game, surface it once fullscreen ends
                if (_pendingDeferredUpdate != null && !NativeMethods.IsForegroundFullscreenApp())
                {
                    var deferred = _pendingDeferredUpdate;
                    _pendingDeferredUpdate = null;
                    _notifiedUpdateTag = deferred.TagName;
                    _ = Dispatcher.BeginInvoke(() => ShowUpdateWindow(deferred, fromBackground: true));
                }
                else
                {
                    var status = await CheckUpdatesInBackgroundAsync(ct);
                    if (!firstAttemptDone && status == UpdateCheckStatus.Error)
                    {
                        // Network may still be coming up right after Windows logon — retry once quickly after 15s
                        firstAttemptDone = true;
                        await Task.Delay(TimeSpan.FromSeconds(15), ct);
                        continue;
                    }
                }

                firstAttemptDone = true;
                // Re-check periodically while SnipTen stays running in the tray (every 30 minutes)
                await Task.Delay(TimeSpan.FromMinutes(30), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task<UpdateCheckStatus> CheckUpdatesInBackgroundAsync(CancellationToken ct = default)
    {
        if (_isExiting || !_settingsService.Current.AutoCheckUpdates)
            return UpdateCheckStatus.UpToDate;

        if (Interlocked.Exchange(ref _isCheckingUpdateNow, 1) == 1)
            return UpdateCheckStatus.UpToDate;

        try
        {
            _lastUpdateCheckUtc = DateTime.UtcNow;
            var result = await _updateService.CheckForUpdatesAsync(ct);
            if (!_isExiting && result.Status == UpdateCheckStatus.UpdateAvailable && result.Update != null)
            {
                string tag = result.Update.TagName;
                if (!string.Equals(_notifiedUpdateTag, tag, StringComparison.OrdinalIgnoreCase))
                {
                    // Do not interrupt active fullscreen games — defer until user exits fullscreen or opens SnipTen
                    if (NativeMethods.IsForegroundFullscreenApp())
                    {
                        _pendingDeferredUpdate = result.Update;
                    }
                    else
                    {
                        _notifiedUpdateTag = tag;
                        _pendingDeferredUpdate = null;
                        _ = Dispatcher.BeginInvoke(() => ShowUpdateWindow(result.Update, fromBackground: true));
                    }
                }
            }
            return result.Status;
        }
        catch
        {
            return UpdateCheckStatus.Error;
        }
        finally
        {
            Interlocked.Exchange(ref _isCheckingUpdateNow, 0);
            // Reclaim HttpClient/TLS buffers after silent startup/background update checks when minimized in tray
            if (!_isExiting && _mainWindow?.IsVisible != true && _settingsWindow == null && _updateWindow == null)
                MemoryOptimizer.TrimMemoryDelayed(500, aggressive: true);
        }
    }

    private void ShowUpdateWindow(UpdateInfo info) => ShowUpdateWindow(info, fromBackground: false);

    private void ShowUpdateWindow(UpdateInfo info, bool fromBackground)
    {
        if (_isExiting) return;
        if (_updateWindow != null)
        {
            _updateWindow.Activate();
            return;
        }

        _updateWindow = new UpdateWindow(_updateService, info, _localization, _theme, ExitApplication);
        if (_mainWindow?.IsVisible == true)
            _updateWindow.Owner = _mainWindow;
        _updateWindow.Closed += (_, _) =>
        {
            _updateWindow = null;
            if (_mainWindow == null || !_mainWindow.IsVisible)
                MemoryOptimizer.TrimMemoryDelayed(400, aggressive: true);
        };
        _updateWindow.Show();
        if (fromBackground)
        {
            // Nudge topmost momentarily so background update alert is actually visible instead of hidden behind browser
            _updateWindow.Topmost = true;
            _updateWindow.Topmost = false;
        }
        _updateWindow.Activate();
    }

    private void RestoreMainWindowIfNeeded(bool wasVisible, WindowState prevState)
    {
        if (!wasVisible || _isExiting || _mainWindow == null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = prevState == WindowState.Minimized ? WindowState.Normal : prevState;
        _mainWindow.Activate();
    }

    private void BringMainWindowToFront()
    {
        if (_isExiting) return;
        var mw = GetOrCreateMainWindow();
        if (!mw.IsVisible)
            mw.Show();
        if (mw.WindowState == WindowState.Minimized)
            mw.WindowState = WindowState.Normal;
        mw.Activate();
        mw.Topmost = !mw.Topmost;
        mw.Topmost = !mw.Topmost;

        if (_settingsService.Current.AutoCheckUpdates)
        {
            if (_pendingDeferredUpdate != null)
            {
                var deferred = _pendingDeferredUpdate;
                _pendingDeferredUpdate = null;
                _notifiedUpdateTag = deferred.TagName;
                ShowUpdateWindow(deferred, fromBackground: false);
            }
            else if ((DateTime.UtcNow - _lastUpdateCheckUtc) > TimeSpan.FromMinutes(15))
            {
                _ = CheckUpdatesInBackgroundAsync();
            }
        }
    }

    private void OnElevatedGamePrintScreenCaptured(BitmapSource image)
    {
        if (_isCapturing || _isExiting) return;
        try
        {
            var savedPaths = _settingsService.Current.AutoSaveScreenshots
                ? ImageExportService.AutoSaveAll(image, _settingsService.Current)
                : [];
            if (savedPaths.Count > 0)
                _historyService.RecordImage(savedPaths[0], image.PixelWidth, image.PixelHeight);

            var result = new CaptureResult
            {
                Image = image,
                Mode = CaptureMode.Fullscreen,
                Timestamp = DateTime.Now,
                CopiedToClipboard = true,
                AutoSavedPaths = savedPaths
            };

            ShowToastNotification(result);
        }
        catch (Exception ex)
        {
            LogError("ElevatedGamePrintScreen fallback failed", ex);
        }
    }

    private void RestartAsAdminInteractive()
    {
        if (_isExiting || ElevationService.IsRunningAsAdmin) return;
        bool minimized = _mainWindow == null || !_mainWindow.IsVisible;
        if (ElevationService.TryRestartAsAdministrator(minimized))
        {
            ExitApplication();
        }
    }

    private void ShowSettingsWindow() => ShowSettingsWindow(null);

    private void ShowSettingsWindow(string? initialCategory)
    {
        if (_isExiting) return;
        if (_settingsWindow != null)
        {
            if (!string.IsNullOrWhiteSpace(initialCategory))
                _settingsWindow.SelectCategory(initialCategory);
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settingsService.Current,
            _localization,
            _theme,
            _updateService,
            _keyboardHook,
            OnSettingsLiveChanged,
            () => _settingsService.SaveBoundsOnly(),
            ShowUpdateWindow,
            OnResetLayoutRequested,
            OnResetAllSettingsRequested,
            RestartAsAdminInteractive,
            () => _trayIcon.ShowFluentTrayMenu(),
            path => _settingsService.ExportToFile(path),
            OnImportSettingsFromFile);

        if (_mainWindow?.IsVisible == true)
            _settingsWindow.Owner = _mainWindow;
        _settingsWindow.ApplySavedWindowBounds();

        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (_mainWindow == null || !_mainWindow.IsVisible)
                MemoryOptimizer.TrimMemoryDelayed(400, aggressive: true);
        };
        _settingsWindow.Show();
        if (!string.IsNullOrWhiteSpace(initialCategory))
            _settingsWindow.SelectCategory(initialCategory);
        else if (_settingsService.Current.RememberLastSettingsTab && !string.IsNullOrWhiteSpace(_settingsService.Current.LastSettingsTab))
            _settingsWindow.SelectCategory(_settingsService.Current.LastSettingsTab);
        _settingsWindow.Activate();
    }

    private void OnResetLayoutRequested()
    {
        if (_mainWindow != null)
        {
            _mainWindow.ResetLayoutAndZoom();
        }
        else
        {
            _settingsService.Current.ResetWindowBoundsToDefault();
            _settingsService.Save();
        }
    }

    private AppSettings OnResetAllSettingsRequested()
    {
        var fresh = new AppSettings();
        _settingsService.Save(fresh);
        OnSettingsLiveChanged();
        _mainWindow?.ReloadAllFromSettings();
        _mainWindow?.ResetLayoutAndZoom();
        return _settingsService.Current;
    }

    private (bool Success, AppSettings Settings, string? Error) OnImportSettingsFromFile(string path)
    {
        bool ok = _settingsService.TryImportFromFile(path, out string? err);
        if (ok)
        {
            OnSettingsLiveChanged();
            _mainWindow?.ReloadAllFromSettings();
        }
        return (ok, _settingsService.Current, err);
    }

    private void OnSettingsLiveChanged()
    {
        var s = _settingsService.Current;
        if (s.PostCaptureBehavior != PostCaptureBehavior.QuickMarkup)
            _lastNonQuickBehavior = s.PostCaptureBehavior;
        _settingsService.Save();
        ApplyMotionSettings();
        _localization.ApplyLanguage(s.Language);
        _theme.ApplyTheme(s.Theme);
        _keyboardHook.ApplySettings(s);
        _mainWindow?.RefreshAfterSettingsChange();
        if (!s.AutoCheckUpdates)
        {
            StopBackgroundUpdateScheduler();
        }
        else if (_updateSchedulerCts == null)
        {
            StartBackgroundUpdateScheduler(immediateStartupCheck: true);
        }
    }

    private void OpenScreenshotsFolder()
    {
        try
        {
            var folder = string.IsNullOrWhiteSpace(_settingsService.Current.AutoSaveFolder)
                ? AppSettings.GetDefaultScreenshotsFolder()
                : _settingsService.Current.AutoSaveFolder;
            Directory.CreateDirectory(folder);
            Process.Start("explorer.exe", $"\"{folder}\"");
        }
        catch { }
    }

    private void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        try { _updateSchedulerCts?.Cancel(); } catch { }
        try { _updateSchedulerCts?.Dispose(); } catch { }
        _updateSchedulerCts = null;
        try { _wakeListenerCts?.Cancel(); } catch { }
        try { _clipboardFallback?.Dispose(); } catch { }
        _clipboardFallback = null;
        try { _keyboardHook?.Dispose(); } catch { }
        try { _trayIcon?.Dispose(); } catch { }
        try { CleanupRecordingOverlaysOnly(); } catch { }
        try { _activeRecorder?.Cancel(); _activeRecorder?.Dispose(); } catch { }
        _activeRecorder = null;
        try { _activeRecordingBar?.Close(); } catch { }
        _activeRecordingBar = null;
        try { _historyWindow?.Close(); } catch { }
        try { _activeToast?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _updateWindow?.Close(); } catch { }

        foreach (var pin in _pinnedWindows.ToList())
        {
            try { pin.Close(); } catch { }
        }
        _pinnedWindows.Clear();

        if (_mainWindow != null)
        {
            _mainWindow.AllowTrueClose = true;
            try { _mainWindow.Close(); } catch { }
        }

        var wake = _wakeEvent;
        _wakeEvent = null;
        try { wake?.Dispose(); } catch { }

        var mutex = _singleInstanceMutex;
        _singleInstanceMutex = null;
        try
        {
            mutex?.ReleaseMutex();
            mutex?.Dispose();
        }
        catch { }

        try { _wakeListenerCts?.Dispose(); } catch { }
        _wakeListenerCts = null;

        Shutdown();
    }

    private void SetupExceptionLogging()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogError("UI DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                LogError("AppDomain UnhandledException", ex);
        };
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipTen");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex}\r\n\r\n");
        }
        catch { }
    }
}
