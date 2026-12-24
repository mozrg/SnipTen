using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using WpfClipboard = System.Windows.Clipboard;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class OcrResultWindow : Window
{
    private readonly BitmapSource _image;
    private readonly AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action _saveSettings;
    private bool _initializing = true;

    public OcrResultWindow(
        BitmapSource image,
        AppSettings settings,
        LocalizationService loc,
        ThemeService theme,
        Action saveSettings)
    {
        InitializeComponent();
        _image = image;
        _settings = settings;
        _loc = loc;
        _saveSettings = saveSettings;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var langs = OcrService.GetAvailableLanguages();
        ComboLanguages.ItemsSource = langs;

        if (langs.Count == 0)
        {
            TxtRecognized.Text = _loc["OcrNoLanguages"];
            BtnCopyAll.IsEnabled = false;
            BtnRescan.IsEnabled = false;
            _initializing = false;
            return;
        }

        string defaultTag = OcrService.ChooseDefaultLanguageTag(_settings.OcrLanguageTag, _settings.Language);
        var match = langs.FirstOrDefault(l => l.Tag.Equals(defaultTag, StringComparison.OrdinalIgnoreCase)) ?? langs[0];
        ComboLanguages.SelectedItem = match;
        _initializing = false;

        await RunRecognitionAsync(match.Tag);
    }

    private async Task RunRecognitionAsync(string languageTag)
    {
        BtnRescan.IsEnabled = false;
        BtnCopyAll.IsEnabled = false;
        StatusText.Text = _loc["OcrScanning"];
        TxtRecognized.Text = string.Empty;

        var outcome = await OcrService.RecognizeAsync(_image, languageTag);

        BtnRescan.IsEnabled = true;

        if (!outcome.Success)
        {
            TxtRecognized.Text = outcome.ErrorMessage == "NO_LANGUAGES"
                ? _loc["OcrNoLanguages"]
                : $"{_loc["OcrNoText"]}\n({outcome.ErrorMessage})";
            StatusText.Text = string.Empty;
            return;
        }

        if (string.IsNullOrWhiteSpace(outcome.Text))
        {
            TxtRecognized.Text = _loc["OcrNoText"];
            StatusText.Text = string.Empty;
            return;
        }

        TxtRecognized.Text = outcome.Text;
        BtnCopyAll.IsEnabled = true;
        StatusText.Text = string.Empty;
        TxtRecognized.Focus();
    }

    private async void ComboLanguages_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_initializing || ComboLanguages.SelectedItem is not OcrLanguageOption opt) return;
        _settings.OcrLanguageTag = opt.Tag;
        _saveSettings();
        await RunRecognitionAsync(opt.Tag);
    }

    private async void BtnRescan_Click(object sender, RoutedEventArgs e)
    {
        if (ComboLanguages.SelectedItem is OcrLanguageOption opt)
            await RunRecognitionAsync(opt.Tag);
    }

    private void BtnCopyAll_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TxtRecognized.Text)) return;
        try
        {
            WpfClipboard.SetText(TxtRecognized.Text);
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
