using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SnipTen.Installer;

public enum SetupMode
{
    Install,
    Update,
    Uninstall
}

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    private readonly SetupMode _mode;
    private readonly int? _oldPid;
    private readonly bool _silent;
    private readonly InstallerHotkeyHook _hkHook;
    private string _targetDir;
    private string _saveFolder;
    private string _videoSaveFolder;
    private string _selectedLanguage = "ru";
    private int _installStep = 0; // 0 = Language, 1 = Install options, 2 = Pre-configuration
    private bool _isCompleted;
    private bool _isBusy;
    private PreConfigHotkey _hkCapture = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 };
    private PreConfigHotkey _hkRepeat = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };
    private PreConfigHotkey _hkScrolling = new() { Ctrl = true, Shift = true, VirtualKey = 0x4C };
    private PreConfigHotkey _hkVideo = new() { Ctrl = true, Shift = true, VirtualKey = 0x56 };
    private Dictionary<string, object?>? _importedBaseJson;
    private string? _recordingHkTarget;
    private bool _hasExistingSettings;
    private bool _userChangedLanguage;
    private bool _userChangedAutostart;
    private bool _userVisitedPreConfig;
    private bool _userChangedSmoothAnim;
    private readonly int? _previewStep;
    private readonly bool _previewMissingDotNet;

    public MainWindow(SetupMode mode, string? dirArg, int? oldPid, bool silent, int? previewStep = null, bool previewVideo = false, bool previewMissingDotNet = false)
    {
        InitializeComponent();
        _mode = mode;
        _oldPid = oldPid;
        _silent = silent;
        _previewStep = previewStep;
        _previewMissingDotNet = previewMissingDotNet;
        _hkHook = new InstallerHotkeyHook(Dispatcher);

        _targetDir = !string.IsNullOrWhiteSpace(dirArg)
            ? dirArg!
            : (InstallEngine.GetExistingInstallDir() ?? InstallEngine.DefaultInstallDir);

        TxtInstallDir.Text = _targetDir;
        VersionBadgeText.Text = $"v{InstallEngine.InstallerVersion}";

        var existingCfg = InstallEngine.LoadExistingAppSettings();
        _hasExistingSettings = existingCfg.HasExistingSettings;
        _saveFolder = existingCfg.AutoSaveFolder;
        _videoSaveFolder = existingCfg.VideoSaveFolder;
        _selectedLanguage = existingCfg.HasExistingSettings
            ? InstallerLocalization.Normalize(existingCfg.Language)
            : InstallerLocalization.Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

        ChkAutostart.IsChecked = existingCfg.StartWithWindows;
        ChkAutostart.Click += (_, _) => _userChangedAutostart = true;
        ChkSmoothAndAnim.Click += (_, _) => _userChangedSmoothAnim = true;
        if (previewVideo) ChkVideoAddon.IsChecked = true;

        ApplyPreConfigToUi(existingCfg);
        UpdateVideoSectionVisibility();
        SelectLanguageCard(_selectedLanguage);
        ApplyLanguageUi();

        SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch { }
        };

        Closed += (_, _) => _hkHook.Dispose();
        Deactivated += (_, _) => StopRecording();

        ConfigureForMode();
        Loaded += OnLoaded;
    }

    private string T(string key) => InstallerLocalization.Get(_selectedLanguage, key);

    private void SelectLanguageCard(string code)
    {
        foreach (var rb in LanguageCardsGrid.Children.OfType<System.Windows.Controls.RadioButton>())
            rb.IsChecked = string.Equals(rb.Tag?.ToString(), code, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyLanguageUi()
    {
        SubtitleText.Text = _mode switch
        {
            SetupMode.Update => T("SubtitleUpdate"),
            SetupMode.Uninstall => T("SubtitleUninstall"),
            _ => T("Subtitle")
        };

        string title = _mode switch
        {
            SetupMode.Update => T("TitleUpdate"),
            SetupMode.Uninstall => T("TitleUninstall"),
            _ => T("TitleInstall")
        };
        Title = title;
        TitleBarText.Text = title;

        TabStepLang.Content = T("TabLang");
        TabStepInstall.Content = T("TabInstall");
        TabStepConfig.Content = T("TabConfig");

        LblLangTitle.Text = T("LangTitle");
        LblLangDesc.Text = T("LangDesc");
        LblFolderTitle.Text = T("FolderTitle");
        BtnBrowse.Content = T("Browse");
        BtnFolderSave.Content = T("FolderBtn");
        LblDesktop.Text = T("DesktopShortcut");
        LblStartMenu.Text = T("StartMenuShortcut");
        LblAutostart.Text = T("Autostart");
        LblLaunch.Text = T("LaunchAfter");
        LblVideoAddon.Text = T("VideoAddonOpt");
        LblVideoAddonSub.Text = T("VideoAddonOptSub");
        LblStep1Hint.Text = T("Step1Hint");

        LblSecUi.Text = T("SecUi");
        LblTheme.Text = T("Theme");
        ItemThemeSys.Content = T("ThemeSys");
        ItemThemeDark.Content = T("ThemeDark");
        ItemThemeLight.Content = T("ThemeLight");
        LblTrayClick.Text = T("TrayClick");
        ItemTraySnip.Content = T("TrayClickSnip");
        ItemTrayMenu.Content = T("TrayClickMenu");
        ItemTrayApp.Content = T("TrayClickApp");
        ItemTrayVideo.Content = T("TrayClickVideo");
        ItemTrayHistory.Content = T("TrayClickHistory");
        LblMinTray.Text = T("MinTray");
        LblRememberBounds.Text = T("RememberBounds");
        LblRememberModes.Text = T("RememberModes");
        LblSmoothAnim.Text = T("SmoothAnim");

        LblPresetTitle.Text = T("PresetTitle");
        BtnPresetStandard.Content = T("PresetStandard");
        BtnPresetFast.Content = T("PresetFast");
        BtnPresetGaming.Content = T("PresetGaming");
        BtnImportJson.Content = T("ImportJsonBtn");

        LblSecCapture.Text = T("SecCapture");
        LblPostCapture.Text = T("PostCapture");
        ItemPostEditor.Content = T("PostEditor");
        ItemPostQuiet.Content = T("PostQuiet");
        LblToastTimer.Text = T("ToastTimer");
        LblToastSecUnit.Text = T("ToastSec");
        LblPrintScreen.Text = T("PrintScreen");
        LblHkCapture.Text = T("HkCapture");
        LblHkRepeat.Text = T("HkRepeat");
        LblHkScrolling.Text = T("HkScrolling");
        LblLoupe.Text = T("Loupe");
        LblHexPicker.Text = T("HexPicker");
        LblLoupeTrigger.Text = T("LoupeTrigger");
        ItemTriggerAlways.Content = T("LoupeTriggerAlways");
        ItemTriggerSelect.Content = T("LoupeTriggerSelecting");
        ItemTriggerManual.Content = T("LoupeTriggerManual");
        LblAutoRedact.Text = T("AutoRedact");
        LblGameDnd.Text = T("GameDnd");
        LblIncludeCursor.Text = T("IncludeCursor");
        LblShutterSound.Text = T("ShutterSound");

        LblSecVideo.Text = T("SecVideo");
        LblVideoFolder.Text = T("VideoFolder");
        BtnFolderVideo.Content = T("FolderBtn");
        LblVideoMode.Text = T("VideoMode");
        ItemVidRegion.Content = T("VideoModeRegion");
        ItemVidDisplay.Content = T("VideoModeDisplay");
        ItemVidWindow.Content = T("VideoModeWindow");
        LblVideoFormatFps.Text = T("VideoFormatFps");
        LblVideoSysAudio.Text = T("VideoSysAudio");
        LblVideoMic.Text = T("VideoMic");
        LblHkVideo.Text = T("HkVideo");

        LblSecSave.Text = T("SecSave");
        LblAutoCopy.Text = T("AutoCopy");
        LblAutoSave.Text = T("AutoSave");
        LblOrganizeMonth.Text = T("OrganizeMonth");
        LblFormats.Text = T("Formats");
        LblAutoUpdates.Text = T("AutoUpdates");

        LblUninstallTitle.Text = T("UninstallTitle");
        LblUninstallDesc.Text = T("UninstallDesc");
        LblCleanUninstall.Text = T("UninstallCleanData");
        LblCleanUninstallSub.Text = T("UninstallCleanDataSub");
        BtnDownloadDotNet.Content = T("RuntimeDownloadBtn");
        LblAutoInstallDotNet.Text = T("RuntimeAutoInstall");
        BtnCancel.Content = T("BtnCancel");

        RefreshSystemAndSpaceStatus();
        RefreshInstHotkeyButtons();
        if (_mode == SetupMode.Install && !_isBusy && !_isCompleted)
            UpdateFooterForStep();
    }

    private void LangCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string code)
        {
            _selectedLanguage = InstallerLocalization.Normalize(code);
            _userChangedLanguage = true;
            ApplyLanguageUi();
        }
    }

    private void ApplyPreConfigToUi(PreConfigSettings cfg)
    {
        SelectComboByTag(ComboTheme, cfg.Theme.ToString());
        SelectComboByTag(ComboTrayClick, cfg.TrayLeftClickAction.ToString());
        SelectComboByTag(ComboPostCapture, cfg.PostCaptureBehavior.ToString());
        SelectComboByTag(ComboLoupeTrigger, cfg.LoupeShowTrigger.ToString());
        SelectComboByTag(ComboVideoMode, cfg.VideoCaptureMode.ToString());
        SelectComboByTag(ComboVideoFormat, cfg.VideoFormat.ToString());
        SelectComboByTag(ComboVideoFps, cfg.VideoFps.ToString());

        _hkCapture = cfg.CustomCaptureHotkey;
        _hkRepeat = cfg.CustomRepeatHotkey;
        _hkScrolling = cfg.CustomScrollingHotkey;
        _hkVideo = cfg.CustomVideoHotkey;
        _saveFolder = cfg.AutoSaveFolder;
        _videoSaveFolder = cfg.VideoSaveFolder;

        TxtInstToastSec.Text = Net48Compat.Clamp(cfg.ToastDurationSeconds, 0, 120).ToString(CultureInfo.InvariantCulture);
        ChkMinimizeTray.IsChecked = cfg.MinimizeToTrayOnClose;
        ChkRememberBounds.IsChecked = cfg.RememberWindowBounds;
        ChkRememberModes.IsChecked = cfg.RememberModesAndTools;
        ChkSmoothAndAnim.IsChecked = cfg.SmoothScrolling && cfg.EnableAnimations;
        ChkPrintScreen.IsChecked = cfg.CaptureOnPrintScreen;
        ChkLoupe.IsChecked = cfg.ShowMagnifierLoupe;
        ChkHexPicker.IsChecked = cfg.ShowHexColorPicker;
        UpdateLoupeTriggerState();
        ChkAutoRedactPii.IsChecked = cfg.AutoRedactPersonalDataEnabled;
        ChkGameDnd.IsChecked = cfg.GameDndMode;
        ChkIncludeCursor.IsChecked = cfg.IncludeCursorInScreenshots;
        ChkShutterSound.IsChecked = cfg.PlayShutterSound;
        ChkAutoCopy.IsChecked = cfg.AutoCopyToClipboard;
        ChkAutoSave.IsChecked = cfg.AutoSaveScreenshots;
        ChkOrganizeYearMonth.IsChecked = cfg.OrganizeByYearMonth;
        ChkAutoUpdates.IsChecked = cfg.AutoCheckUpdates;
        ChkVideoSysAudio.IsChecked = cfg.VideoRecordSystemAudio;
        ChkVideoMic.IsChecked = cfg.VideoRecordMicrophone;

        TxtSaveFolder.Text = _saveFolder;
        TxtVideoSaveFolder.Text = _videoSaveFolder;
        SaveFolderRow.Visibility = cfg.AutoSaveScreenshots ? Visibility.Visible : Visibility.Collapsed;

        var selectedSet = cfg.EnabledSaveFormats.Count > 0 ? cfg.EnabledSaveFormats.ToHashSet() : [0];
        foreach (var chip in GetFormatChips())
        {
            if (int.TryParse(chip.Tag?.ToString(), out int code))
                chip.IsChecked = selectedSet.Contains(code);
        }
        RefreshInstHotkeyButtons();
    }

    private PreConfigSettings ReadPreConfigFromUi()
    {
        var formats = new List<int>();
        foreach (var chip in GetFormatChips())
        {
            if (chip.IsChecked == true && int.TryParse(chip.Tag?.ToString(), out int code))
                formats.Add(code);
        }
        if (formats.Count == 0) formats.Add(0);

        int toastSec = int.TryParse(TxtInstToastSec.Text.Trim(), out int parsedToast) ? Net48Compat.Clamp(parsedToast, 0, 120) : 5;
        bool smoothAndAnim = ChkSmoothAndAnim.IsChecked == true;
        return new PreConfigSettings
        {
            Language = _selectedLanguage,
            Theme = int.TryParse(GetSelectedComboTag(ComboTheme, "0"), out int th) ? th : 0,
            TrayLeftClickAction = int.TryParse(GetSelectedComboTag(ComboTrayClick, "0"), out int tc) ? tc : 0,
            PostCaptureBehavior = int.TryParse(GetSelectedComboTag(ComboPostCapture, "0"), out int pc) ? pc : 0,
            ToastDurationSeconds = toastSec,
            CaptureOnPrintScreen = ChkPrintScreen.IsChecked == true,
            CustomCaptureHotkey = _hkCapture,
            CustomRepeatHotkey = _hkRepeat,
            CustomScrollingHotkey = _hkScrolling,
            CustomVideoHotkey = _hkVideo,
            ShowMagnifierLoupe = ChkLoupe.IsChecked == true,
            ShowHexColorPicker = ChkHexPicker.IsChecked == true,
            LoupeShowTrigger = int.TryParse(GetSelectedComboTag(ComboLoupeTrigger, "0"), out int lt) ? lt : 0,
            AutoRedactPersonalDataEnabled = ChkAutoRedactPii.IsChecked == true,
            GameDndMode = ChkGameDnd.IsChecked == true,
            IncludeCursorInScreenshots = ChkIncludeCursor.IsChecked == true,
            PlayShutterSound = ChkShutterSound.IsChecked == true,
            AutoCopyToClipboard = ChkAutoCopy.IsChecked == true,
            AutoSaveScreenshots = ChkAutoSave.IsChecked == true,
            AutoSaveFolder = _saveFolder,
            OrganizeByYearMonth = ChkOrganizeYearMonth.IsChecked == true,
            EnabledSaveFormats = formats,
            SmoothScrolling = smoothAndAnim,
            EnableAnimations = smoothAndAnim,
            RememberWindowBounds = ChkRememberBounds.IsChecked == true,
            RememberModesAndTools = ChkRememberModes.IsChecked == true,
            MinimizeToTrayOnClose = ChkMinimizeTray.IsChecked == true,
            AutoCheckUpdates = ChkAutoUpdates.IsChecked == true,
            VideoSaveFolder = _videoSaveFolder,
            VideoCaptureMode = int.TryParse(GetSelectedComboTag(ComboVideoMode, "0"), out int vm) ? vm : 0,
            VideoFormat = int.TryParse(GetSelectedComboTag(ComboVideoFormat, "0"), out int vf) ? vf : 0,
            VideoFps = int.TryParse(GetSelectedComboTag(ComboVideoFps, "30"), out int fps) ? fps : 30,
            VideoRecordSystemAudio = ChkVideoSysAudio.IsChecked == true,
            VideoRecordMicrophone = ChkVideoMic.IsChecked == true,
            ImportedBaseJson = _importedBaseJson
        };
    }

    private IEnumerable<ToggleButton> GetFormatChips() =>
        FormatsPanel.Children.OfType<ToggleButton>();

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string GetSelectedComboTag(System.Windows.Controls.ComboBox combo, string fallback) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? fallback;

    private void ConfigureForMode()
    {
        switch (_mode)
        {
            case SetupMode.Uninstall:
                StepTabsBar.Visibility = Visibility.Collapsed;
                LanguageStepView.Visibility = Visibility.Collapsed;
                InstallOptionsView.Visibility = Visibility.Collapsed;
                PreConfigView.Visibility = Visibility.Collapsed;
                UninstallConfirmView.Visibility = Visibility.Visible;
                BtnSecondaryAction.Visibility = Visibility.Collapsed;
                BtnPrimary.Style = (Style)FindResource("DangerBtn");
                BtnPrimary.Content = T("BtnUninstall");
                Height = 408;
                break;

            case SetupMode.Update:
                StepTabsBar.Visibility = Visibility.Collapsed;
                LanguageStepView.Visibility = Visibility.Collapsed;
                InstallOptionsView.Visibility = Visibility.Collapsed;
                PreConfigView.Visibility = Visibility.Collapsed;
                ProgressView.Visibility = Visibility.Visible;
                BtnCancel.Visibility = Visibility.Collapsed;
                BtnSecondaryAction.Visibility = Visibility.Collapsed;
                BtnPrimary.IsEnabled = false;
                BtnPrimary.Content = T("TitleUpdate");
                Height = 320;
                break;

            default:
                SetInstallStep(_previewStep ?? 0);
                break;
        }
    }

    private void SetInstallStep(int step)
    {
        StopRecording();
        _installStep = Net48Compat.Clamp(step, 0, 2);
        if (_installStep == 2) _userVisitedPreConfig = true;
        TabStepLang.IsChecked = _installStep == 0;
        TabStepInstall.IsChecked = _installStep == 1;
        TabStepConfig.IsChecked = _installStep == 2;

        LanguageStepView.Visibility = _installStep == 0 ? Visibility.Visible : Visibility.Collapsed;
        InstallOptionsView.Visibility = _installStep == 1 ? Visibility.Visible : Visibility.Collapsed;
        PreConfigView.Visibility = _installStep == 2 ? Visibility.Visible : Visibility.Collapsed;

        UpdateFooterForStep();
    }

    private void UpdateFooterForStep()
    {
        if (_installStep == 0)
        {
            BtnSecondaryAction.Visibility = Visibility.Collapsed;
            BtnPrimary.Content = T("BtnNext");
        }
        else if (_installStep == 1)
        {
            BtnSecondaryAction.Visibility = Visibility.Visible;
            BtnSecondaryAction.Content = T("BtnQuickInstall");
            BtnPrimary.Content = T("BtnNextConfig");
        }
        else
        {
            BtnSecondaryAction.Visibility = Visibility.Visible;
            BtnSecondaryAction.Content = T("BtnBack");
            BtnPrimary.Content = T("BtnInstall");
        }
    }

    private void TabStep_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isCompleted) return;
        if (ReferenceEquals(sender, TabStepLang)) SetInstallStep(0);
        else if (ReferenceEquals(sender, TabStepInstall)) SetInstallStep(1);
        else SetInstallStep(2);
    }

    private void ChkAutoSave_Click(object sender, RoutedEventArgs e)
    {
        SaveFolderRow.Visibility = ChkAutoSave.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FormatChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton clicked && clicked.IsChecked != true)
        {
            bool anyChecked = GetFormatChips().Any(c => c.IsChecked == true);
            if (!anyChecked) clicked.IsChecked = true;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_mode == SetupMode.Update)
            await RunUpdateFlowAsync();
        else if (_mode == SetupMode.Uninstall && _silent)
        {
            await RunUninstallFlowAsync();
            Close();
        }
    }

    private void UpdateProgress(int percent, string status, string? detail = null)
    {
        ProgressStatusText.Text = status;
        ProgressPercentText.Text = $"{percent}%";
        double maxW = Math.Max(40, ActualWidth - 92);
        ProgressBarFill.Width = maxW * (Net48Compat.Clamp(percent, 0, 100) / 100.0);
        if (detail != null) ProgressDetailText.Text = detail;
    }

    private async void BtnSecondaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isCompleted || _mode != SetupMode.Install) return;

        if (_installStep == 1)
            await RunInstallFlowAsync();
        else if (_installStep == 2)
            SetInstallStep(1);
    }

    private async void BtnPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_isCompleted) { Close(); return; }

        if (_mode == SetupMode.Uninstall)
        {
            await RunUninstallFlowAsync();
            return;
        }

        if (_installStep < 2)
        {
            SetInstallStep(_installStep + 1);
            return;
        }

        await RunInstallFlowAsync();
    }

    private async Task RunInstallFlowAsync()
    {
        StopRecording();
        _isBusy = true;
        BtnPrimary.IsEnabled = false;
        BtnSecondaryAction.Visibility = Visibility.Collapsed;
        BtnCancel.IsEnabled = false;
        StepTabsBar.Visibility = Visibility.Collapsed;
        LanguageStepView.Visibility = Visibility.Collapsed;
        InstallOptionsView.Visibility = Visibility.Collapsed;
        PreConfigView.Visibility = Visibility.Collapsed;
        ProgressView.Visibility = Visibility.Visible;

        var opts = new InstallOptions
        {
            InstallDirectory = _targetDir,
            CreateDesktopShortcut = ChkDesktop.IsChecked == true,
            CreateStartMenuShortcut = ChkStartMenu.IsChecked == true,
            StartWithWindows = ChkAutostart.IsChecked == true,
            LaunchAfterInstall = ChkLaunch.IsChecked == true,
            InstallVideoAddon = ChkVideoAddon.IsChecked == true,
            AutoInstallDotNet8 = RowAutoInstallDotNet.Visibility == Visibility.Visible && ChkAutoInstallDotNet.IsChecked == true,
            PreserveExistingSettings = _hasExistingSettings && !_userVisitedPreConfig,
            LanguageWasChanged = _userChangedLanguage,
            AutostartWasChanged = _userChangedAutostart,
            SmoothAnimWasChanged = _userChangedSmoothAnim,
            AppConfig = ReadPreConfigFromUi()
        };

        try
        {
            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            await InstallEngine.InstallAsync(opts, progress);

            UpdateProgress(100, T("DoneTitle"), string.Format(T("DoneDetail"), opts.InstallDirectory));
            _isCompleted = true;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnPrimary.Content = T("BtnDone");
            BtnPrimary.IsEnabled = true;

            if (opts.LaunchAfterInstall)
                InstallEngine.LaunchApp(Path.Combine(opts.InstallDirectory, "SnipTen.exe"));
        }
        catch (Exception ex)
        {
            UpdateProgress(0, "Error", ex.Message);
            BtnCancel.IsEnabled = true;
            BtnPrimary.IsEnabled = true;
            BtnPrimary.Content = T("BtnRetry");
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task RunUpdateFlowAsync()
    {
        _isBusy = true;
        try
        {
            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            await InstallEngine.RunSilentUpdateAsync(_targetDir, _oldPid, progress);
            await Task.Delay(500);
            Close();
        }
        catch (Exception ex)
        {
            UpdateProgress(0, "Update error", ex.Message);
            BtnPrimary.IsEnabled = true;
            BtnPrimary.Content = T("BtnClose");
            _isCompleted = true;
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task RunUninstallFlowAsync()
    {
        _isBusy = true;
        BtnPrimary.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        UninstallConfirmView.Visibility = Visibility.Collapsed;
        ProgressView.Visibility = Visibility.Visible;

        try
        {
            string dirToRemove = InstallEngine.GetExistingInstallDir()
                ?? Path.GetDirectoryName(Net48Compat.CurrentExePath)
                ?? InstallEngine.DefaultInstallDir;

            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            bool cleanUserData = ChkCleanUninstall.IsChecked == true;
            await InstallEngine.UninstallAsync(dirToRemove, cleanUserData, progress);

            UpdateProgress(100, T("RemovedTitle"), T("RemovedDetail"));
            _isCompleted = true;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnPrimary.Style = (Style)FindResource("AccentBtn");
            BtnPrimary.Content = T("BtnClose");
            BtnPrimary.IsEnabled = true;
        }
        catch (Exception ex)
        {
            UpdateProgress(0, "Uninstall error", ex.Message);
            BtnCancel.IsEnabled = true;
            BtnPrimary.IsEnabled = true;
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = T("FolderTitle"),
            SelectedPath = Directory.Exists(_targetDir) ? _targetDir : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _targetDir = dlg.SelectedPath;
            TxtInstallDir.Text = _targetDir;
            RefreshSystemAndSpaceStatus();
        }
    }

    private void BtnBrowseSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = T("AutoSave"),
            SelectedPath = Directory.Exists(_saveFolder) ? _saveFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _saveFolder = dlg.SelectedPath;
            TxtSaveFolder.Text = _saveFolder;
        }
    }

    private void BtnBrowseVideoFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = T("VideoFolder"),
            SelectedPath = Directory.Exists(_videoSaveFolder) ? _videoSaveFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _videoSaveFolder = dlg.SelectedPath;
            TxtVideoSaveFolder.Text = _videoSaveFolder;
        }
    }

    private void ChkVideoAddon_Click(object sender, RoutedEventArgs e)
    {
        UpdateVideoSectionVisibility();
        RefreshSystemAndSpaceStatus();
    }

    private void UpdateVideoSectionVisibility()
    {
        if (VideoPreConfigSection != null)
            VideoPreConfigSection.Visibility = ChkVideoAddon.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChkLoupeOrHex_Click(object sender, RoutedEventArgs e) => UpdateLoupeTriggerState();

    private void UpdateLoupeTriggerState()
    {
        if (LoupeTriggerRow == null) return;
        bool any = ChkLoupe.IsChecked == true || ChkHexPicker.IsChecked == true;
        LoupeTriggerRow.IsEnabled = any;
        LoupeTriggerRow.Opacity = any ? 1.0 : 0.42;
    }

    private void ChkAutoInstallDotNet_Click(object sender, RoutedEventArgs e) => RefreshSystemAndSpaceStatus();

    private void RefreshSystemAndSpaceStatus()
    {
        if (TxtRuntimeStatus == null || TxtDiskSpace == null) return;

        var rt = _previewMissingDotNet
            ? new RuntimeCheckInfo(IsStandaloneBuild: false, HasDotNet8Desktop: false, DetectedVersion: "")
            : InstallEngine.CheckDotNet8DesktopRuntime();

        bool missingDotNet = !rt.IsStandaloneBuild && !rt.HasDotNet8Desktop;
        if (rt.IsStandaloneBuild)
        {
            TxtRuntimeStatus.Text = T("RuntimeBundled");
            TxtRuntimeStatus.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6C, 0xCB, 0x5F));
            BtnDownloadDotNet.Visibility = Visibility.Collapsed;
            RowAutoInstallDotNet.Visibility = Visibility.Collapsed;
        }
        else if (rt.HasDotNet8Desktop)
        {
            TxtRuntimeStatus.Text = string.Format(T("RuntimeOk"), rt.DetectedVersion);
            TxtRuntimeStatus.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6C, 0xCB, 0x5F));
            BtnDownloadDotNet.Visibility = Visibility.Collapsed;
            RowAutoInstallDotNet.Visibility = Visibility.Collapsed;
        }
        else
        {
            TxtRuntimeStatus.Text = T("RuntimeMissing");
            TxtRuntimeStatus.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xC8, 0x3D));
            BtnDownloadDotNet.Visibility = Visibility.Visible;
            RowAutoInstallDotNet.Visibility = Visibility.Visible;
        }

        bool willAutoInstallDotNet = missingDotNet && ChkAutoInstallDotNet.IsChecked == true;
        var disk = InstallEngine.GetDiskSpaceInfo(_targetDir, ChkVideoAddon.IsChecked == true, willAutoInstallDotNet);
        int reqMb = (int)Math.Ceiling(disk.RequiredBytes / (1024.0 * 1024.0));
        if (disk.FreeBytes >= 0)
        {
            string freeStr = disk.FreeBytes >= 1024L * 1024 * 1024
                ? $"{disk.FreeBytes / (1024.0 * 1024 * 1024):0.0} GB ({disk.DriveName})"
                : $"{disk.FreeBytes / (1024.0 * 1024):0} MB ({disk.DriveName})";

            if (disk.HasEnoughSpace)
            {
                TxtDiskSpace.Text = string.Format(T("DiskSpaceFmt"), reqMb, freeStr);
                TxtDiskSpace.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB0, 0xB0, 0xB0));
            }
            else
            {
                TxtDiskSpace.Text = string.Format(T("DiskSpaceLow"), freeStr, reqMb);
                TxtDiskSpace.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44));
            }
        }
        else
        {
            TxtDiskSpace.Text = $"~{reqMb} MB";
            TxtDiskSpace.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB0, 0xB0, 0xB0));
        }
    }

    private void BtnDownloadDotNet_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://dotnet.microsoft.com/en-us/download/dotnet/8.0",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void BtnPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string preset) return;
        _userVisitedPreConfig = true;
        switch (preset)
        {
            case "Fast":
                SelectComboByTag(ComboPostCapture, "1"); // QuietToast
                SetToastSec(3);
                ChkAutoCopy.IsChecked = true;
                ChkAutoSave.IsChecked = true;
                SaveFolderRow.Visibility = Visibility.Visible;
                ChkLoupe.IsChecked = true;
                ChkHexPicker.IsChecked = true;
                SelectComboByTag(ComboLoupeTrigger, "2"); // ManualOnly
                ChkGameDnd.IsChecked = false;
                ChkIncludeCursor.IsChecked = false;
                ChkShutterSound.IsChecked = false;
                break;

            case "Gaming":
                SelectComboByTag(ComboPostCapture, "1"); // QuietToast
                SetToastSec(0); // Disable popups during games
                ChkAutoCopy.IsChecked = true;
                ChkAutoSave.IsChecked = true;
                SaveFolderRow.Visibility = Visibility.Visible;
                ChkLoupe.IsChecked = false;
                ChkHexPicker.IsChecked = false;
                SelectComboByTag(ComboLoupeTrigger, "2");
                ChkGameDnd.IsChecked = true;
                ChkIncludeCursor.IsChecked = false;
                ChkShutterSound.IsChecked = false;
                break;

            default: // Standard
                SelectComboByTag(ComboPostCapture, "0"); // OpenEditor
                SetToastSec(5);
                ChkAutoCopy.IsChecked = true;
                ChkAutoSave.IsChecked = true;
                SaveFolderRow.Visibility = Visibility.Visible;
                ChkLoupe.IsChecked = true;
                ChkHexPicker.IsChecked = true;
                SelectComboByTag(ComboLoupeTrigger, "0"); // AlwaysOnCapture
                ChkGameDnd.IsChecked = false;
                ChkIncludeCursor.IsChecked = false;
                ChkShutterSound.IsChecked = false;
                break;
        }
        UpdateLoupeTriggerState();

        string label = preset switch
        {
            "Fast" => T("PresetFast"),
            "Gaming" => T("PresetGaming"),
            _ => T("PresetStandard")
        };
        TxtImportFeedback.Text = $"✓ {label}";
        TxtImportFeedback.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6C, 0xCB, 0x5F));
        TxtImportFeedback.Visibility = Visibility.Visible;
    }

    private void BtnImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("ImportJsonBtn"),
            Filter = "JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != true) return;

        if (InstallEngine.TryLoadSettingsFromJsonFile(dlg.FileName, out var loaded, out string? err))
        {
            _importedBaseJson = loaded.ImportedBaseJson;
            _userVisitedPreConfig = true;
            _selectedLanguage = InstallerLocalization.Normalize(loaded.Language);
            SelectLanguageCard(_selectedLanguage);
            ApplyPreConfigToUi(loaded);
            ApplyLanguageUi();

            TxtImportFeedback.Text = $"{T("ImportJsonOk")} ({Path.GetFileName(dlg.FileName)})";
            TxtImportFeedback.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6C, 0xCB, 0x5F));
            TxtImportFeedback.Visibility = Visibility.Visible;
        }
        else
        {
            TxtImportFeedback.Text = $"{T("ImportJsonErr")}: {err}";
            TxtImportFeedback.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44));
            TxtImportFeedback.Visibility = Visibility.Visible;
        }
    }

    private void SetToastSec(int val)
    {
        int clamped = Net48Compat.Clamp(val, 0, 120);
        TxtInstToastSec.Text = clamped.ToString(CultureInfo.InvariantCulture);
    }

    private void BtnInstToastDec_Click(object sender, RoutedEventArgs e)
    {
        int cur = int.TryParse(TxtInstToastSec.Text, out int v) ? v : 5;
        SetToastSec(cur - 1);
    }

    private void BtnInstToastInc_Click(object sender, RoutedEventArgs e)
    {
        int cur = int.TryParse(TxtInstToastSec.Text, out int v) ? v : 5;
        SetToastSec(cur + 1);
    }

    private void TxtInstToastSec_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private void TxtInstToastSec_LostFocus(object sender, RoutedEventArgs e)
    {
        int cur = int.TryParse(TxtInstToastSec.Text, out int v) ? v : 0;
        SetToastSec(cur);
    }

    private void RefreshInstHotkeyButtons()
    {
        string dis = T("HkDisabled");
        string press = T("HkPress");
        SetInstHotkeyBtn(BtnInstHkCapture, "Capture", _hkCapture, dis, press);
        SetInstHotkeyBtn(BtnInstHkRepeat, "Repeat", _hkRepeat, dis, press);
        SetInstHotkeyBtn(BtnInstHkScrolling, "Scrolling", _hkScrolling, dis, press);
        SetInstHotkeyBtn(BtnInstHkVideo, "Video", _hkVideo, dis, press);
    }

    private void SetInstHotkeyBtn(System.Windows.Controls.Button? btn, string tag, PreConfigHotkey hk, string dis, string press)
    {
        if (btn == null) return;
        btn.Content = _recordingHkTarget == tag ? press : (hk.VirtualKey > 0 ? hk.FormatDisplay() : dis);
        btn.Style = (Style)FindResource(_recordingHkTarget == tag ? "AccentBtn" : "SecondaryBtn");
    }

    private void StopRecording()
    {
        if (_recordingHkTarget == null) return;
        _recordingHkTarget = null;
        _hkHook.Stop();
        RefreshInstHotkeyButtons();
    }

    private void BtnInstRecordHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string target) return;
        if (_recordingHkTarget == target)
        {
            StopRecording();
            return;
        }

        StopRecording();
        _recordingHkTarget = target;
        RefreshInstHotkeyButtons();

        _hkHook.Start(
            onRecorded: hk =>
            {
                switch (target)
                {
                    case "Capture": _hkCapture = hk; break;
                    case "Repeat": _hkRepeat = hk; break;
                    case "Scrolling": _hkScrolling = hk; break;
                    case "Video": _hkVideo = hk; break;
                }
                _recordingHkTarget = null;
                RefreshInstHotkeyButtons();
            },
            onCancelled: () =>
            {
                _recordingHkTarget = null;
                RefreshInstHotkeyButtons();
            });
    }

    private void BtnInstClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string target) return;
        StopRecording();
        switch (target)
        {
            case "Capture": _hkCapture = new PreConfigHotkey(); break;
            case "Repeat": _hkRepeat = new PreConfigHotkey(); break;
            case "Scrolling": _hkScrolling = new PreConfigHotkey(); break;
            case "Video": _hkVideo = new PreConfigHotkey(); break;
        }
        RefreshInstHotkeyButtons();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) Close();
    }
}
