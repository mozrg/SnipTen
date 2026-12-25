using System.Windows;
using SnipTen.Services;

namespace SnipTen.Views;

public partial class VideoAddonWindow : Window
{
    private readonly LocalizationService _loc;
    private CancellationTokenSource? _cts;
    private bool _downloading;

    public bool InstalledSuccessfully { get; private set; }

    public VideoAddonWindow(LocalizationService loc, ThemeService theme)
    {
        InitializeComponent();
        _loc = loc;
        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Closed += (_, _) => _cts?.Cancel();
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading) return;
        _downloading = true;
        BtnDownload.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        StatusText.Text = _loc["VideoAddonResolving"];
        PercentText.Text = "";
        ProgressFill.Width = 0;

        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<VideoAddonDownloadProgress>(p =>
            {
                double trackW = Math.Max(40, ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 420);
                switch (p.Stage)
                {
                    case "resolving":
                        StatusText.Text = _loc["VideoAddonResolving"];
                        PercentText.Text = "";
                        break;
                    case "downloading":
                        double pct = p.Percentage;
                        ProgressFill.Width = trackW * (pct / 100.0);
                        PercentText.Text = $"{(int)Math.Round(pct)}%";
                        if (p.TotalBytes > 0)
                        {
                            double mbDone = p.BytesDownloaded / (1024.0 * 1024.0);
                            double mbTot = p.TotalBytes / (1024.0 * 1024.0);
                            StatusText.Text = $"{_loc["VideoAddonDownloading"]} ({mbDone:0.0} / {mbTot:0.0} MB)";
                        }
                        else
                        {
                            StatusText.Text = _loc["VideoAddonDownloading"];
                        }
                        break;
                    case "verifying":
                        ProgressFill.Width = trackW;
                        PercentText.Text = "100%";
                        StatusText.Text = _loc["UpdateVerifying"];
                        break;
                    case "extracting":
                        ProgressFill.Width = trackW;
                        StatusText.Text = _loc["VideoAddonExtracting"];
                        break;
                    case "done":
                        ProgressFill.Width = trackW;
                        StatusText.Text = _loc["VideoAddonInstalled"];
                        break;
                }
            });

            await VideoAddonService.DownloadAndInstallAsync(progress, _cts.Token);
            InstalledSuccessfully = true;
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
        }
        catch (UpdateVerificationException vex)
        {
            ErrorText.Text = vex.Code == "CHECKSUM_MISSING"
                ? _loc["UpdateChecksumMissing"]
                : _loc["UpdateChecksumMismatch"];
            ErrorText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message == "ADDON_NOT_FOUND"
                ? _loc["VideoAddonNotFound"]
                : $"{_loc["UpdateCheckError"]}: {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            _downloading = false;
            BtnDownload.IsEnabled = true;
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        DialogResult = false;
        Close();
    }
}
