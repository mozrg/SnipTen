using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    private string _targetDir;
    private string _saveFolder;
    private int _installStep = 1; // 1 = Install options, 2 = Pre-configuration
    private bool _isCompleted;
    private bool _isBusy;
    private PreConfigHotkey _hkCapture = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 };
    private PreConfigHotkey _hkRepeat = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };
    private string? _recordingHkTarget;

    public MainWindow(SetupMode mode, string? dirArg, int? oldPid, bool silent)
    {
        InitializeComponent();
        _mode = mode;
        _oldPid = oldPid;
        _silent = silent;

        _targetDir = !string.IsNullOrWhiteSpace(dirArg)
            ? dirArg
            : (InstallEngine.GetExistingInstallDir() ?? InstallEngine.DefaultInstallDir);

        TxtInstallDir.Text = _targetDir;
        VersionBadgeText.Text = $"v{InstallEngine.InstallerVersion}";

        var existingCfg = InstallEngine.LoadExistingAppSettings();
        _saveFolder = existingCfg.AutoSaveFolder;
        ApplyPreConfigToUi(existingCfg);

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

        ConfigureForMode();
        Loaded += OnLoaded;
    }

    private void ApplyPreConfigToUi(PreConfigSettings cfg)
    {
        SelectComboByTag(ComboLang, cfg.Language);
        SelectComboByTag(ComboTheme, cfg.Theme.ToString());
        SelectComboByTag(ComboPostCapture, cfg.PostCaptureBehavior.ToString());
        _hkCapture = cfg.CustomCaptureHotkey;
        _hkRepeat = cfg.CustomRepeatHotkey;
        RefreshInstHotkeyButtons();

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
            Language = GetSelectedComboTag(ComboLang, "ru"),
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
                Title = "Удаление SnipTen";
                TitleBarText.Text = "Удаление SnipTen";
                SubtitleText.Text = "Удаление установленной копии SnipTen";
                StepTabsBar.Visibility = Visibility.Collapsed;
                InstallOptionsView.Visibility = Visibility.Collapsed;
                PreConfigView.Visibility = Visibility.Collapsed;
                UninstallConfirmView.Visibility = Visibility.Visible;
                BtnSecondaryAction.Visibility = Visibility.Collapsed;
                BtnPrimary.Style = (Style)FindResource("DangerBtn");
                BtnPrimary.Content = "Удалить SnipTen";
                Height = 340;
                break;

            case SetupMode.Update:
                Title = "Обновление SnipTen";
                TitleBarText.Text = "Обновление SnipTen";
                SubtitleText.Text = "Устанавливается новая версия...";
                StepTabsBar.Visibility = Visibility.Collapsed;
                InstallOptionsView.Visibility = Visibility.Collapsed;
                PreConfigView.Visibility = Visibility.Collapsed;
                ProgressView.Visibility = Visibility.Visible;
                BtnCancel.Visibility = Visibility.Collapsed;
                BtnSecondaryAction.Visibility = Visibility.Collapsed;
                BtnPrimary.IsEnabled = false;
                BtnPrimary.Content = "Обновление...";
                Height = 320;
                break;

            default:
                Title = "Установка SnipTen";
                TitleBarText.Text = "Установка SnipTen";
                SetInstallStep(1);
                break;
        }
    }

    private void SetInstallStep(int step)
    {
        _installStep = step;
        TabStepInstall.IsChecked = step == 1;
        TabStepConfig.IsChecked = step == 2;
        InstallOptionsView.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        PreConfigView.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;

        if (step == 1)
        {
            BtnSecondaryAction.Content = "Установить сразу";
            BtnPrimary.Content = "Далее: Настройка";
        }
        else
        {
            BtnSecondaryAction.Content = "Назад";
            BtnPrimary.Content = "Установить SnipTen";
        }
    }

    private void TabStep_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isCompleted) return;
        SetInstallStep(ReferenceEquals(sender, TabStepConfig) ? 2 : 1);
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
            if (!anyChecked)
                clicked.IsChecked = true;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_mode == SetupMode.Update)
        {
            await RunUpdateFlowAsync();
        }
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
        if (detail != null)
            ProgressDetailText.Text = detail;
    }

    private async void BtnSecondaryAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isCompleted || _mode != SetupMode.Install) return;

        if (_installStep == 1)
        {
            await RunInstallFlowAsync();
        }
        else
        {
            SetInstallStep(1);
        }
    }

    private async void BtnPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_isCompleted)
        {
            Close();
            return;
        }

        if (_mode == SetupMode.Uninstall)
        {
            await RunUninstallFlowAsync();
            return;
        }

        if (_installStep == 1)
        {
            SetInstallStep(2);
            return;
        }

        await RunInstallFlowAsync();
    }

    private async Task RunInstallFlowAsync()
    {
        _isBusy = true;
        BtnPrimary.IsEnabled = false;
        BtnSecondaryAction.Visibility = Visibility.Collapsed;
        BtnCancel.IsEnabled = false;
        StepTabsBar.Visibility = Visibility.Collapsed;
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
            AppConfig = ReadPreConfigFromUi()
        };

        try
        {
            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            await InstallEngine.InstallAsync(opts, progress);

            UpdateProgress(100, "SnipTen успешно установлен и настроен!",
                $"Папка: {opts.InstallDirectory}\nВыбранные параметры уже применены. Нажмите PrintScreen в любой момент, чтобы сделать снимок.");
            _isCompleted = true;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnPrimary.Content = "Готово";
            BtnPrimary.IsEnabled = true;

            if (opts.LaunchAfterInstall)
            {
                InstallEngine.LaunchApp(Path.Combine(opts.InstallDirectory, "SnipTen.exe"));
            }
        }
        catch (Exception ex)
        {
            UpdateProgress(0, "Ошибка установки", ex.Message);
            BtnCancel.IsEnabled = true;
            BtnPrimary.IsEnabled = true;
            BtnPrimary.Content = "Повторить";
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
            UpdateProgress(0, "Не удалось завершить обновление", ex.Message);
            BtnPrimary.IsEnabled = true;
            BtnPrimary.Content = "Закрыть";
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

            UpdateProgress(100, "SnipTen успешно удалён", "Ярлыки и записи реестра очищены.");
            _isCompleted = true;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnPrimary.Style = (Style)FindResource("AccentBtn");
            BtnPrimary.Content = "Закрыть";
            BtnPrimary.IsEnabled = true;
        }
        catch (Exception ex)
        {
            UpdateProgress(0, "Ошибка удаления", ex.Message);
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
            Description = "Выберите папку для установки SnipTen",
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
            Description = "Выберите папку для автосохранения снимков",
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
        BtnInstHkCapture.Content = _recordingHkTarget == "Capture" ? "Нажмите клавиши..." : _hkCapture.FormatDisplay();
        BtnInstHkCapture.Style = (Style)FindResource(_recordingHkTarget == "Capture" ? "AccentBtn" : "SecondaryBtn");
        BtnInstHkRepeat.Content = _recordingHkTarget == "Repeat" ? "Нажмите клавиши..." : _hkRepeat.FormatDisplay();
        BtnInstHkRepeat.Style = (Style)FindResource(_recordingHkTarget == "Repeat" ? "AccentBtn" : "SecondaryBtn");
    }

    private void BtnInstRecordHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string target) return;
        _recordingHkTarget = _recordingHkTarget == target ? null : target;
        RefreshInstHotkeyButtons();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_recordingHkTarget == null) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _recordingHkTarget = null;
            RefreshInstHotkeyButtons();
            e.Handled = true;
            return;
        }

        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            var empty = new PreConfigHotkey();
            if (_recordingHkTarget == "Capture") _hkCapture = empty;
            else _hkRepeat = empty;
            _recordingHkTarget = null;
            RefreshInstHotkeyButtons();
            e.Handled = true;
            return;
        }

        bool isMod = key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.None;
        if (!isMod)
        {
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk > 0)
            {
                var binding = new PreConfigHotkey
                {
                    VirtualKey = vk,
                    Ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control),
                    Shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),
                    Alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt),
                    Win = Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)
                };
                if (_recordingHkTarget == "Capture") _hkCapture = binding;
                else _hkRepeat = binding;
                _recordingHkTarget = null;
                RefreshInstHotkeyButtons();
            }
        }
        e.Handled = true;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) Close();
    }
}
