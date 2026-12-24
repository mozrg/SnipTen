using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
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
    private bool _isCompleted;
    private bool _isBusy;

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

    private void ConfigureForMode()
    {
        switch (_mode)
        {
            case SetupMode.Uninstall:
                Title = "Удаление SnipTen";
                TitleBarText.Text = "Удаление SnipTen";
                SubtitleText.Text = "Удаление установленной копии SnipTen";
                InstallOptionsView.Visibility = Visibility.Collapsed;
                UninstallConfirmView.Visibility = Visibility.Visible;
                BtnPrimary.Style = (Style)FindResource("DangerBtn");
                BtnPrimary.Content = "Удалить SnipTen";
                Height = 340;
                break;

            case SetupMode.Update:
                Title = "Обновление SnipTen";
                TitleBarText.Text = "Обновление SnipTen";
                SubtitleText.Text = "Устанавливается новая версия...";
                InstallOptionsView.Visibility = Visibility.Collapsed;
                ProgressView.Visibility = Visibility.Visible;
                BtnCancel.Visibility = Visibility.Collapsed;
                BtnPrimary.IsEnabled = false;
                BtnPrimary.Content = "Обновление...";
                Height = 320;
                break;

            default:
                Title = "Установка SnipTen";
                TitleBarText.Text = "Установка SnipTen";
                InstallOptionsView.Visibility = Visibility.Visible;
                break;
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

        await RunInstallFlowAsync();
    }

    private async Task RunInstallFlowAsync()
    {
        _isBusy = true;
        BtnPrimary.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        InstallOptionsView.Visibility = Visibility.Collapsed;
        ProgressView.Visibility = Visibility.Visible;

        var opts = new InstallOptions
        {
            InstallDirectory = _targetDir,
            CreateDesktopShortcut = ChkDesktop.IsChecked == true,
            CreateStartMenuShortcut = ChkStartMenu.IsChecked == true,
            StartWithWindows = ChkAutostart.IsChecked == true,
            LaunchAfterInstall = ChkLaunch.IsChecked == true
        };

        try
        {
            var progress = new Progress<(int Percent, string Status)>(p => UpdateProgress(p.Percent, p.Status));
            await InstallEngine.InstallAsync(opts, progress);

            UpdateProgress(100, "SnipTen успешно установлен!", $"Папка: {opts.InstallDirectory}\nНажмите PrintScreen в любой момент, чтобы сделать снимок экрана.");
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

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) Close();
    }
}
