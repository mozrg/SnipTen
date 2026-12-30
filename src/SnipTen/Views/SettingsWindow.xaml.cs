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
    private readonly Action? _onPreviewTrayMenu;
    private readonly Action<string>? _onExportSettings;
    private readonly Func<string, (bool Success, AppSettings Settings, string? Error)>? _onImportSettings;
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
        Action onRestartAsAdmin,
        Action? onPreviewTrayMenu = null,
        Action<string>? onExportSettings = null,
        Func<string, (bool Success, AppSettings Settings, string? Error)>? onImportSettings = null)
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
        _onPreviewTrayMenu = onPreviewTrayMenu;
        _onExportSettings = onExportSettings;
        _onImportSettings = onImportSettings;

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
            "tray" => NavTray,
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
        PageTray.Visibility = category == "Tray" ? Visibility.Visible : Visibility.Collapsed;
        PageUpdates.Visibility = category == "Updates" ? Visibility.Visible : Visibility.Collapsed;

        ContentScrollViewer.ScrollToVerticalOffset(0);
        if (!string.IsNullOrWhiteSpace(category))
        {
            _settings.LastSettingsTab = category;
            if (_boundsReady && _settings.RememberLastSettingsTab)
                _onSaveBoundsOnly();
        }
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
        UpdateFileNamePreview();
        UpdateWatermarkCustomCoordsLabel();
        UpdateLoupeHexSubPanels();
        UpdateShutterSoundSubPanel();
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
            ProbeAndShowDetectedGpuAsync();
        }
        else
        {
            TxtVideoAddonStatus.Text = _loc["VideoAddonStatusMissing"];
            if (TxtVideoGpuDetected != null) TxtVideoGpuDetected.Visibility = Visibility.Collapsed;
            if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush secBrush)
            {
                TxtVideoAddonStatus.Foreground = secBrush;
                NavVideoStatusDot.Fill = secBrush;
                NavVideoStatusDot.Opacity = 0.45;
            }
        }

        UpdateVideoAudioGroupState();
    }

    private async void ProbeAndShowDetectedGpuAsync()
    {
        if (TxtVideoGpuDetected == null) return;
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
        {
            TxtVideoGpuDetected.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var detected = await Task.Run(() => VideoRecordingService.DetectBestHardwareEncoder(ffmpegPath));
            if (!IsLoaded) return;
            string name = detected switch
            {
                VideoHardwareEncoder.Nvenc => "NVIDIA NVENC",
                VideoHardwareEncoder.Amf => "AMD AMF",
                VideoHardwareEncoder.Qsv => "Intel QuickSync",
                _ => _loc["VideoEncoderCpu"]
            };
            TxtVideoGpuDetected.Text = string.Format(_loc["VideoEncoderDetectedFmt"], name);
            TxtVideoGpuDetected.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void UpdateVideoAudioGroupState()
    {
        bool isGif = _settings.VideoFormat == VideoOutputFormat.Gif;
        VideoAudioSettingsGroup.IsEnabled = !isGif;
        VideoAudioSettingsGroup.Opacity = isGif ? 0.50 : 1.0;

        bool sysOn = !isGif && ToggleVideoSysAudio.IsChecked == true;
        if (VideoSysVolPanel != null)
        {
            VideoSysVolPanel.IsEnabled = sysOn;
            VideoSysVolPanel.Opacity = sysOn ? 1.0 : 0.48;
        }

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

        UpdateVideoQualityUi();
    }

    private void UpdateVideoQualityUi()
    {
        if (TxtVideoQualitySummary == null || VideoQualityAdvancedPanel == null) return;

        bool isGif = _settings.VideoFormat == VideoOutputFormat.Gif;
        bool isOriginal = _settings.VideoQuality == VideoQuality.Original;
        bool isCustom = _settings.VideoQuality == VideoQuality.Custom;

        VideoQualityAdvancedPanel.Visibility = !isGif && (isOriginal || isCustom)
            ? Visibility.Visible
            : Visibility.Collapsed;
        VideoCustomOnlyPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        VideoKeyframeRow.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;

        bool isQualityMode = _settings.VideoRateControlMode == VideoRateControlMode.QualityVbr;
        VideoCustomQpRow.Visibility = isQualityMode ? Visibility.Visible : Visibility.Collapsed;
        bool isLosslessCustom = isCustom && isQualityMode && _settings.VideoCustomQp == 0;
        VideoCustomBitrateRow.Visibility = !isLosslessCustom ? Visibility.Visible : Visibility.Collapsed;

        if (TxtVideoCustomBitrateLabel != null)
        {
            TxtVideoCustomBitrateLabel.Text = isQualityMode
                ? _loc["SettingsVideoCustomBitrateCap"]
                : _loc["SettingsVideoCustomBitrate"];
        }

        if (SliderVideoCustomBitrate != null)
        {
            bool prev = _isLoading;
            _isLoading = true;
            try
            {
                SliderVideoCustomBitrate.Minimum = isQualityMode ? 0 : 2;
                if (!isQualityMode && _settings.VideoCustomBitrateMbps < 2)
                    _settings.VideoCustomBitrateMbps = 25;
                SliderVideoCustomBitrate.Value = Math.Clamp(_settings.VideoCustomBitrateMbps, (int)SliderVideoCustomBitrate.Minimum, 150);
            }
            finally
            {
                _isLoading = prev;
            }
        }

        UpdateVideoCustomSliderLabels();

        // Update localized keyframe labels ("1 с" / "1 s")
        if (ComboVideoKeyframe != null)
        {
            foreach (ComboBoxItem item in ComboVideoKeyframe.Items)
            {
                if (item.Tag != null)
                    item.Content = string.Format(_loc["VideoKeyframeSecFmt"], item.Tag);
            }
        }

        var profile = VideoRecordingService.ResolveQualityProfile(
            1920, 1080, _settings.VideoFps, _settings.VideoQuality,
            _settings.VideoRateControlMode, _settings.VideoCustomQp, _settings.VideoCustomBitrateMbps,
            _settings.VideoChromaFormat, _settings.VideoColorRange, _settings.VideoKeyframeIntervalSeconds);

        if (TxtVideoChroma444Hint != null)
        {
            bool showCompatNote = !isGif && (profile.Chroma == VideoChromaFormat.Yuv444 || profile.IsLossless);
            TxtVideoChroma444Hint.Visibility = showCompatNote ? Visibility.Visible : Visibility.Collapsed;
        }

        if (isGif)
        {
            int gifFps = Math.Clamp(_settings.VideoFps, 10, 20);
            TxtVideoQualitySummary.Text = $"GIF • {gifFps} FPS";
            return;
        }

        string ratePart;
        if (profile.IsLossless)
        {
            ratePart = _loc["VideoSummaryLossless"];
        }
        else if (profile.RateControl == VideoRateControlMode.Cbr)
        {
            int mbps = (int)Math.Max(1, Math.Round(profile.TargetBitrateBps / 1_000_000.0));
            ratePart = $"CBR • {string.Format(_loc["VideoSummaryMbpsFmt"], mbps)}";
        }
        else if (profile.RateControl == VideoRateControlMode.Vbr)
        {
            int mbps = (int)Math.Max(1, Math.Round(profile.TargetBitrateBps / 1_000_000.0));
            ratePart = $"VBR • {string.Format(_loc["VideoSummaryMbpsFmt"], mbps)}";
        }
        else
        {
            string capPart = profile.MaxBitrateBps == 0
                ? _loc["VideoSummaryUncapped"]
                : string.Format(_loc["VideoSummaryPeakFmt"], (int)Math.Max(1, Math.Round(profile.MaxBitrateBps / 1_000_000.0)));
            ratePart = $"QP {profile.Qp} • {capPart}";
        }

        string chromaPart = profile.Chroma == VideoChromaFormat.Yuv444 ? "4:4:4" : "4:2:0";
        string rangePart = profile.ColorRange == VideoColorRange.Full
            ? _loc["VideoSummaryFullRange"]
            : _loc["VideoSummaryLimitedRange"];
        string keyPart = string.Format(_loc["VideoSummaryKeyframeFmt"], profile.KeyframeIntervalSeconds);

        TxtVideoQualitySummary.Text = $"{ratePart} • {chromaPart} • {rangePart} • {keyPart}";
    }

    private void UpdateVideoCustomSliderLabels()
    {
        if (TxtVideoCustomQpVal != null)
        {
            int qp = _settings.VideoCustomQp;
            TxtVideoCustomQpVal.Text = qp switch
            {
                0 => _loc["VideoQpLabelLossless"],
                <= 14 => string.Format(_loc["VideoQpLabelScreen"], qp),
                <= 20 => string.Format(_loc["VideoQpLabelVeryHigh"], qp),
                <= 26 => string.Format(_loc["VideoQpLabelHigh"], qp),
                <= 33 => string.Format(_loc["VideoQpLabelBalanced"], qp),
                _ => string.Format(_loc["VideoQpLabelCompact"], qp)
            };
        }

        if (TxtVideoCustomBitrateVal != null)
        {
            int mbps = _settings.VideoCustomBitrateMbps;
            bool isQualityMode = _settings.VideoRateControlMode == VideoRateControlMode.QualityVbr;
            if (isQualityMode && mbps <= 0)
            {
                TxtVideoCustomBitrateVal.Text = _loc["VideoBitrateAutoUncapped"];
            }
            else if (isQualityMode)
            {
                TxtVideoCustomBitrateVal.Text = string.Format(_loc["VideoBitrateCapMbpsFmt"], mbps);
            }
            else
            {
                int clamped = Math.Clamp(mbps <= 0 ? 25 : mbps, 2, 150);
                int mbPerMin = (int)Math.Round(clamped * 60.0 / 8.0);
                TxtVideoCustomBitrateVal.Text = string.Format(_loc["VideoBitrateMbpsFmt"], clamped, mbPerMin);
            }
        }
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
            ToggleRememberCaptureMode.IsChecked = _settings.RememberCaptureMode;
            ToggleRememberEditorTools.IsChecked = _settings.RememberEditorTools;
            ToggleRememberVideoOptions.IsChecked = _settings.RememberVideoEditorOptions;
            ToggleRememberSettingsTab.IsChecked = _settings.RememberLastSettingsTab;
            ToggleAutostart.IsChecked = _settings.StartWithWindows;
            ToggleTrayClose.IsChecked = _settings.MinimizeToTrayOnClose;

            TogglePrintScreen.IsChecked = _settings.CaptureOnPrintScreen;
            UpdateAdminModeUi();
            RefreshHotkeyButtons();
            ToggleAutoRedactPii.IsChecked = _settings.AutoRedactPersonalDataEnabled;
            ToggleLoupe.IsChecked = _settings.ShowMagnifierLoupe;
            SelectComboByTag(ComboLoupeZoom, CaptureOverlayWindow.SnapToValidLoupeGrid(_settings.LoupeGridSize).ToString());
            ToggleLoupeCrosshair.IsChecked = _settings.LoupeShowCrosshair;
            ToggleHexPicker.IsChecked = _settings.ShowHexColorPicker;
            SelectComboByTag(ComboColorFormat, _settings.ColorCopyFormat.ToString());
            SelectComboByTag(ComboLoupeTrigger, _settings.LoupeShowTrigger.ToString());
            ToggleLoupeCoords.IsChecked = _settings.LoupeShowCoordinates;
            ToggleLoupeHint.IsChecked = _settings.LoupeShowHint;
            UpdateLoupeHexSubPanels();

            SelectComboByTag(ComboScrollStep, _settings.ScrollStepNotches.ToString());
            SelectComboByTag(ComboScrollDelay, _settings.ScrollStepDelayMs.ToString());
            SelectComboByTag(ComboScrollMaxFrames, _settings.ScrollMaxFrames.ToString());
            SelectComboByTag(ComboScrollMaxHeight, _settings.ScrollMaxHeightPx.ToString());
            ToggleScrollAutoStop.IsChecked = _settings.ScrollAutoStopAtEnd;
            ToggleScrollSkipSticky.IsChecked = _settings.ScrollSkipStickyHeaders;

            SelectComboByTag(ComboPostCapture, _settings.PostCaptureBehavior.ToString());
            TxtToastDuration.Text = _settings.ToastDurationSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            UpdateToastDurationFeedback();
            ToggleHideWindow.IsChecked = _settings.HideWindowDuringCapture;
            ToggleGameDnd.IsChecked = _settings.GameDndMode;
            ToggleIncludeCursor.IsChecked = _settings.IncludeCursorInScreenshots;
            ToggleShutterSound.IsChecked = _settings.PlayShutterSound;
            SelectComboByTag(ComboShutterSound, _settings.ShutterSoundPreset.ToString());
            UpdateShutterSoundSubPanel();

            ToggleAutoCopy.IsChecked = _settings.AutoCopyToClipboard;
            ToggleAutoCopyEdits.IsChecked = _settings.AutoCopyAfterEdits;
            ToggleAutoSave.IsChecked = _settings.AutoSaveScreenshots;
            TxtSaveFolder.Text = _settings.AutoSaveFolder;
            UpdateAutoSaveFolderState();

            TxtFileNameTemplate.Text = _settings.FileNameTemplate ?? "";
            ToggleOrganizeYearMonth.IsChecked = _settings.OrganizeByYearMonth;
            UpdateFileNamePreview();

            ToggleWatermarkAuto.IsChecked = _settings.WatermarkAutoApply;
            TxtWatermarkText.Text = _settings.WatermarkText ?? "";
            TxtWatermarkLogo.Text = string.IsNullOrWhiteSpace(_settings.WatermarkImagePath)
                ? _loc["WatermarkLogoNone"]
                : Path.GetFileName(_settings.WatermarkImagePath);
            SelectComboByTag(ComboWatermarkPos, _settings.WatermarkPosition.ToString());
            UpdateWatermarkCustomCoordsLabel();
            SliderWatermarkOpacity.Value = Math.Clamp(_settings.WatermarkOpacity, 10, 100);
            TxtWatermarkOpacityVal.Text = $"{_settings.WatermarkOpacity}%";

            ToggleAutoCleanup.IsChecked = _settings.AutoCleanupEnabled;
            SelectComboByTag(ComboAutoCleanupDays, _settings.AutoCleanupDays.ToString());
            ToggleAutoCleanupRecycle.IsChecked = _settings.AutoCleanupUseRecycleBin;
            UpdateAutoCleanupState();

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
            ToggleVideoExcludeTitleBar.IsChecked = _settings.VideoExcludeWindowTitleBar;
            SelectComboByTag(ComboVideoBackend, _settings.VideoCaptureBackend.ToString());
            SelectComboByTag(ComboVideoStartDelay, _settings.VideoStartDelaySeconds.ToString());
            SelectComboByTag(ComboVideoAutoStop, _settings.VideoAutoStopMinutes.ToString());
            TxtVideoSaveFolder.Text = _settings.VideoSaveFolder;
            SelectComboByTag(ComboVideoFormat, _settings.VideoFormat.ToString());
            SelectComboByTag(ComboVideoFps, _settings.VideoFps.ToString());
            SelectComboByTag(ComboVideoQuality, _settings.VideoQuality.ToString());
            SelectComboByTag(ComboVideoRateControl, _settings.VideoRateControlMode.ToString());
            SliderVideoCustomQp.Value = Math.Clamp(_settings.VideoCustomQp, 0, 40);
            SliderVideoCustomBitrate.Value = Math.Clamp(_settings.VideoCustomBitrateMbps, 0, 150);
            SelectComboByTag(ComboVideoChroma, _settings.VideoChromaFormat.ToString());
            SelectComboByTag(ComboVideoColorRange, _settings.VideoColorRange.ToString());
            SelectComboByTag(ComboVideoKeyframe, _settings.VideoKeyframeIntervalSeconds.ToString());
            SelectComboByTag(ComboVideoHardwareEncoder, _settings.VideoHardwareEncoder.ToString());
            SelectComboByTag(ComboVideoPreset, _settings.VideoEncoderPreset.ToString());
            SelectComboByTag(ComboVideoAudioBitrate, _settings.VideoAudioBitrateKbps.ToString());
            ToggleVideoSysAudio.IsChecked = _settings.VideoRecordSystemAudio;
            SliderVideoSysVol.Value = Math.Clamp(_settings.VideoSystemAudioVolumePercent, 10, 200);
            TxtVideoSysVolVal.Text = $"{_settings.VideoSystemAudioVolumePercent}%";
            ToggleVideoMic.IsChecked = _settings.VideoRecordMicrophone;
            SliderVideoMicVol.Value = Math.Clamp(_settings.VideoMicrophoneVolumePercent, 10, 200);
            TxtVideoMicVolVal.Text = $"{_settings.VideoMicrophoneVolumePercent}%";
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

            // Tray customization
            SelectComboByTag(ComboTrayLeftClick, _settings.TrayLeftClickAction.ToString());
            ToggleTrayShowHeader.IsChecked = _settings.TrayShowHeader;
            ToggleTrayCompact.IsChecked = _settings.TrayCompactMode;
            ToggleTrayItemNewSnip.IsChecked = _settings.TrayShowNewSnip;
            ToggleTrayItemScrolling.IsChecked = _settings.TrayShowScrolling;
            ToggleTrayItemRecordVideo.IsChecked = _settings.TrayShowRecordVideo;
            ToggleTrayItemRepeatLast.IsChecked = _settings.TrayShowRepeatLast;
            ToggleTrayItemRuler.IsChecked = _settings.TrayShowRuler;
            ToggleTrayItemQrScan.IsChecked = _settings.TrayShowQrScan;
            ToggleTrayItemDelay3.IsChecked = _settings.TrayShowDelay3;
            ToggleTrayItemDelay5.IsChecked = _settings.TrayShowDelay5;
            ToggleTrayItemHistory.IsChecked = _settings.TrayShowHistory;
            ToggleTrayItemOpenApp.IsChecked = _settings.TrayShowOpenApp;
            ToggleTrayItemOpenFolder.IsChecked = _settings.TrayShowOpenFolder;
            ToggleTrayItemRestartAdmin.IsChecked = _settings.TrayShowRestartAdmin;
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
        SetHotkeyButtonState(BtnHkVideoPause, "VideoPause", _settings.CustomVideoPauseHotkey, disabled, press);
        SetHotkeyButtonState(BtnHkScrolling, "Scrolling", _settings.CustomScrollingHotkey, disabled, press);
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
        "VideoPause" => BtnHkVideoPause,
        "Scrolling" => BtnHkScrolling,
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
            case "VideoPause": _settings.CustomVideoPauseHotkey = binding; break;
            case "Scrolling": _settings.CustomScrollingHotkey = binding; break;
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
        _settings.RememberCaptureMode = ToggleRememberCaptureMode.IsChecked == true;
        _settings.RememberEditorTools = ToggleRememberEditorTools.IsChecked == true;
        _settings.RememberVideoEditorOptions = ToggleRememberVideoOptions.IsChecked == true;
        _settings.RememberLastSettingsTab = ToggleRememberSettingsTab.IsChecked == true;
        _settings.StartWithWindows = ToggleAutostart.IsChecked == true;
        _settings.MinimizeToTrayOnClose = ToggleTrayClose.IsChecked == true;

        _settings.CaptureOnPrintScreen = TogglePrintScreen.IsChecked == true;
        _settings.AutoRedactPersonalDataEnabled = ToggleAutoRedactPii.IsChecked == true;
        _settings.ShowMagnifierLoupe = ToggleLoupe.IsChecked == true;
        if (int.TryParse(GetSelectedTag(ComboLoupeZoom), out int gridSz))
            _settings.LoupeGridSize = gridSz;
        _settings.LoupeShowCrosshair = ToggleLoupeCrosshair.IsChecked == true;
        _settings.ShowHexColorPicker = ToggleHexPicker.IsChecked == true;
        if (Enum.TryParse<ColorPickerFormat>(GetSelectedTag(ComboColorFormat), out var colorFmt))
            _settings.ColorCopyFormat = colorFmt;
        if (Enum.TryParse<LoupeDisplayTrigger>(GetSelectedTag(ComboLoupeTrigger), out var loupeTrig))
            _settings.LoupeShowTrigger = loupeTrig;
        _settings.LoupeShowCoordinates = ToggleLoupeCoords.IsChecked == true;
        _settings.LoupeShowHint = ToggleLoupeHint.IsChecked == true;
        UpdateLoupeHexSubPanels();

        if (int.TryParse(GetSelectedTag(ComboScrollStep), out int scrollStep))
            _settings.ScrollStepNotches = scrollStep;
        if (int.TryParse(GetSelectedTag(ComboScrollDelay), out int scrollDelay))
            _settings.ScrollStepDelayMs = scrollDelay;
        if (int.TryParse(GetSelectedTag(ComboScrollMaxFrames), out int scrollFrames))
            _settings.ScrollMaxFrames = scrollFrames;
        if (int.TryParse(GetSelectedTag(ComboScrollMaxHeight), out int scrollHeight))
            _settings.ScrollMaxHeightPx = scrollHeight;
        _settings.ScrollAutoStopAtEnd = ToggleScrollAutoStop.IsChecked == true;
        _settings.ScrollSkipStickyHeaders = ToggleScrollSkipSticky.IsChecked == true;

        if (Enum.TryParse<PostCaptureBehavior>(GetSelectedTag(ComboPostCapture), out var postCap))
            _settings.PostCaptureBehavior = postCap;
        _settings.HideWindowDuringCapture = ToggleHideWindow.IsChecked == true;
        _settings.GameDndMode = ToggleGameDnd.IsChecked == true;
        _settings.IncludeCursorInScreenshots = ToggleIncludeCursor.IsChecked == true;
        _settings.PlayShutterSound = ToggleShutterSound.IsChecked == true;
        if (Enum.TryParse<ShutterSoundPreset>(GetSelectedTag(ComboShutterSound), out var shutterPreset))
            _settings.ShutterSoundPreset = shutterPreset;
        UpdateShutterSoundSubPanel();

        _settings.AutoCopyToClipboard = ToggleAutoCopy.IsChecked == true;
        _settings.AutoCopyAfterEdits = ToggleAutoCopyEdits.IsChecked == true;
        _settings.AutoSaveScreenshots = ToggleAutoSave.IsChecked == true;
        _settings.OrganizeByYearMonth = ToggleOrganizeYearMonth.IsChecked == true;
        UpdateAutoSaveFolderState();
        UpdateFileNamePreview();

        _settings.WatermarkAutoApply = ToggleWatermarkAuto.IsChecked == true;
        if (Enum.TryParse<WatermarkPosition>(GetSelectedTag(ComboWatermarkPos), out var wmPos))
            _settings.WatermarkPosition = wmPos;
        UpdateWatermarkCustomCoordsLabel();

        _settings.AutoCleanupEnabled = ToggleAutoCleanup.IsChecked == true;
        if (int.TryParse(GetSelectedTag(ComboAutoCleanupDays), out int cleanDays))
            _settings.AutoCleanupDays = cleanDays;
        _settings.AutoCleanupUseRecycleBin = ToggleAutoCleanupRecycle.IsChecked == true;
        UpdateAutoCleanupState();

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
        _settings.VideoExcludeWindowTitleBar = ToggleVideoExcludeTitleBar.IsChecked == true;
        if (Enum.TryParse<VideoCaptureBackend>(GetSelectedTag(ComboVideoBackend), out var vBackend))
            _settings.VideoCaptureBackend = vBackend;
        if (int.TryParse(GetSelectedTag(ComboVideoStartDelay), out int vDelay))
            _settings.VideoStartDelaySeconds = vDelay;
        if (int.TryParse(GetSelectedTag(ComboVideoAutoStop), out int vAutoStop))
            _settings.VideoAutoStopMinutes = vAutoStop;
        if (Enum.TryParse<VideoOutputFormat>(GetSelectedTag(ComboVideoFormat), out var vFmt))
            _settings.VideoFormat = vFmt;
        if (int.TryParse(GetSelectedTag(ComboVideoFps), out int vFps))
            _settings.VideoFps = vFps;
        if (Enum.TryParse<VideoQuality>(GetSelectedTag(ComboVideoQuality), out var vQual))
            _settings.VideoQuality = vQual;
        if (Enum.TryParse<VideoRateControlMode>(GetSelectedTag(ComboVideoRateControl), out var vRc))
            _settings.VideoRateControlMode = vRc;
        if (Enum.TryParse<VideoChromaFormat>(GetSelectedTag(ComboVideoChroma), out var vChroma))
            _settings.VideoChromaFormat = vChroma;
        if (Enum.TryParse<VideoColorRange>(GetSelectedTag(ComboVideoColorRange), out var vRange))
            _settings.VideoColorRange = vRange;
        if (int.TryParse(GetSelectedTag(ComboVideoKeyframe), out int vKeySec))
            _settings.VideoKeyframeIntervalSeconds = vKeySec;
        if (Enum.TryParse<VideoHardwareEncoder>(GetSelectedTag(ComboVideoHardwareEncoder), out var vHwEnc))
            _settings.VideoHardwareEncoder = vHwEnc;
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

        // Tray customization
        if (Enum.TryParse<TrayLeftClickAction>(GetSelectedTag(ComboTrayLeftClick), out var trayClick))
            _settings.TrayLeftClickAction = trayClick;
        _settings.TrayShowHeader = ToggleTrayShowHeader.IsChecked == true;
        _settings.TrayCompactMode = ToggleTrayCompact.IsChecked == true;
        _settings.TrayShowNewSnip = ToggleTrayItemNewSnip.IsChecked == true;
        _settings.TrayShowScrolling = ToggleTrayItemScrolling.IsChecked == true;
        _settings.TrayShowRecordVideo = ToggleTrayItemRecordVideo.IsChecked == true;
        _settings.TrayShowRepeatLast = ToggleTrayItemRepeatLast.IsChecked == true;
        _settings.TrayShowRuler = ToggleTrayItemRuler.IsChecked == true;
        _settings.TrayShowQrScan = ToggleTrayItemQrScan.IsChecked == true;
        _settings.TrayShowDelay3 = ToggleTrayItemDelay3.IsChecked == true;
        _settings.TrayShowDelay5 = ToggleTrayItemDelay5.IsChecked == true;
        _settings.TrayShowHistory = ToggleTrayItemHistory.IsChecked == true;
        _settings.TrayShowOpenApp = ToggleTrayItemOpenApp.IsChecked == true;
        _settings.TrayShowOpenFolder = ToggleTrayItemOpenFolder.IsChecked == true;
        _settings.TrayShowRestartAdmin = ToggleTrayItemRestartAdmin.IsChecked == true;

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

    private void UpdateLoupeHexSubPanels()
    {
        if (LoupeOnlySubPanel == null || HexOnlySubPanel == null || LoupeHexSharedPanel == null) return;
        bool loupeOn = ToggleLoupe.IsChecked == true;
        bool hexOn = ToggleHexPicker.IsChecked == true;
        bool anyOn = loupeOn || hexOn;

        LoupeOnlySubPanel.IsEnabled = loupeOn;
        LoupeOnlySubPanel.Opacity = loupeOn ? 1.0 : 0.42;

        HexOnlySubPanel.IsEnabled = hexOn;
        HexOnlySubPanel.Opacity = hexOn ? 1.0 : 0.42;

        LoupeHexSharedPanel.IsEnabled = anyOn;
        LoupeHexSharedPanel.Opacity = anyOn ? 1.0 : 0.42;

        if (LoupeModePreviewIcon != null && TxtLoupeModeStatus != null && LoupeModeBothBadge != null)
        {
            string iconKey = CaptureOverlayWindow.ResolveLoupeToolbarIconKey(loupeOn, hexOn);
            if (TryFindResource(iconKey) is System.Windows.Media.Geometry geo)
                LoupeModePreviewIcon.Data = geo;

            LoupeModeBothBadge.Visibility = (loupeOn && hexOn) ? Visibility.Visible : Visibility.Collapsed;
            TxtLoupeModeStatus.Text = (loupeOn, hexOn) switch
            {
                (true, true) => _loc["LoupeModeBoth"],
                (true, false) => _loc["LoupeModeLoupeOnly"],
                (false, true) => _loc["LoupeModeHexOnly"],
                _ => _loc["LoupeModeOff"]
            };
        }
    }

    private void UpdateShutterSoundSubPanel()
    {
        if (ShutterSoundSubPanel == null || CustomShutterRow == null || TxtCustomShutterWav == null) return;
        bool on = ToggleShutterSound.IsChecked == true;
        ShutterSoundSubPanel.IsEnabled = on;
        ShutterSoundSubPanel.Opacity = on ? 1.0 : 0.42;

        bool isCustom = _settings.ShutterSoundPreset == ShutterSoundPreset.CustomFile;
        CustomShutterRow.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        TxtCustomShutterWav.Text = !string.IsNullOrWhiteSpace(_settings.CustomShutterSoundPath) && File.Exists(_settings.CustomShutterSoundPath)
            ? Path.GetFileName(_settings.CustomShutterSoundPath)
            : _loc["SettingsShutterCustomNone"];
    }

    private void BtnPreviewShutterSound_Click(object sender, RoutedEventArgs e)
    {
        ShutterSoundService.PlayPreview(_settings.ShutterSoundPreset, _settings.CustomShutterSoundPath);
    }

    private void BtnBrowseShutterWav_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _loc["SettingsShutterChooseWav"],
            Filter = "WAV (*.wav)|*.wav"
        };
        if (dlg.ShowDialog(this) == true && ShutterSoundService.IsValidCustomWav(dlg.FileName))
        {
            _settings.CustomShutterSoundPath = dlg.FileName;
            _settings.ShutterSoundPreset = ShutterSoundPreset.CustomFile;
            UpdateShutterSoundSubPanel();
            _onSettingsChanged();
            ShutterSoundService.PlayPreview(_settings.ShutterSoundPreset, _settings.CustomShutterSoundPath);
        }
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

    private void BtnPreviewTrayMenu_Click(object sender, RoutedEventArgs e)
    {
        _onPreviewTrayMenu?.Invoke();
    }

    private void BtnResetTray_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetTrayToDefault();
        LoadFromSettings();
        _onSettingsChanged();
    }

    private void UpdateFileNamePreview()
    {
        if (TxtFileNamePreview == null) return;
        string prefix = _settings.Language.Equals("en", StringComparison.OrdinalIgnoreCase) ? "Screenshot" : "Снимок экрана";
        string sample = FileOrganizationService.FormatFileName(
            _settings.FileNameTemplate, prefix, DateTime.Now, "Chrome", "Region", 1920, 1080);
        string sub = _settings.OrganizeByYearMonth ? $"{DateTime.Now:yyyy-MM}\\" : "";
        TxtFileNamePreview.Text = $"→ {sub}{sample}.png";
    }

    private void TxtFileNameTemplate_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        _settings.FileNameTemplate = TxtFileNameTemplate.Text;
        UpdateFileNamePreview();
        _onSettingsChanged();
    }

    private void TxtWatermarkText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        _settings.WatermarkText = TxtWatermarkText.Text;
        _onSettingsChanged();
    }

    private void BtnBrowseWatermarkLogo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _loc["SettingsWatermarkLogo"],
            Filter = "PNG / Image (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _settings.WatermarkImagePath = dlg.FileName;
            TxtWatermarkLogo.Text = Path.GetFileName(dlg.FileName);
            _onSettingsChanged();
        }
    }

    private void BtnClearWatermarkLogo_Click(object sender, RoutedEventArgs e)
    {
        _settings.WatermarkImagePath = "";
        TxtWatermarkLogo.Text = _loc["WatermarkLogoNone"];
        _onSettingsChanged();
    }

    private void SliderVideoCustomQp_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded) return;
        _settings.VideoCustomQp = Math.Clamp((int)Math.Round(e.NewValue), 0, 40);
        UpdateVideoQualityUi();
        _onSettingsChanged();
    }

    private void SliderVideoCustomBitrate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded) return;
        int raw = (int)Math.Round(e.NewValue);
        _settings.VideoCustomBitrateMbps = _settings.VideoRateControlMode == VideoRateControlMode.QualityVbr
            ? (raw <= 0 ? 0 : Math.Clamp(raw, 2, 150))
            : Math.Clamp(raw, 2, 150);
        UpdateVideoQualityUi();
        _onSettingsChanged();
    }

    private void SliderVideoSysVol_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded) return;
        int pct = (int)Math.Round(e.NewValue);
        _settings.VideoSystemAudioVolumePercent = Math.Clamp(pct, 10, 200);
        if (TxtVideoSysVolVal != null)
            TxtVideoSysVolVal.Text = $"{_settings.VideoSystemAudioVolumePercent}%";
        _onSettingsChanged();
    }

    private void SliderVideoMicVol_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded) return;
        int pct = (int)Math.Round(e.NewValue);
        _settings.VideoMicrophoneVolumePercent = Math.Clamp(pct, 10, 200);
        if (TxtVideoMicVolVal != null)
            TxtVideoMicVolVal.Text = $"{_settings.VideoMicrophoneVolumePercent}%";
        _onSettingsChanged();
    }

    private void SliderWatermarkOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded) return;
        int pct = (int)Math.Round(e.NewValue);
        _settings.WatermarkOpacity = Math.Clamp(pct, 10, 100);
        if (TxtWatermarkOpacityVal != null)
            TxtWatermarkOpacityVal.Text = $"{_settings.WatermarkOpacity}%";
        _onSettingsChanged();
    }

    private void UpdateWatermarkCustomCoordsLabel()
    {
        if (TxtWatermarkCustomCoords == null) return;
        if (_settings.WatermarkPosition == WatermarkPosition.Custom)
        {
            int px = (int)Math.Round(_settings.WatermarkCustomX * 100);
            int py = (int)Math.Round(_settings.WatermarkCustomY * 100);
            TxtWatermarkCustomCoords.Text = $"{_loc["KeyPosCustomSaved"]}: X {px}% • Y {py}%";
            if (TryFindResource("AccentBrush") is System.Windows.Media.Brush ab)
                TxtWatermarkCustomCoords.Foreground = ab;
        }
        else
        {
            TxtWatermarkCustomCoords.Text = _loc["WatermarkPickOnScreenHint"];
            if (TryFindResource("TextSecondaryBrush") is System.Windows.Media.Brush sb)
                TxtWatermarkCustomCoords.Foreground = sb;
        }
    }

    private void BtnPickWatermarkPos_Click(object sender, RoutedEventArgs e)
    {
        Int32Rect targetMon = ScreenCaptureService.GetPrimaryMonitorPhysicalRect();
        bool wasVisible = IsVisible;
        Hide();
        try
        {
            var picker = new KeystrokePositionPickerWindow(
                targetMon,
                _settings.WatermarkCustomX,
                _settings.WatermarkCustomY,
                _loc,
                previewText: string.IsNullOrWhiteSpace(_settings.WatermarkText) ? "SnipTen" : _settings.WatermarkText.Trim(),
                hintText: _loc["WatermarkPosPickerHint"],
                previewOpacity: Math.Clamp(_settings.WatermarkOpacity, 10, 100) / 100.0,
                previewLogoPath: _settings.WatermarkImagePath);

            if (picker.ShowDialog() == true)
            {
                _settings.WatermarkCustomX = picker.SelectedX;
                _settings.WatermarkCustomY = picker.SelectedY;
                _settings.WatermarkPosition = WatermarkPosition.Custom;

                _isLoading = true;
                try
                {
                    SelectComboByTag(ComboWatermarkPos, WatermarkPosition.Custom.ToString());
                }
                finally
                {
                    _isLoading = false;
                }

                UpdateWatermarkCustomCoordsLabel();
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

    private void UpdateAutoCleanupState()
    {
        if (AutoCleanupSubPanel == null) return;
        bool on = ToggleAutoCleanup.IsChecked == true;
        AutoCleanupSubPanel.IsEnabled = on;
        AutoCleanupSubPanel.Opacity = on ? 1.0 : 0.45;
    }

    private async void BtnRunCleanupNow_Click(object sender, RoutedEventArgs e)
    {
        BtnRunCleanupNow.IsEnabled = false;
        try
        {
            string shotDir = _settings.AutoSaveFolder;
            string vidDir = _settings.VideoSaveFolder;
            int days = _settings.AutoCleanupDays;
            bool recycle = _settings.AutoCleanupUseRecycleBin;
            var res = await Task.Run(() => FileOrganizationService.CleanupOldMediaFiles([shotDir, vidDir], days, recycle));
            double mb = res.FreedBytes / (1024.0 * 1024.0);
            TxtCleanupFeedback.Text = res.DeletedCount == 0
                ? _loc["CleanupNothingFound"]
                : string.Format(_loc["CleanupDeletedSummary"], res.DeletedCount, mb);
        }
        finally
        {
            BtnRunCleanupNow.IsEnabled = true;
        }
    }

    private void BtnExportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = _loc["SettingsExportBtn"],
            Filter = "JSON (*.json)|*.json",
            FileName = $"SnipTen-settings-{DateTime.Now:yyyy-MM-dd}.json",
            AddExtension = true
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _onExportSettings?.Invoke(dlg.FileName);
                TxtBackupFeedback.Text = $"✓ {_loc["SettingsExportDone"]}";
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void BtnImportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _loc["SettingsImportBtn"],
            Filter = "JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) == true && _onImportSettings != null)
        {
            var res = _onImportSettings(dlg.FileName);
            if (res.Success)
            {
                _settings = res.Settings;
                LoadFromSettings();
                TxtBackupFeedback.Text = $"✓ {_loc["SettingsImportDone"]}";
            }
            else
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"{_loc["SettingsImportError"]}: {res.Error}",
                    _loc["AppTitle"],
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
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
