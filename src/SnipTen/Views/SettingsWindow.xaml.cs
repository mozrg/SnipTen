using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Services;
using WpfButton = System.Windows.Controls.Button;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class SettingsWindow : Window
{
    private AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly UpdateService _updateService;
    private readonly GlobalKeyboardHook _keyboardHook;
    private readonly Action _onSettingsChanged;
    private readonly Action _onSaveBoundsOnly;
    private readonly Action<UpdateInfo> _onUpdateAvailable;
    private readonly Action _onResetLayout;
    private readonly Func<AppSettings> _onResetAllSettings;
    private readonly Action _onRestartAsAdmin;
    private readonly DispatcherTimer _boundsSaveTimer;
    private bool _isLoading;
    private bool _boundsReady;
    private string? _recordingTarget;
    private CancellationTokenSource? _videoAddonCts;

    public SettingsWindow(
        AppSettings settings,
        LocalizationService loc,
        ThemeService theme,
        UpdateService updateService,
        GlobalKeyboardHook keyboardHook,
        Action onSettingsChanged,
        Action onSaveBoundsOnly,
        Action<UpdateInfo> onUpdateAvailable,
        Action onResetLayout,
        Func<AppSettings> onResetAllSettings,
        Action onRestartAsAdmin)
    {
        InitializeComponent();
        _settings = settings;
        _loc = loc;
        _updateService = updateService;
        _keyboardHook = keyboardHook;
        _onSettingsChanged = onSettingsChanged;
        _onSaveBoundsOnly = onSaveBoundsOnly;
        _onUpdateAvailable = onUpdateAvailable;
        _onResetLayout = onResetLayout;
        _onResetAllSettings = onResetAllSettings;
        _onRestartAsAdmin = onRestartAsAdmin;

        var logo = TrayIconService.GetCachedWpfAppIcon(64);
        Icon = logo;
        AboutLogoImage.Source = logo;
        VersionRun.Text = $" v{UpdateService.CurrentVersionString}";

        _boundsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _boundsSaveTimer.Tick += (_, _) =>
        {
            _boundsSaveTimer.Stop();
            PersistCurrentWindowBounds();
        };

        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Loaded += (_, _) => _boundsReady = true;
        LocationChanged += (_, _) => ScheduleBoundsSave();
        SizeChanged += (_, _) => ScheduleBoundsSave();
        Deactivated += (_, _) => StopHotkeyRecording();
        Closing += (_, _) =>
        {
            _boundsSaveTimer.Stop();
            PersistCurrentWindowBounds();
        };
        Closed += (_, _) =>
        {
            _boundsSaveTimer.Stop();
            StopHotkeyRecording();
            _videoAddonCts?.Cancel();
            _loc.LanguageChanged -= OnLanguageUpdated;
        };

        _loc.LanguageChanged += OnLanguageUpdated;
        LoadFromSettings();
        _ = CheckLegacyTaskBannerAsync();
    }

    /// <summary>
    /// Restores the Settings window position & size whether opened from the tray menu or the main window.
    /// Call right before Show() (after optionally setting Owner).
    /// </summary>
    public void ApplySavedWindowBounds()
    {
        if (_settings.RememberWindowBounds &&
            _settings.SettingsWindowLeft.HasValue &&
            _settings.SettingsWindowTop.HasValue)
        {
            var work = SystemParameters.WorkArea;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            if (_settings.SettingsWindowWidth.HasValue)
                Width = Math.Clamp(_settings.SettingsWindowWidth.Value, MinWidth, Math.Max(MinWidth, work.Width - 20));
            if (_settings.SettingsWindowHeight.HasValue)
                Height = Math.Clamp(_settings.SettingsWindowHeight.Value, MinHeight, Math.Max(MinHeight, work.Height - 20));

            double l = _settings.SettingsWindowLeft.Value;
            double t = _settings.SettingsWindowTop.Value;
            if (l >= vLeft - 80 && l < vRight - 140 && t >= vTop - 20 && t < vBottom - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l;
                Top = t;
                return;
            }
        }

        WindowStartupLocation = Owner != null
            ? WindowStartupLocation.CenterOwner
            : WindowStartupLocation.CenterScreen;
    }

    private void ScheduleBoundsSave()
    {
        if (!_boundsReady || !_settings.RememberWindowBounds || WindowState != WindowState.Normal)
            return;
        _boundsSaveTimer.Stop();
        _boundsSaveTimer.Start();
    }

    private void PersistCurrentWindowBounds()
    {
        if (!_boundsReady || !_settings.RememberWindowBounds || WindowState != WindowState.Normal)
            return;

        if (!double.IsNaN(Left) && !double.IsNaN(Top) && ActualWidth >= MinWidth && ActualHeight >= MinHeight)
        {
            _settings.SettingsWindowLeft = Math.Round(Left);
            _settings.SettingsWindowTop = Math.Round(Top);
            _settings.SettingsWindowWidth = Math.Round(ActualWidth);
            _settings.SettingsWindowHeight = Math.Round(ActualHeight);
            _onSaveBoundsOnly();
        }
    }

    private sealed record WindowTargetTag(string ProcessName, string Title);

    public void SelectCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        string normalized = category.Trim();
        var radio = normalized.ToLowerInvariant() switch
        {
            "general" => NavGeneral,
            "capture" => NavCapture,
            "hotkeys" => NavHotkeys,
            "save" => NavSave,
            "video" => NavVideo,
            "updates" => NavUpdates,
            _ => null
        };
        if (radio != null)
        {
            radio.IsChecked = true;
            ShowCategory(radio.Tag?.ToString() ?? "General");
        }
    }

    private void NavCategory_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string category) return;
        StopHotkeyRecording();
        ShowCategory(category);
    }

    private void ShowCategory(string category)
    {
        PageGeneral.Visibility = category == "General" ? Visibility.Visible : Visibility.Collapsed;
        PageCapture.Visibility = category == "Capture" ? Visibility.Visible : Visibility.Collapsed;
        PageHotkeys.Visibility = category == "Hotkeys" ? Visibility.Visible : Visibility.Collapsed;
        PageSave.Visibility = category == "Save" ? Visibility.Visible : Visibility.Collapsed;
        PageVideo.Visibility = category == "Video" ? Visibility.Visible : Visibility.Collapsed;
        PageUpdates.Visibility = category == "Updates" ? Visibility.Visible : Visibility.Collapsed;

        ContentScrollViewer.ScrollToVerticalOffset(0);
    }

    private async Task CheckLegacyTaskBannerAsync()
    {
        bool exists = await Task.Run(ElevationService.IsLegacyElevatedAutostartTaskPresent);
        if (exists)
            LegacyTaskBanner.Visibility = Visibility.Visible;
    }

    private void OnLanguageUpdated()
    {
        RefreshHotkeyButtons();
        UpdateAdminModeUi();
        PopulateDisplayTargets();
        PopulateWindowTargets();
        PopulateMicrophoneDevices();
        UpdateVideoAddonUi();
        UpdateToastDurationFeedback();
    }

    private void UpdateVideoAddonUi()
    {
        bool installed = VideoAddonService.IsInstalled();
        BtnVideoAddonDownload.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        BtnVideoAddonRemove.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        VideoLockedBanner.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;

        // Lock & dim ALL video settings until the Video Addon is downloaded; unlock immediately once installed!
        VideoSettingsPanel.IsEnabled = installed;
        VideoSettingsPanel.Opacity = installed ? 1.0 : 0.42;

        if (installed)
        {
            double mb = VideoAddonService.GetInstalledSizeBytes() / (1024.0 * 1024.0);
            TxtVideoAddonStatus.Text = string.Format(_loc["VideoAddonStatusInstalled"], mb);
            if (TryFindResource("SuccessBrush") is System.Windows.Media.Brush okBrush)
            {
                TxtVideoAddonStatus.Foreground = okBrush;
                NavVideoStatusDot.Fill = okBrush;
                NavVideoStatusDot.Opacity = 0.95;
            }
        }
        else
        {
            TxtVideoAddonStatus.Text = _loc["VideoAddonStatusMissing"];
            if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush secBrush)
            {
                TxtVideoAddonStatus.Foreground = secBrush;
                NavVideoStatusDot.Fill = secBrush;
                NavVideoStatusDot.Opacity = 0.45;
            }
        }

        UpdateVideoAudioGroupState();
    }

    private void UpdateVideoAudioGroupState()
    {
        bool isGif = _settings.VideoFormat == VideoOutputFormat.Gif;
        VideoAudioSettingsGroup.IsEnabled = !isGif;
        VideoAudioSettingsGroup.Opacity = isGif ? 0.50 : 1.0;

        bool micOn = !isGif && ToggleVideoMic.IsChecked == true;
        VideoMicDevicePanel.IsEnabled = micOn;
        VideoMicDevicePanel.Opacity = micOn ? 1.0 : 0.48;

        bool keysOn = ToggleVideoShowKeystrokes.IsChecked == true;
        VideoKeystrokePosPanel.Visibility = keysOn ? Visibility.Visible : Visibility.Collapsed;
        UpdateKeystrokeCustomCoordsLabel();

        VideoDisplaySubPanel.Visibility = _settings.VideoCaptureMode == VideoCaptureMode.Display
            ? Visibility.Visible
            : Visibility.Collapsed;
        VideoWindowSubPanel.Visibility = _settings.VideoCaptureMode == VideoCaptureMode.Window
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateKeystrokeCustomCoordsLabel()
    {
        if (TxtKeystrokeCustomCoords == null) return;
        if (_settings.VideoKeystrokePosition == KeystrokeOverlayPosition.Custom)
        {
            int px = (int)Math.Round(_settings.VideoKeystrokeCustomX * 100);
            int py = (int)Math.Round(_settings.VideoKeystrokeCustomY * 100);
            TxtKeystrokeCustomCoords.Text = $"{_loc["KeyPosCustomSaved"]}: X {px}% • Y {py}%";
            if (TryFindResource("AccentBrush") is System.Windows.Media.Brush ab)
                TxtKeystrokeCustomCoords.Foreground = ab;
        }
        else
        {
            TxtKeystrokeCustomCoords.Text = _loc["KeyPosPickOnScreenHint"];
            if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush sb)
                TxtKeystrokeCustomCoords.Foreground = sb;
        }
    }

    private void BtnPickKeystrokePos_Click(object sender, RoutedEventArgs e)
    {
        // Show picker on the selected display (or primary monitor when set to ALL/Window/Region)
        Int32Rect targetMon = !string.IsNullOrWhiteSpace(_settings.VideoTargetDisplay) &&
                              !string.Equals(_settings.VideoTargetDisplay, "ALL", StringComparison.OrdinalIgnoreCase)
            ? ScreenCaptureService.ResolveDisplayPhysicalRect(_settings.VideoTargetDisplay)
            : ScreenCaptureService.GetPrimaryMonitorPhysicalRect();

        bool wasVisible = IsVisible;
        Hide();
        try
        {
            var picker = new KeystrokePositionPickerWindow(
                targetMon,
                _settings.VideoKeystrokeCustomX,
                _settings.VideoKeystrokeCustomY,
                _loc);
            bool? ok = picker.ShowDialog();
            if (ok == true)
            {
                _settings.VideoKeystrokeCustomX = picker.SelectedX;
                _settings.VideoKeystrokeCustomY = picker.SelectedY;
                _settings.VideoKeystrokePosition = KeystrokeOverlayPosition.Custom;

                _isLoading = true;
                try
                {
                    SelectComboByTag(ComboVideoKeystrokePos, KeystrokeOverlayPosition.Custom.ToString());
                }
                finally
                {
                    _isLoading = false;
                }

                UpdateKeystrokeCustomCoordsLabel();
                _onSettingsChanged();
            }
        }
        finally
        {
            if (wasVisible)
            {
                Show();
                Activate();
            }
        }
    }

    private void PopulateDisplayTargets()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            ComboVideoDisplayTarget.Items.Clear();
            var monitors = ScreenCaptureService.ListDisplayMonitors();
            string saved = _settings.VideoTargetDisplay ?? "";
            ComboBoxItem? match = null;

            foreach (var mon in monitors)
            {
                string label = string.Format(_loc["VideoMonitorLabel"], mon.Index);
                string primarySuffix = mon.IsPrimary ? $" ({_loc["VideoMonitorPrimaryTag"]})" : "";
                string displayText = $"{label}{primarySuffix} — {mon.PhysicalBounds.Width}×{mon.PhysicalBounds.Height}";
                string tag = mon.IsPrimary ? "" : mon.DeviceName;
                var item = new ComboBoxItem { Content = displayText, Tag = tag };
                ComboVideoDisplayTarget.Items.Add(item);

                if ((mon.IsPrimary && string.IsNullOrEmpty(saved)) ||
                    string.Equals(mon.DeviceName, saved, StringComparison.OrdinalIgnoreCase))
                {
                    match = item;
                }
            }

            var allItem = new ComboBoxItem { Content = _loc["VideoModeAllMonitors"], Tag = "ALL" };
            ComboVideoDisplayTarget.Items.Add(allItem);
            if (string.Equals(saved, "ALL", StringComparison.OrdinalIgnoreCase))
                match = allItem;

            ComboVideoDisplayTarget.SelectedItem = match ?? (ComboVideoDisplayTarget.Items.Count > 0 ? ComboVideoDisplayTarget.Items[0] : null);
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private void PopulateWindowTargets()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            ComboVideoTargetWindow.Items.Clear();
            var pickItem = new ComboBoxItem
            {
                Content = _loc["VideoWindowPickOnStart"],
                Tag = new WindowTargetTag("", "")
            };
            ComboVideoTargetWindow.Items.Add(pickItem);

            string savedProc = _settings.VideoTargetWindowProcess ?? "";
            string savedTitle = _settings.VideoTargetWindowTitle ?? "";
            ComboBoxItem? match = string.IsNullOrEmpty(savedProc) && string.IsNullOrEmpty(savedTitle) ? pickItem : null;

            var windows = WindowEnumerator.GetSelectableAppWindows();
            foreach (var w in windows)
            {
                string shortTitle = w.Title.Length > 48 ? w.Title[..48] + "…" : w.Title;
                string label = string.IsNullOrWhiteSpace(w.ProcessName)
                    ? shortTitle
                    : $"{shortTitle} ({w.ProcessName})";
                var item = new ComboBoxItem
                {
                    Content = label,
                    Tag = new WindowTargetTag(w.ProcessName, w.Title)
                };
                ComboVideoTargetWindow.Items.Add(item);

                if (match == null &&
                    !string.IsNullOrEmpty(savedProc) &&
                    w.ProcessName.Equals(savedProc, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(savedTitle) || w.Title.Equals(savedTitle, StringComparison.OrdinalIgnoreCase)))
                {
                    match = item;
                }
            }

            // Preserve user's saved target window even if that app isn't open right now
            if (match == null && (!string.IsNullOrEmpty(savedProc) || !string.IsNullOrEmpty(savedTitle)))
            {
                string fallbackTitle = string.IsNullOrEmpty(savedTitle) ? savedProc : savedTitle;
                if (fallbackTitle.Length > 48) fallbackTitle = fallbackTitle[..48] + "…";
                string label = string.IsNullOrEmpty(savedProc) ? fallbackTitle : $"{fallbackTitle} ({savedProc})";
                var savedItem = new ComboBoxItem
                {
                    Content = label,
                    Tag = new WindowTargetTag(savedProc, savedTitle)
                };
                ComboVideoTargetWindow.Items.Add(savedItem);
                match = savedItem;
            }

            ComboVideoTargetWindow.SelectedItem = match ?? pickItem;
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private void PopulateMicrophoneDevices()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            ComboVideoMicDevice.Items.Clear();
            var defItem = new ComboBoxItem
            {
                Content = _loc["VideoMicDefaultDevice"],
                Tag = ""
            };
            ComboVideoMicDevice.Items.Add(defItem);

            string savedId = _settings.VideoMicrophoneDeviceId ?? "";
            ComboBoxItem? match = string.IsNullOrEmpty(savedId) ? defItem : null;

            var mics = WasapiAudioRecorder.ListCaptureMicrophones();
            foreach (var mic in mics)
            {
                var item = new ComboBoxItem
                {
                    Content = mic.FriendlyName,
                    Tag = mic.Id
                };
                ComboVideoMicDevice.Items.Add(item);
                if (string.Equals(mic.Id, savedId, StringComparison.OrdinalIgnoreCase))
                    match = item;
            }

            // Preserve disconnected/saved microphone ID without silently wiping user choice
            if (match == null && !string.IsNullOrEmpty(savedId))
            {
                var savedItem = new ComboBoxItem
                {
                    Content = savedId,
                    Tag = savedId
                };
                ComboVideoMicDevice.Items.Add(savedItem);
                match = savedItem;
            }

            ComboVideoMicDevice.SelectedItem = match ?? defItem;
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private void BtnRefreshDisplays_Click(object sender, RoutedEventArgs e) => PopulateDisplayTargets();
    private void BtnRefreshWindows_Click(object sender, RoutedEventArgs e) => PopulateWindowTargets();
    private void BtnRefreshMics_Click(object sender, RoutedEventArgs e) => PopulateMicrophoneDevices();

    private void UpdateAdminModeUi()
    {
        bool isAdmin = ElevationService.IsRunningAsAdmin;
        BtnRestartAsAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        TxtAdminGameDesc.Text = isAdmin ? _loc["SettingsAdminGameActiveDesc"] : _loc["SettingsAdminGameDesc"];
        if (isAdmin && TryFindResource("SuccessBrush") is System.Windows.Media.Brush okBrush)
            TxtAdminGameDesc.Foreground = okBrush;
        else if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush secBrush)
            TxtAdminGameDesc.Foreground = secBrush;
    }

    private void LoadFromSettings()
    {
        _isLoading = true;
        try
        {
            _settings.EnsureHotkeysInitialized(migratedFromLegacy: false);
            _settings.EnsureDefaultsValid();

            SelectComboByTag(ComboLanguage, _settings.Language);
            SelectComboByTag(ComboTheme, _settings.Theme.ToString());
            ToggleSmoothScroll.IsChecked = _settings.SmoothScrolling;
            ToggleAnimations.IsChecked = _settings.EnableAnimations;
            ToggleRememberBounds.IsChecked = _settings.RememberWindowBounds;
            ToggleAutostart.IsChecked = _settings.StartWithWindows;
            ToggleTrayClose.IsChecked = _settings.MinimizeToTrayOnClose;

            TogglePrintScreen.IsChecked = _settings.CaptureOnPrintScreen;
            UpdateAdminModeUi();
            RefreshHotkeyButtons();
            ToggleAutoRedactPii.IsChecked = _settings.AutoRedactPersonalDataEnabled;
            ToggleLoupe.IsChecked = _settings.ShowMagnifierLoupe;
            SelectComboByTag(ComboPostCapture, _settings.PostCaptureBehavior.ToString());
            TxtToastDuration.Text = _settings.ToastDurationSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            UpdateToastDurationFeedback();
            ToggleHideWindow.IsChecked = _settings.HideWindowDuringCapture;

            ToggleAutoCopy.IsChecked = _settings.AutoCopyToClipboard;
            ToggleAutoCopyEdits.IsChecked = _settings.AutoCopyAfterEdits;
            ToggleAutoSave.IsChecked = _settings.AutoSaveScreenshots;
            TxtSaveFolder.Text = _settings.AutoSaveFolder;
            UpdateAutoSaveFolderState();

            var enabledFormats = _settings.GetEffectiveSaveFormats();
            foreach (var chip in FormatsChipsPanel.Children.OfType<ToggleButton>())
            {
                if (Enum.TryParse<SaveImageFormat>(chip.Tag?.ToString(), out var fmt))
                    chip.IsChecked = enabledFormats.Contains(fmt);
            }

            ToggleAutoCheckUpdates.IsChecked = _settings.AutoCheckUpdates;

            // Video settings
            SelectComboByTag(ComboVideoCaptureMode, _settings.VideoCaptureMode.ToString());
            PopulateDisplayTargets();
            PopulateWindowTargets();
            SelectComboByTag(ComboVideoBackend, _settings.VideoCaptureBackend.ToString());
            SelectComboByTag(ComboVideoStartDelay, _settings.VideoStartDelaySeconds.ToString());
            TxtVideoSaveFolder.Text = _settings.VideoSaveFolder;
            SelectComboByTag(ComboVideoFormat, _settings.VideoFormat.ToString());
            SelectComboByTag(ComboVideoFps, _settings.VideoFps.ToString());
            SelectComboByTag(ComboVideoQuality, _settings.VideoQuality.ToString());
            SelectComboByTag(ComboVideoPreset, _settings.VideoEncoderPreset.ToString());
            SelectComboByTag(ComboVideoAudioBitrate, _settings.VideoAudioBitrateKbps.ToString());
            ToggleVideoSysAudio.IsChecked = _settings.VideoRecordSystemAudio;
            ToggleVideoMic.IsChecked = _settings.VideoRecordMicrophone;
            PopulateMicrophoneDevices();
            ToggleVideoCursor.IsChecked = _settings.VideoDrawCursor;
            ToggleVideoShowFrame.IsChecked = _settings.VideoShowRecordingFrame;
            ToggleVideoFloatingBar.IsChecked = _settings.VideoShowFloatingBar;
            ToggleVideoOpenTrim.IsChecked = _settings.VideoOpenTrimAfterRecord;
            ToggleVideoHighlightClicks.IsChecked = _settings.VideoHighlightClicks;
            ToggleVideoShowKeystrokes.IsChecked = _settings.VideoShowKeystrokes;
            SelectComboByTag(ComboVideoKeystrokePos, _settings.VideoKeystrokePosition.ToString());
            ToggleVideoCopyClip.IsChecked = _settings.VideoCopyToClipboard;
            ToggleVideoShowStartToast.IsChecked = _settings.VideoShowStartToast;
            ToggleVideoShowToast.IsChecked = _settings.VideoShowToast;
            UpdateVideoAddonUi();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void RefreshHotkeyButtons()
    {
        string disabled = _loc["HotkeyNone"];
        string press = _loc["SettingsHotkeyPress"];

        SetHotkeyButtonState(BtnHkCapture, "Capture", _settings.CustomCaptureHotkey, disabled, press);
        SetHotkeyButtonState(BtnHkRepeat, "Repeat", _settings.CustomRepeatHotkey, disabled, press);
        SetHotkeyButtonState(BtnHkRuler, "Ruler", _settings.CustomRulerHotkey, disabled, press);
        SetHotkeyButtonState(BtnHkQr, "Qr", _settings.CustomQrHotkey, disabled, press);
        SetHotkeyButtonState(BtnHkVideo, "Video", _settings.CustomVideoHotkey, disabled, press);
    }

    private void SetHotkeyButtonState(WpfButton btn, string tag, HotkeyBinding? binding, string disabled, string pressText)
    {
        bool active = _recordingTarget == tag;
        btn.Content = active ? pressText : (binding?.FormatDisplay(disabled) ?? disabled);
        btn.Style = (Style)FindResource(active ? "AccentButtonStyle" : "FluentButtonStyle");
    }

    private WpfButton? GetButtonForTarget(string target) => target switch
    {
        "Capture" => BtnHkCapture,
        "Repeat" => BtnHkRepeat,
        "Ruler" => BtnHkRuler,
        "Qr" => BtnHkQr,
        "Video" => BtnHkVideo,
        _ => null
    };

    private void BtnRecordHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton btn || btn.Tag is not string target) return;

        if (_recordingTarget == target)
        {
            StopHotkeyRecording();
            return;
        }

        StopHotkeyRecording();
        _recordingTarget = target;
        RefreshHotkeyButtons();

        _keyboardHook.BeginRecording(
            onRecorded: captured =>
            {
                string t = target;
                _recordingTarget = null;
                AssignRecordedHotkey(t, captured);
                RefreshHotkeyButtons();
            },
            onModifiersChanged: (ctrl, alt, shift, win) =>
            {
                if (_recordingTarget != target) return;
                var activeBtn = GetButtonForTarget(target);
                if (activeBtn != null)
                    activeBtn.Content = HotkeyBinding.FormatModifiersPreview(ctrl, alt, shift, win, _loc["SettingsHotkeyPress"]);
            },
            onCancelled: () =>
            {
                _recordingTarget = null;
                RefreshHotkeyButtons();
            });
    }

    private void StopHotkeyRecording()
    {
        if (_recordingTarget == null) return;
        _recordingTarget = null;
        _keyboardHook.CancelRecording();
        RefreshHotkeyButtons();
    }

    private void AssignRecordedHotkey(string target, HotkeyBinding binding)
    {
        switch (target)
        {
            case "Capture": _settings.CustomCaptureHotkey = binding; break;
            case "Repeat": _settings.CustomRepeatHotkey = binding; break;
            case "Ruler": _settings.CustomRulerHotkey = binding; break;
            case "Qr": _settings.CustomQrHotkey = binding; break;
            case "Video": _settings.CustomVideoHotkey = binding; break;
        }
        _onSettingsChanged();
    }

    private void BtnClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string target) return;
        StopHotkeyRecording();
        AssignRecordedHotkey(target, new HotkeyBinding());
        RefreshHotkeyButtons();
    }

    private void BtnResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        StopHotkeyRecording();
        _settings.ResetHotkeysToDefault();
        _isLoading = true;
        try
        {
            TogglePrintScreen.IsChecked = _settings.CaptureOnPrintScreen;
            RefreshHotkeyButtons();
        }
        finally
        {
            _isLoading = false;
        }
        _onSettingsChanged();
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private static string GetSelectedTag(System.Windows.Controls.ComboBox combo)
    {
        return (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? string.Empty;
    }

    private void SettingsControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        var lang = GetSelectedTag(ComboLanguage);
        if (!string.IsNullOrEmpty(lang)) _settings.Language = lang;

        if (Enum.TryParse<AppThemePreference>(GetSelectedTag(ComboTheme), out var themePref))
            _settings.Theme = themePref;

        _settings.SmoothScrolling = ToggleSmoothScroll.IsChecked == true;
        _settings.EnableAnimations = ToggleAnimations.IsChecked == true;
        _settings.RememberWindowBounds = ToggleRememberBounds.IsChecked == true;
        _settings.StartWithWindows = ToggleAutostart.IsChecked == true;
        _settings.MinimizeToTrayOnClose = ToggleTrayClose.IsChecked == true;

        _settings.CaptureOnPrintScreen = TogglePrintScreen.IsChecked == true;
        _settings.AutoRedactPersonalDataEnabled = ToggleAutoRedactPii.IsChecked == true;
        _settings.ShowMagnifierLoupe = ToggleLoupe.IsChecked == true;
        if (Enum.TryParse<PostCaptureBehavior>(GetSelectedTag(ComboPostCapture), out var postCap))
            _settings.PostCaptureBehavior = postCap;
        _settings.HideWindowDuringCapture = ToggleHideWindow.IsChecked == true;

        _settings.AutoCopyToClipboard = ToggleAutoCopy.IsChecked == true;
        _settings.AutoCopyAfterEdits = ToggleAutoCopyEdits.IsChecked == true;
        _settings.AutoSaveScreenshots = ToggleAutoSave.IsChecked == true;
        UpdateAutoSaveFolderState();

        _settings.AutoCheckUpdates = ToggleAutoCheckUpdates.IsChecked == true;

        // Video settings
        if (Enum.TryParse<VideoCaptureMode>(GetSelectedTag(ComboVideoCaptureMode), out var vMode))
            _settings.VideoCaptureMode = vMode;
        if (ComboVideoDisplayTarget.SelectedItem is ComboBoxItem dispItem)
            _settings.VideoTargetDisplay = dispItem.Tag?.ToString() ?? "";
        if (ComboVideoTargetWindow.SelectedItem is ComboBoxItem winItem && winItem.Tag is WindowTargetTag wt)
        {
            _settings.VideoTargetWindowProcess = wt.ProcessName;
            _settings.VideoTargetWindowTitle = wt.Title;
        }
        if (Enum.TryParse<VideoCaptureBackend>(GetSelectedTag(ComboVideoBackend), out var vBackend))
            _settings.VideoCaptureBackend = vBackend;
        if (int.TryParse(GetSelectedTag(ComboVideoStartDelay), out int vDelay))
            _settings.VideoStartDelaySeconds = vDelay;
        if (Enum.TryParse<VideoOutputFormat>(GetSelectedTag(ComboVideoFormat), out var vFmt))
            _settings.VideoFormat = vFmt;
        if (int.TryParse(GetSelectedTag(ComboVideoFps), out int vFps))
            _settings.VideoFps = vFps;
        if (Enum.TryParse<VideoQuality>(GetSelectedTag(ComboVideoQuality), out var vQual))
            _settings.VideoQuality = vQual;
        if (Enum.TryParse<VideoEncoderPreset>(GetSelectedTag(ComboVideoPreset), out var vPreset))
            _settings.VideoEncoderPreset = vPreset;
        if (int.TryParse(GetSelectedTag(ComboVideoAudioBitrate), out int vAudioBitrate))
            _settings.VideoAudioBitrateKbps = vAudioBitrate;

        _settings.VideoRecordSystemAudio = ToggleVideoSysAudio.IsChecked == true;
        _settings.VideoRecordMicrophone = ToggleVideoMic.IsChecked == true;
        if (ComboVideoMicDevice.SelectedItem is ComboBoxItem micItem)
            _settings.VideoMicrophoneDeviceId = micItem.Tag?.ToString() ?? "";
        _settings.VideoDrawCursor = ToggleVideoCursor.IsChecked == true;
        _settings.VideoShowRecordingFrame = ToggleVideoShowFrame.IsChecked == true;
        _settings.VideoShowFloatingBar = ToggleVideoFloatingBar.IsChecked == true;
        _settings.VideoOpenTrimAfterRecord = ToggleVideoOpenTrim.IsChecked == true;
        _settings.VideoHighlightClicks = ToggleVideoHighlightClicks.IsChecked == true;
        _settings.VideoShowKeystrokes = ToggleVideoShowKeystrokes.IsChecked == true;
        if (Enum.TryParse<KeystrokeOverlayPosition>(GetSelectedTag(ComboVideoKeystrokePos), out var keyPos))
            _settings.VideoKeystrokePosition = keyPos;
        _settings.VideoCopyToClipboard = ToggleVideoCopyClip.IsChecked == true;
        _settings.VideoShowStartToast = ToggleVideoShowStartToast.IsChecked == true;
        _settings.VideoShowToast = ToggleVideoShowToast.IsChecked == true;
        UpdateVideoAudioGroupState();

        _onSettingsChanged();
    }

    private void UpdateToastDurationFeedback()
    {
        if (TxtToastDurationStatus == null || BtnToastDec == null || BtnToastInc == null) return;
        int sec = _settings.ToastDurationSeconds;
        BtnToastDec.IsEnabled = sec > 0;
        BtnToastInc.IsEnabled = sec < 120;

        if (sec <= 0)
        {
            TxtToastDurationStatus.Text = _loc["SettingsToastDisabledDesc"];
            if (TryFindResource("AccentBrush") is System.Windows.Media.Brush ab)
                TxtToastDurationStatus.Foreground = ab;
        }
        else
        {
            TxtToastDurationStatus.Text = _loc["SettingsToastDurationDesc"];
            if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush sb)
                TxtToastDurationStatus.Foreground = sb;
        }
    }

    private void SetToastDuration(int value)
    {
        int clamped = Math.Clamp(value, 0, 120);
        _settings.ToastDurationSeconds = clamped;
        _isLoading = true;
        try
        {
            TxtToastDuration.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            _isLoading = false;
        }
        UpdateToastDurationFeedback();
        _onSettingsChanged();
    }

    private void BtnToastDec_Click(object sender, RoutedEventArgs e) => SetToastDuration(_settings.ToastDurationSeconds - 1);
    private void BtnToastInc_Click(object sender, RoutedEventArgs e) => SetToastDuration(_settings.ToastDurationSeconds + 1);

    private void TxtToastDuration_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private void TxtToastDuration_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        string digits = new(TxtToastDuration.Text.Where(char.IsDigit).ToArray());
        if (digits != TxtToastDuration.Text)
        {
            _isLoading = true;
            TxtToastDuration.Text = digits;
            TxtToastDuration.CaretIndex = digits.Length;
            _isLoading = false;
        }

        if (int.TryParse(digits, out int val))
        {
            int clamped = Math.Clamp(val, 0, 120);
            _settings.ToastDurationSeconds = clamped;
            if (clamped != val)
            {
                _isLoading = true;
                TxtToastDuration.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
                TxtToastDuration.CaretIndex = TxtToastDuration.Text.Length;
                _isLoading = false;
            }
            UpdateToastDurationFeedback();
            _onSettingsChanged();
        }
    }

    private void TxtToastDuration_LostFocus(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtToastDuration.Text) || !int.TryParse(TxtToastDuration.Text, out int val))
            SetToastDuration(0);
        else
            SetToastDuration(val);
    }

    private void UpdateAutoSaveFolderState()
    {
        bool enabled = ToggleAutoSave.IsChecked == true;
        AutoSaveFolderCard.IsEnabled = enabled;
        AutoSaveFolderCard.Opacity = enabled ? 1.0 : 0.45;
    }

    private void FormatChip_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        var selected = new List<SaveImageFormat>();
        foreach (var chip in FormatsChipsPanel.Children.OfType<ToggleButton>())
        {
            if (chip.IsChecked == true && Enum.TryParse<SaveImageFormat>(chip.Tag?.ToString(), out var fmt))
                selected.Add(fmt);
        }

        if (selected.Count == 0 && sender is ToggleButton clicked)
        {
            clicked.IsChecked = true;
            if (Enum.TryParse<SaveImageFormat>(clicked.Tag?.ToString(), out var fmt))
                selected.Add(fmt);
        }

        _settings.EnabledSaveFormats = selected;
        _settings.DefaultSaveFormat = selected[0];
        _onSettingsChanged();
    }

    private void BtnResetLayout_Click(object sender, RoutedEventArgs e)
    {
        _onResetLayout();
        var work = SystemParameters.WorkArea;
        Width = Math.Min(800, work.Width - 40);
        Height = Math.Min(640, work.Height - 40);
        Left = work.Left + (work.Width - Width) * 0.5;
        Top = work.Top + (work.Height - Height) * 0.5;
        ResetFeedbackText.Text = $"✓ {_loc["SettingsResetDone"]}";
    }

    private void BtnResetAll_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            this,
            _loc["SettingsResetAllConfirm"],
            _loc["AppTitle"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        StopHotkeyRecording();
        _settings = _onResetAllSettings();
        LoadFromSettings();
        ResetFeedbackText.Text = $"✓ {_loc["SettingsResetDone"]}";
    }

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdates.IsEnabled = false;
        UpdateStatusText.Text = _loc["UpdateChecking"];
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.Update != null:
                    UpdateStatusText.Text = $"{_loc["UpdateAvailableShort"]}: v{result.Update.Version}";
                    _onUpdateAvailable(result.Update);
                    break;
                case UpdateCheckStatus.UpToDate:
                    UpdateStatusText.Text = _loc["UpdateUpToDate"];
                    break;
                case UpdateCheckStatus.NoReleases:
                    UpdateStatusText.Text = _loc["UpdateNoReleases"];
                    break;
                default:
                    UpdateStatusText.Text = $"{_loc["UpdateCheckError"]} ({result.ErrorMessage})";
                    break;
            }
        }
        finally
        {
            BtnCheckUpdates.IsEnabled = true;
        }
    }

    private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = _loc["DialogFolderTitle"],
            InitialDirectory = _settings.AutoSaveFolder,
            UseDescriptionForTitle = true
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _settings.AutoSaveFolder = dlg.SelectedPath;
            TxtSaveFolder.Text = dlg.SelectedPath;
            _onSettingsChanged();
        }
    }

    private void BtnBrowseVideoFolder_Click(object sender, RoutedEventArgs e)
    {
        string currentDir = string.IsNullOrWhiteSpace(_settings.VideoSaveFolder)
            ? AppSettings.GetDefaultVideosFolder()
            : _settings.VideoSaveFolder;
        try { Directory.CreateDirectory(currentDir); } catch { }

        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = _loc["SettingsVideoSaveFolder"],
            InitialDirectory = currentDir,
            UseDescriptionForTitle = true
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _settings.VideoSaveFolder = dlg.SelectedPath;
            TxtVideoSaveFolder.Text = dlg.SelectedPath;
            _onSettingsChanged();
        }
    }

    private void BtnOpenVideoFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = string.IsNullOrWhiteSpace(_settings.VideoSaveFolder)
                ? AppSettings.GetDefaultVideosFolder()
                : _settings.VideoSaveFolder;
            Directory.CreateDirectory(dir);
            Process.Start("explorer.exe", $"\"{dir}\"");
        }
        catch { }
    }

    private void BtnRemoveLegacyTask_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationService.TryRemoveLegacyTaskInteractive())
        {
            LegacyTaskBanner.Visibility = Visibility.Collapsed;
        }
    }

    private async void BtnVideoAddonDownload_Click(object sender, RoutedEventArgs e)
    {
        BtnVideoAddonDownload.IsEnabled = false;
        VideoAddonProgressPanel.Visibility = Visibility.Visible;
        VideoAddonProgressLabel.Text = _loc["VideoAddonResolving"];
        VideoAddonProgressPct.Text = "";
        VideoAddonProgressFill.Width = 0;

        _videoAddonCts?.Cancel();
        _videoAddonCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<VideoAddonDownloadProgress>(p =>
            {
                double trackW = Math.Max(40, VideoAddonProgressTrack.ActualWidth > 0 ? VideoAddonProgressTrack.ActualWidth : 480);
                if (p.Stage == "downloading")
                {
                    VideoAddonProgressFill.Width = trackW * (p.Percentage / 100.0);
                    VideoAddonProgressPct.Text = $"{(int)Math.Round(p.Percentage)}%";
                    VideoAddonProgressLabel.Text = p.TotalBytes > 0
                        ? $"{_loc["VideoAddonDownloading"]} ({p.BytesDownloaded / (1024.0 * 1024.0):0.0} / {p.TotalBytes / (1024.0 * 1024.0):0.0} MB)"
                        : _loc["VideoAddonDownloading"];
                }
                else if (p.Stage == "verifying")
                {
                    VideoAddonProgressFill.Width = trackW;
                    VideoAddonProgressPct.Text = "100%";
                    VideoAddonProgressLabel.Text = _loc["UpdateVerifying"];
                }
                else if (p.Stage == "extracting")
                {
                    VideoAddonProgressFill.Width = trackW;
                    VideoAddonProgressLabel.Text = _loc["VideoAddonExtracting"];
                }
            });

            await VideoAddonService.DownloadAndInstallAsync(progress, _videoAddonCts.Token);
            VideoAddonProgressPanel.Visibility = Visibility.Collapsed;
            UpdateVideoAddonUi();
        }
        catch (OperationCanceledException)
        {
            VideoAddonProgressPanel.Visibility = Visibility.Collapsed;
        }
        catch (UpdateVerificationException vex)
        {
            VideoAddonProgressLabel.Text = vex.Code == "CHECKSUM_MISSING"
                ? _loc["UpdateChecksumMissing"]
                : _loc["UpdateChecksumMismatch"];
        }
        catch (Exception ex)
        {
            VideoAddonProgressLabel.Text = ex.Message == "ADDON_NOT_FOUND"
                ? _loc["VideoAddonNotFound"]
                : $"{_loc["UpdateCheckError"]}: {ex.Message}";
        }
        finally
        {
            BtnVideoAddonDownload.IsEnabled = true;
        }
    }

    private void BtnVideoAddonRemove_Click(object sender, RoutedEventArgs e)
    {
        VideoAddonService.Uninstall();
        UpdateVideoAddonUi();
    }

    private void BtnRestartAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        _onRestartAsAdmin();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (_recordingTarget != null)
        {
            // Swallow key navigation while WH_KEYBOARD_LL is actively recording any key/combo
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
