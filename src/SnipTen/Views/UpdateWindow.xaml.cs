using System.Diagnostics;
using System.Windows;
using SnipTen.Services;

namespace SnipTen.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateService _updateService;
    private readonly UpdateInfo _updateInfo;
    private readonly LocalizationService _loc;
    private readonly Action _exitApp;
    private CancellationTokenSource? _downloadCts;

    public UpdateWindow(
        UpdateService updateService,
        UpdateInfo updateInfo,
        LocalizationService loc,
        ThemeService theme,
        Action exitApp)
    {
        InitializeComponent();
        _updateService = updateService;
        _updateInfo = updateInfo;
        _loc = loc;
        _exitApp = exitApp;

        var icon = TrayIconService.GetCachedWpfAppIcon(64);
        Icon = icon;
        AppIconImage.Source = icon;
        HeroIconImage.Source = icon;

        VersionTransitionText.Text = $"v{UpdateService.CurrentVersionString}  →  v{updateInfo.Version.Major}.{updateInfo.Version.Minor}.{updateInfo.Version.Build}";
        RefreshLocalizedNotes();

        if (string.IsNullOrWhiteSpace(updateInfo.DownloadUrl))
        {
            BtnUpdateNow.Content = loc["UpdateOpenGitHub"];
        }

        _loc.LanguageChanged += RefreshLocalizedNotes;
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Closed += (_, _) =>
        {
            _loc.LanguageChanged -= RefreshLocalizedNotes;
            _downloadCts?.Cancel();
        };
    }

    private void RefreshLocalizedNotes()
    {
        string notes = _updateInfo.GetLocalizedNotes(_loc.CurrentLanguage);
        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(notes)
            ? _loc["UpdateNoNotes"]
            : notes;
    }

    private async void BtnUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_updateInfo.DownloadUrl))
        {
            OpenReleasePage();
            Close();
            return;
        }

        BtnUpdateNow.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadStatusText.Text = _loc["UpdateDownloading"];
        DownloadPercentText.Text = "0%";

        _downloadCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                double pct = p.Percentage;
                DownloadPercentText.Text = $"{(int)Math.Round(pct)}%";
                double maxW = Math.Max(10, ActualWidth - 46);
                ProgressFill.Width = maxW * (pct / 100.0);
                if (p.TotalBytes > 0)
                {
                    double mbDown = p.BytesDownloaded / (1024.0 * 1024.0);
                    double mbTotal = p.TotalBytes / (1024.0 * 1024.0);
                    DownloadStatusText.Text = pct >= 99.5
                        ? _loc["UpdateVerifying"]
                        : $"{_loc["UpdateDownloading"]} ({mbDown:0.0} / {mbTotal:0.0} MB)";
                }
            });

            string filePath = await _updateService.DownloadUpdateAsync(_updateInfo, progress, _downloadCts.Token);
            DownloadStatusText.Text = _loc["UpdateInstalling"];
            DownloadPercentText.Text = "100%";

            UpdateService.LaunchUpdateAndExit(filePath, _updateInfo, _exitApp);
        }
        catch (OperationCanceledException)
        {
            // Window closed
        }
        catch (UpdateVerificationException vex)
        {
            BtnUpdateNow.IsEnabled = true;
            DownloadStatusText.Text = vex.Code == "CHECKSUM_MISSING"
                ? _loc["UpdateChecksumMissing"]
                : _loc["UpdateChecksumMismatch"];
        }
        catch (Exception ex)
        {
            BtnUpdateNow.IsEnabled = true;
            DownloadStatusText.Text = $"{_loc["UpdateCheckError"]}: {ex.Message}";
        }
    }

    private void BtnOpenGitHub_Click(object sender, RoutedEventArgs e) => OpenReleasePage();

    private void OpenReleasePage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_updateInfo.ReleasePageUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private void BtnLater_Click(object sender, RoutedEventArgs e)
    {
        _downloadCts?.Cancel();
        Close();
    }
}
