using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SnipTen.Services;
using WpfClipboard = System.Windows.Clipboard;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class QrResultWindow : Window
{
    private readonly BitmapSource _image;
    private readonly LocalizationService _loc;
    private QrDecodeOutcome? _outcome;

    public QrResultWindow(BitmapSource image, LocalizationService loc, ThemeService theme)
    {
        InitializeComponent();
        _image = image;
        _loc = loc;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        KindBadgeText.Text = _loc["QrScanning"];
        BtnCopy.IsEnabled = false;
        BtnOpenLink.Visibility = Visibility.Collapsed;

        _outcome = await QrCodeService.DecodeAsync(_image);

        if (!_outcome.Success)
        {
            KindBadgeText.Text = _loc["QrNotFoundBadge"];
            TxtDecoded.Text = _loc["QrNotFound"];
            return;
        }

        FormatBadgeText.Text = _outcome.FormatName;
        TxtDecoded.Text = _outcome.RawText;
        BtnCopy.IsEnabled = true;

        KindBadgeText.Text = _outcome.Kind switch
        {
            QrContentKind.Url => _loc["QrKindUrl"],
            QrContentKind.Wifi => "Wi-Fi",
            QrContentKind.Email => "Email",
            QrContentKind.Phone => _loc["QrKindPhone"],
            _ => _loc["QrKindText"]
        };

        if (!string.IsNullOrWhiteSpace(_outcome.ActionUrl))
        {
            BtnOpenLink.Visibility = Visibility.Visible;
        }

        if (_outcome.Kind == QrContentKind.Wifi)
        {
            WifiCard.Visibility = Visibility.Visible;
            TxtWifiSsid.Text = $"Wi-Fi: {_outcome.WifiSsid}";
            TxtWifiPass.Text = string.IsNullOrEmpty(_outcome.WifiPassword)
                ? "—"
                : $"{_loc["QrPasswordLabel"]}: {_outcome.WifiPassword}";
        }
    }

    private void BtnOpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_outcome?.ActionUrl)) return;
        if (!UpdateService.IsSafeExternalActionUrl(_outcome.ActionUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _outcome.ActionUrl,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtDecoded.Text)) return;
        try
        {
            WpfClipboard.SetText(TxtDecoded.Text);
            StatusText.Text = $"✓ {_loc["OcrCopied"]}";
        }
        catch { }
    }

    private void BtnCopyWifiPass_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_outcome?.WifiPassword)) return;
        try
        {
            WpfClipboard.SetText(_outcome.WifiPassword);
            StatusText.Text = $"✓ {_loc["OcrCopied"]}";
        }
        catch { }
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
