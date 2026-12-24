using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SnipTen.Models;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class SettingsWindow : Window
{
    private AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly UpdateService _updateService;
    private readonly Action _onSettingsChanged;
    private readonly Action<UpdateInfo> _onUpdateAvailable;
    private readonly Action _onResetLayout;
    private readonly Func<AppSettings> _onResetAllSettings;
    private bool _isLoading;

    public SettingsWindow(
        AppSettings settings,
        LocalizationService loc,
        ThemeService theme,
        UpdateService updateService,
        Action onSettingsChanged,
        Action<UpdateInfo> onUpdateAvailable,
        Action onResetLayout,
        Func<AppSettings> onResetAllSettings)
    {
        InitializeComponent();
        _settings = settings;
        _loc = loc;
        _updateService = updateService;
        _onSettingsChanged = onSettingsChanged;
        _onUpdateAvailable = onUpdateAvailable;
        _onResetLayout = onResetLayout;
        _onResetAllSettings = onResetAllSettings;

        var logo = TrayIconService.GetCachedWpfAppIcon(64);
        Icon = logo;
        AboutLogoImage.Source = logo;
        VersionRun.Text = $" v{UpdateService.CurrentVersionString}";

        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _isLoading = true;
        try
        {
            SelectComboByTag(ComboLanguage, _settings.Language);
            SelectComboByTag(ComboTheme, _settings.Theme.ToString());
            ToggleSmoothScroll.IsChecked = _settings.SmoothScrolling;
            ToggleAnimations.IsChecked = _settings.EnableAnimations;
            ToggleRememberBounds.IsChecked = _settings.RememberWindowBounds;
            ToggleAutostart.IsChecked = _settings.StartWithWindows;
            ToggleTrayClose.IsChecked = _settings.MinimizeToTrayOnClose;

            TogglePrintScreen.IsChecked = _settings.CaptureOnPrintScreen;
            SelectComboByTag(ComboSecondaryHotkey, _settings.SecondaryHotkey.ToString());
            SelectComboByTag(ComboRepeatHotkey, _settings.RepeatRegionHotkey.ToString());
            ToggleLoupe.IsChecked = _settings.ShowMagnifierLoupe;
            SelectComboByTag(ComboPostCapture, _settings.PostCaptureBehavior.ToString());
            SelectComboByTag(ComboToastDuration, _settings.ToastDurationSeconds.ToString());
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
        }
        finally
        {
            _isLoading = false;
        }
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
        if (Enum.TryParse<SecondaryHotkeyOption>(GetSelectedTag(ComboSecondaryHotkey), out var hotkey))
            _settings.SecondaryHotkey = hotkey;
        if (Enum.TryParse<RepeatHotkeyOption>(GetSelectedTag(ComboRepeatHotkey), out var repeatHk))
            _settings.RepeatRegionHotkey = repeatHk;
        _settings.ShowMagnifierLoupe = ToggleLoupe.IsChecked == true;
        if (Enum.TryParse<PostCaptureBehavior>(GetSelectedTag(ComboPostCapture), out var postCap))
            _settings.PostCaptureBehavior = postCap;
        if (int.TryParse(GetSelectedTag(ComboToastDuration), out int toastSec))
            _settings.ToastDurationSeconds = toastSec;
        _settings.HideWindowDuringCapture = ToggleHideWindow.IsChecked == true;

        _settings.AutoCopyToClipboard = ToggleAutoCopy.IsChecked == true;
        _settings.AutoCopyAfterEdits = ToggleAutoCopyEdits.IsChecked == true;
        _settings.AutoSaveScreenshots = ToggleAutoSave.IsChecked == true;
        UpdateAutoSaveFolderState();

        _settings.AutoCheckUpdates = ToggleAutoCheckUpdates.IsChecked == true;

        _onSettingsChanged();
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

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
