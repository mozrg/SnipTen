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
    private LocalizationService _localization = null!;
    private ThemeService _theme = null!;
    private UpdateService _updateService = null!;
    private TrayIconService _trayIcon = null!;
    private GlobalKeyboardHook _keyboardHook = null!;
    private MainWindow _mainWindow = null!;
    private ToastNotificationWindow? _activeToast;
    private SettingsWindow? _settingsWindow;
    private UpdateWindow? _updateWindow;

    private bool _isCapturing;
    private bool _isExiting;
    private PostCaptureBehavior _lastNonQuickBehavior = PostCaptureBehavior.OpenEditor;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        SetupExceptionLogging();

        // Single-instance check
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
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

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        StartWakeListener();

        _settingsService = new SettingsService();
        _localization = new LocalizationService();
        _theme = new ThemeService();
        _updateService = new UpdateService();

        ApplyMotionSettings();
        if (_settingsService.Current.PostCaptureBehavior != PostCaptureBehavior.QuickMarkup)
            _lastNonQuickBehavior = _settingsService.Current.PostCaptureBehavior;
        _localization.ApplyLanguage(_settingsService.Current.Language);
        _theme.ApplyTheme(_settingsService.Current.Theme);

        _mainWindow = new MainWindow(_settingsService, _localization, _theme);
        _mainWindow.NewCaptureRequested += (mode, delay, instantFull) => _ = BeginCaptureAsync(mode, delay, instantFull);
        _mainWindow.OpenSettingsRequested += ShowSettingsWindow;
        _mainWindow.OpenScreenshotsFolderRequested += OpenScreenshotsFolder;
        _mainWindow.Closed += (_, _) =>
        {
            if (!_isExiting && (_mainWindow.AllowTrueClose || !_settingsService.Current.MinimizeToTrayOnClose))
                ExitApplication();
        };
        MainWindow = _mainWindow;

        _trayIcon = new TrayIconService(Dispatcher);
        _trayIcon.UpdateLocalization(_localization);
        _trayIcon.CaptureRequested += delay => _ = BeginCaptureAsync(_settingsService.Current.LastCaptureMode, delay, instantFullscreen: false);
        _trayIcon.OpenMainWindowRequested += BringMainWindowToFront;
        _trayIcon.OpenScreenshotsFolderRequested += OpenScreenshotsFolder;
        _trayIcon.OpenSettingsRequested += ShowSettingsWindow;
        _trayIcon.ExitRequested += ExitApplication;

        _localization.LanguageChanged += () => _trayIcon.UpdateLocalization(_localization);

        _keyboardHook = new GlobalKeyboardHook(Dispatcher)
        {
            CaptureOnPrintScreen = _settingsService.Current.CaptureOnPrintScreen,
            SecondaryHotkey = _settingsService.Current.SecondaryHotkey
        };
        _keyboardHook.HotkeyTriggered += () =>
        {
            _ = BeginCaptureAsync(_settingsService.Current.LastCaptureMode, delaySeconds: 0, instantFullscreen: false);
        };
        _keyboardHook.Install();

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        bool startSnip = e.Args.Any(a => a.Equals("--snip", StringComparison.OrdinalIgnoreCase));
        bool previewSettings = e.Args.Any(a => a.Equals("--preview-settings", StringComparison.OrdinalIgnoreCase));
        bool previewToast = e.Args.Any(a => a.Equals("--preview-toast", StringComparison.OrdinalIgnoreCase));
        bool previewTray = e.Args.Any(a => a.Equals("--preview-tray", StringComparison.OrdinalIgnoreCase));
        string? imageFileArg = e.Args.FirstOrDefault(a =>
            !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a));

        if (previewSettings)
        {
            ShowSettingsWindow();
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
        else if (previewTray)
        {
            var menu = new TrayMenuWindow(
                _ => { },
                () => { },
                () => { },
                () => { },
                ExitApplication);
            menu.Show();
        }
        else if (!string.IsNullOrEmpty(imageFileArg))
        {
            _mainWindow.Show();
            _mainWindow.LoadImageFromFile(imageFileArg);
        }
        else if (startSnip)
        {
            _ = BeginCaptureAsync(_settingsService.Current.LastCaptureMode, 0, instantFullscreen: false);
        }
        else if (!startMinimized)
        {
            _mainWindow.Show();
        }

        if (_settingsService.Current.AutoCheckUpdates && !previewSettings && !previewToast && !previewTray)
        {
            _ = CheckUpdatesInBackgroundAsync();
        }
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
            catch (ObjectDisposedException)
            {
                // Clean exit
            }
            catch { }
        }, token);
    }

    private async Task BeginCaptureAsync(CaptureMode initialMode, int delaySeconds, bool instantFullscreen)
    {
        if (_isCapturing || _isExiting) return;
        _isCapturing = true;
        _keyboardHook.IsSuppressed = true;

        bool wasMainVisible = _mainWindow.IsVisible;
        WindowState prevState = _mainWindow.WindowState;

        try
        {
            if (_activeToast != null)
            {
                try { _activeToast.Close(); } catch { }
                _activeToast = null;
            }

            if (wasMainVisible && _settingsService.Current.HideWindowDuringCapture)
            {
                _mainWindow.Hide();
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

            await Task.Delay(150);

            var snapshot = ScreenCaptureService.CaptureVirtualScreen();

            BitmapSource? capturedBitmap = null;
            List<AnnotationItem>? inlineAnnotations = null;
            CaptureMode usedMode = initialMode;
            CaptureOverlayOutcome outcome = CaptureOverlayOutcome.StandardCapture;

            bool useQuickMarkup = _settingsService.Current.PostCaptureBehavior == PostCaptureBehavior.QuickMarkup;

            if (instantFullscreen && initialMode == CaptureMode.Fullscreen && !useQuickMarkup)
            {
                capturedBitmap = snapshot.FullScreenBitmap;
            }
            else
            {
                var overlay = new CaptureOverlayWindow(snapshot, _settingsService.Current, initialMode, useQuickMarkup, _localization);
                overlay.ModeOrQuickMarkupChanged += (newMode, quickEnabled) =>
                {
                    _settingsService.Current.LastCaptureMode = newMode;
                    if (quickEnabled)
                    {
                        if (_settingsService.Current.PostCaptureBehavior != PostCaptureBehavior.QuickMarkup)
                            _lastNonQuickBehavior = _settingsService.Current.PostCaptureBehavior;
                        _settingsService.Current.PostCaptureBehavior = PostCaptureBehavior.QuickMarkup;
                    }
                    else if (_settingsService.Current.PostCaptureBehavior == PostCaptureBehavior.QuickMarkup)
                    {
                        _settingsService.Current.PostCaptureBehavior = _lastNonQuickBehavior;
                    }
                    _settingsService.Save();
                    _mainWindow.RefreshAfterSettingsChange();
                };

                bool? ok = overlay.ShowDialog();
                _settingsService.Save(); // Persist quick color / thickness changes too

                if (ok == true && overlay.CapturedImage != null)
                {
                    capturedBitmap = overlay.CapturedImage;
                    inlineAnnotations = overlay.InlineAnnotations;
                    usedMode = overlay.UsedCaptureMode;
                    outcome = overlay.Outcome;
                    _settingsService.Current.LastCaptureMode = usedMode;
                    _settingsService.Save();
                    _mainWindow.RefreshAfterSettingsChange();
                }
            }

            if (capturedBitmap == null || outcome == CaptureOverlayOutcome.Cancelled)
            {
                RestoreMainWindowIfNeeded(wasMainVisible, prevState);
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
                string? autoSaved = _settingsService.Current.AutoSaveScreenshots
                    ? ImageExportService.AutoSave(capturedBitmap, _settingsService.Current)
                    : null;

                ShowToastNotification(new CaptureResult
                {
                    Image = capturedBitmap,
                    Mode = usedMode,
                    Timestamp = DateTime.Now,
                    CopiedToClipboard = copied,
                    AutoSavedPath = autoSaved
                });
                return;
            }

            // StandardCapture OR QuickOpenEditor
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
            {
                result.CopiedToClipboard = ImageExportService.CopyToClipboard(clipboardSource);
            }

            if (_settingsService.Current.AutoSaveScreenshots)
            {
                result.AutoSavedPath = ImageExportService.AutoSave(clipboardSource, _settingsService.Current);
            }

            if (outcome == CaptureOverlayOutcome.QuickOpenEditor ||
                _settingsService.Current.PostCaptureBehavior == PostCaptureBehavior.OpenEditor)
            {
                OpenResultInEditor(result);
            }
            else
            {
                ShowToastNotification(result);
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
        }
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
        _mainWindow.LoadCaptureResult(result);
        BringMainWindowToFront();
    }

    private void ShowToastNotification(CaptureResult result)
    {
        try { _activeToast?.Close(); } catch { }

        _activeToast = new ToastNotificationWindow(
            result,
            _localization,
            _settingsService.Current.ToastDurationSeconds,
            OpenResultInEditor);
        _activeToast.Closed += (_, _) => _activeToast = null;
        _activeToast.Show();
    }

    private async Task CheckUpdatesInBackgroundAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            if (_isExiting) return;
            var result = await _updateService.CheckForUpdatesAsync();
            if (!_isExiting && result.Status == UpdateCheckStatus.UpdateAvailable && result.Update != null)
            {
                Dispatcher.Invoke(() => ShowUpdateWindow(result.Update));
            }
        }
        catch { }
    }

    private void ShowUpdateWindow(UpdateInfo info)
    {
        if (_isExiting) return;
        if (_updateWindow != null)
        {
            _updateWindow.Activate();
            return;
        }

        _updateWindow = new UpdateWindow(_updateService, info, _localization, _theme, ExitApplication);
        if (_mainWindow.IsVisible)
            _updateWindow.Owner = _mainWindow;
        _updateWindow.Closed += (_, _) => _updateWindow = null;
        _updateWindow.Show();
        _updateWindow.Activate();
    }

    private void RestoreMainWindowIfNeeded(bool wasVisible, WindowState prevState)
    {
        if (!wasVisible || _isExiting) return;
        _mainWindow.Show();
        _mainWindow.WindowState = prevState == WindowState.Minimized ? WindowState.Normal : prevState;
        _mainWindow.Activate();
    }

    private void BringMainWindowToFront()
    {
        if (_isExiting) return;
        if (!_mainWindow.IsVisible)
            _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Topmost = !_mainWindow.Topmost;
        _mainWindow.Topmost = !_mainWindow.Topmost;
    }

    private void ShowSettingsWindow()
    {
        if (_isExiting) return;
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settingsService.Current,
            _localization,
            _theme,
            _updateService,
            OnSettingsLiveChanged,
            ShowUpdateWindow);

        if (_mainWindow.IsVisible)
            _settingsWindow.Owner = _mainWindow;

        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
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
        _keyboardHook.CaptureOnPrintScreen = s.CaptureOnPrintScreen;
        _keyboardHook.SecondaryHotkey = s.SecondaryHotkey;
        _mainWindow.RefreshAfterSettingsChange();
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

        try { _wakeListenerCts?.Cancel(); } catch { }
        try { _keyboardHook?.Dispose(); } catch { }
        try { _trayIcon?.Dispose(); } catch { }
        try { _activeToast?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _updateWindow?.Close(); } catch { }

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
