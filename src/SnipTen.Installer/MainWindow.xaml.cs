using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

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
    private string _selectedLanguage = "ru";
    private int _installStep = 0; // 0 = Language, 1 = Install options, 2 = Pre-configuration
    private bool _isCompleted;
    private bool _isBusy;
    private PreConfigHotkey _hkCapture = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 };
    private PreConfigHotkey _hkRepeat = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };
    private string? _recordingHkTarget;
    private bool _hasExistingSettings;
    private bool _userChangedLanguage;
    private bool _userChangedAutostart;
    private bool _userVisitedPreConfig;
    private bool _userChangedSmoothAnim;

    public MainWindow(SetupMode mode, string? dirArg, int? oldPid, bool silent)
    {
        InitializeComponent();
        _mode = mode;
        _oldPid = oldPid;
        _silent = silent;
        _hkHook = new InstallerHotkeyHook(Dispatcher);

        _targetDir = !string.IsNullOrWhiteSpace(dirArg)
            ? dirArg
            : (InstallEngine.GetExistingInstallDir() ?? InstallEngine.DefaultInstallDir);

        TxtInstallDir.Text = _targetDir;
        VersionBadgeText.Text = $"v{InstallEngine.InstallerVersion}";

        var existingCfg = InstallEngine.LoadExistingAppSettings();
        _hasExistingSettings = existingCfg.HasExistingSettings;
        _saveFolder = existingCfg.AutoSaveFolder;
        _selectedLanguage = existingCfg.HasExistingSettings
            ? InstallerLocalization.Normalize(existingCfg.Language)
            : InstallerLocalization.Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

        ChkAutostart.IsChecked = existingCfg.StartWithWindows;
        ChkAutostart.Click += (_, _) => _userChangedAutostart = true;
        ChkSmoothAndAnim.Click += (_, _) => _userChangedSmoothAnim = true;

        ApplyPreConfigToUi(existingCfg);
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
        LblMinTray.Text = T("MinTray");
        LblRememberBounds.Text = T("RememberBounds");
        LblSmoothAnim.Text = T("SmoothAnim");

        LblSecCapture.Text = T("SecCapture");
        LblPostCapture.Text = T("PostCapture");
        ItemPostEditor.Content = T("PostEditor");
        ItemPostQuick.Content = T("PostQuick");
        ItemPostQuiet.Content = T("PostQuiet");
        LblPrintScreen.Text = T("PrintScreen");
        LblHkCapture.Text = T("HkCapture");
        LblHkRepeat.Text = T("HkRepeat");
        LblLoupe.Text = T("Loupe");
        LblAutoRedact.Text = T("AutoRedact");

        LblSecSave.Text = T("SecSave");
        LblAutoCopy.Text = T("AutoCopy");
        LblAutoSave.Text = T("AutoSave");
        LblFormats.Text = T("Formats");
        LblAutoUpdates.Text = T("AutoUpdates");

        LblUninstallTitle.Text = T("UninstallTitle");
        LblUninstallDesc.Text = T("UninstallDesc");
        BtnCancel.Content = T("BtnCancel");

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
        SelectComboByTag(ComboPostCapture, cfg.PostCaptureBehavior.ToString());
        _hkCapture = cfg.CustomCaptureHotkey;
        _hkRepeat = cfg.CustomRepeatHotkey;

        ChkMinimizeTray.IsChecked = cfg.MinimizeToTrayOnClose;
        ChkRememberBounds.IsChecked = cfg.RememberWindowBounds;
        ChkSmoothAndAnim.IsChecked = cfg.SmoothScrolling && cfg.EnableAnimations;
        ChkPrintScreen.IsChecked = cfg.CaptureOnPrintScreen;
        ChkLoupe.IsChecked = cfg.ShowMagnifierLoupe;
        ChkAutoRedactPii.IsChecked = cfg.AutoRedactPersonalDataEnabled;
        ChkAutoCopy.IsChecked = cfg.AutoCopyToClipboard;
        ChkAutoSave.IsChecked = cfg.AutoSaveScreenshots;
        ChkAutoUpdates.IsChecked = cfg.AutoCheckUpdates;
        TxtSaveFolder.Text = _saveFolder;
        SaveFolderRow.Visibility = cfg.AutoSaveScreenshots ? Visibility.Visible : Visibility.Collapsed;

        var selectedSet = cfg.EnabledSaveFormats.Count > 0 ? cfg.EnabledSaveFormats.ToHashSet() : [0];
        foreach (var chip in GetFormatChips())
        {
            if (int.TryParse(chip.Tag?.ToString(), out int code))
                chip.IsChecked = selectedSet.Contains(code);
        }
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

        bool smoothAndAnim = ChkSmoothAndAnim.IsChecked == true;
        return new PreConfigSettings
        {
            Language = _selectedLanguage,
            Theme = int.TryParse(GetSelectedComboTag(ComboTheme, "0"), out int th) ? th : 0,
            PostCaptureBehavior = int.TryParse(GetSelectedComboTag(ComboPostCapture, "0"), out int pc) ? pc : 0,
            CaptureOnPrintScreen = ChkPrintScreen.IsChecked == true,
            CustomCaptureHotkey = _hkCapture,
            CustomRepeatHotkey = _hkRepeat,
            ShowMagnifierLoupe = ChkLoupe.IsChecked == true,
            AutoRedactPersonalDataEnabled = ChkAutoRedactPii.IsChecked == true,
            AutoCopyToClipboard = ChkAutoCopy.IsChecked == true,
            AutoSaveScreenshots = ChkAutoSave.IsChecked == true,
            AutoSaveFolder = _saveFolder,
            EnabledSaveFormats = formats,
            SmoothScrolling = smoothAndAnim,
            EnableAnimations = smoothAndAnim,
            RememberWindowBounds = ChkRememberBounds.IsChecked == true,
            MinimizeToTrayOnClose = ChkMinimizeTray.IsChecked == true,
            AutoCheckUpdates = ChkAutoUpdates.IsChecked == true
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
                Height = 340;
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
                SetInstallStep(0);
                break;
        }
    }

    private void SetInstallStep(int step)
    {
        StopRecording();
        _installStep = Math.Clamp(step, 0, 2);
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
        ProgressBarFill.Width = maxW * (Math.Clamp(percent, 0, 100) / 100.0);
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
                ?? Path.GetDirectoryName(Environment.ProcessPath)
                ?? InstallEngine.DefaultInstallDir;

            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            await InstallEngine.UninstallAsync(dirToRemove, progress);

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
            InitialDirectory = _targetDir,
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _targetDir = dlg.SelectedPath;
            TxtInstallDir.Text = _targetDir;
        }
    }

    private void BtnBrowseSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = T("AutoSave"),
            InitialDirectory = Directory.Exists(_saveFolder) ? _saveFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _saveFolder = dlg.SelectedPath;
            TxtSaveFolder.Text = _saveFolder;
        }
    }

    private void RefreshInstHotkeyButtons()
    {
        string dis = T("HkDisabled");
        string press = T("HkPress");
        BtnInstHkCapture.Content = _recordingHkTarget == "Capture" ? press : (_hkCapture.VirtualKey > 0 ? _hkCapture.FormatDisplay() : dis);
        BtnInstHkCapture.Style = (Style)FindResource(_recordingHkTarget == "Capture" ? "AccentBtn" : "SecondaryBtn");
        BtnInstHkRepeat.Content = _recordingHkTarget == "Repeat" ? press : (_hkRepeat.VirtualKey > 0 ? _hkRepeat.FormatDisplay() : dis);
        BtnInstHkRepeat.Style = (Style)FindResource(_recordingHkTarget == "Repeat" ? "AccentBtn" : "SecondaryBtn");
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
                if (target == "Capture") _hkCapture = hk;
                else _hkRepeat = hk;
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
        if (target == "Capture") _hkCapture = new PreConfigHotkey();
        else _hkRepeat = new PreConfigHotkey();
        RefreshInstHotkeyButtons();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) Close();
    }
}
