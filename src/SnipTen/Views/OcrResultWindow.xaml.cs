using System.Windows;
using System.Windows.Controls;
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
    private string _lastRecognizedLangTag = "auto";
    private CancellationTokenSource? _translateCts;

    private sealed record TargetLangDisplay(string Code, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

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
        Closed += (_, _) => _translateCts?.Cancel();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ToggleEnhance.IsChecked = _settings.OcrEnhanceContrast;

        var installed = OcrService.GetAvailableLanguages();
        var langOptions = new List<OcrLanguageOption>();
        if (installed.Count > 1)
        {
            langOptions.Add(new OcrLanguageOption(OcrService.AutoLanguageTag, _loc["OcrLanguageAuto"]));
        }
        langOptions.AddRange(installed);
        ComboLanguages.ItemsSource = langOptions;

        var targetItems = TranslationService.SupportedTargetLanguages
            .Select(l => new TargetLangDisplay(l.Code, l.GetDisplayName(_settings.Language)))
            .ToList();
        ComboTargetLang.ItemsSource = targetItems;
        ComboTargetLang.DisplayMemberPath = nameof(TargetLangDisplay.DisplayName);

        if (installed.Count == 0)
        {
            TxtRecognized.Text = _loc["OcrNoLanguages"];
            BtnCopyAll.IsEnabled = false;
            BtnCopyOriginal.IsEnabled = false;
            BtnRescan.IsEnabled = false;
            BtnTranslate.IsEnabled = false;
            _initializing = false;
            return;
        }

        string defaultTag = OcrService.ChooseDefaultLanguageTag(_settings.OcrLanguageTag, _settings.Language);
        var match = langOptions.FirstOrDefault(l => l.Tag.Equals(defaultTag, StringComparison.OrdinalIgnoreCase)) ?? langOptions[0];
        ComboLanguages.SelectedItem = match;

        SelectSmartTarget(defaultTag);
        _initializing = false;

        await RunRecognitionAsync(match.Tag);
    }

    private void SelectSmartTarget(string? sourceTag)
    {
        if (ComboTargetLang.ItemsSource is not IEnumerable<TargetLangDisplay> items) return;
        string targetCode = TranslationService.ChooseSmartTargetLanguage(_settings.TranslateTargetLanguage, sourceTag, _settings.Language);
        var match = items.FirstOrDefault(i => i.Code.Equals(targetCode, StringComparison.OrdinalIgnoreCase)) ?? items.First();
        ComboTargetLang.SelectedItem = match;
    }

    private async Task RunRecognitionAsync(string languageTag)
    {
        BtnRescan.IsEnabled = false;
        BtnCopyAll.IsEnabled = false;
        BtnCopyOriginal.IsEnabled = false;
        BtnTranslate.IsEnabled = false;
        StatusText.Text = _loc["OcrScanning"];
        OcrMetaText.Text = string.Empty;
        TxtRecognized.Text = string.Empty;

        bool enhance = ToggleEnhance.IsChecked == true;
        var outcome = await OcrService.RecognizeAsync(_image, languageTag, enhance);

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

        _lastRecognizedLangTag = outcome.UsedLanguageTag;
        TxtRecognized.Text = outcome.Text;
        BtnCopyAll.IsEnabled = true;
        BtnCopyOriginal.IsEnabled = true;
        BtnTranslate.IsEnabled = true;
        StatusText.Text = string.Empty;

        string langBadge = string.IsNullOrWhiteSpace(outcome.UsedLanguageDisplayName)
            ? outcome.UsedLanguageTag
            : outcome.UsedLanguageDisplayName;
        OcrMetaText.Text = $"{langBadge}  •  {outcome.Text.Length} {_loc["OcrCharsUnit"]}";

        // Auto-adjust default target language if user hasn't explicitly pinned a different one
        if (string.IsNullOrWhiteSpace(_settings.TranslateTargetLanguage))
        {
            _initializing = true;
            SelectSmartTarget(_lastRecognizedLangTag);
            _initializing = false;
        }

        TxtRecognized.Focus();
    }

    private async Task RunTranslationAsync()
    {
        string textToTranslate = TxtRecognized.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(textToTranslate)) return;
        if (ComboTargetLang.SelectedItem is not TargetLangDisplay target) return;

        _translateCts?.Cancel();
        _translateCts = new CancellationTokenSource();
        var token = _translateCts.Token;

        BtnTranslate.IsEnabled = false;
        BtnCopyTranslation.IsEnabled = false;
        StatusText.Text = _loc["OcrTranslating"];

        // Expand translation pane cleanly
        if (TranslationCard.Visibility != Visibility.Visible)
        {
            TranslationCard.Visibility = Visibility.Visible;
            TranslationPaneRow.Height = new GridLength(1, GridUnitType.Star);
        }
        TxtTranslated.Text = _loc["OcrTranslating"];

        string sourceForTranslate = ComboLanguages.SelectedItem is OcrLanguageOption selected &&
                                    !selected.Tag.Equals(OcrService.AutoLanguageTag, StringComparison.OrdinalIgnoreCase)
            ? selected.Tag
            : _lastRecognizedLangTag;

        var outcome = await TranslationService.TranslateAsync(textToTranslate, sourceForTranslate, target.Code, token);
        if (token.IsCancellationRequested) return;

        BtnTranslate.IsEnabled = true;

        if (!outcome.Success)
        {
            TxtTranslated.Text = $"{_loc["OcrTranslateError"]} ({outcome.ErrorMessage})";
            StatusText.Text = string.Empty;
            return;
        }

        TxtTranslated.Text = outcome.TranslatedText;
        BtnCopyTranslation.IsEnabled = true;

        string dirBadge = $"{TranslationService.GetLanguageShortLabel(outcome.DetectedSourceCode)} → {TranslationService.GetLanguageShortLabel(target.Code)}";
        TranslateDirectionText.Text = string.IsNullOrWhiteSpace(outcome.Provider)
            ? dirBadge
            : $"{dirBadge}  •  {outcome.Provider}";
        TranslatePairBadge.Text = dirBadge;
        StatusText.Text = $"✓ {_loc["OcrTranslatedDone"]}";
    }

    private async void ComboLanguages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ComboLanguages.SelectedItem is not OcrLanguageOption opt) return;
        _settings.OcrLanguageTag = opt.Tag;
        _saveSettings();
        await RunRecognitionAsync(opt.Tag);
    }

    private async void ToggleEnhance_Click(object sender, RoutedEventArgs e)
    {
        _settings.OcrEnhanceContrast = ToggleEnhance.IsChecked == true;
        _saveSettings();
        if (ComboLanguages.SelectedItem is OcrLanguageOption opt)
            await RunRecognitionAsync(opt.Tag);
    }

    private async void ComboTargetLang_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ComboTargetLang.SelectedItem is not TargetLangDisplay target) return;
        _settings.TranslateTargetLanguage = target.Code;
        _saveSettings();

        // If translation pane is already open, immediately re-translate into the newly picked language
        if (TranslationCard.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(TxtRecognized.Text))
            await RunTranslationAsync();
    }

    private async void BtnRescan_Click(object sender, RoutedEventArgs e)
    {
        if (ComboLanguages.SelectedItem is OcrLanguageOption opt)
            await RunRecognitionAsync(opt.Tag);
    }

    private async void BtnTranslate_Click(object sender, RoutedEventArgs e)
    {
        await RunTranslationAsync();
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

    private void BtnCopyTranslation_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TxtTranslated.Text)) return;
        try
        {
            WpfClipboard.SetText(TxtTranslated.Text);
            StatusText.Text = $"✓ {_loc["OcrTranslationCopied"]}";
        }
        catch { }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private async void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await RunTranslationAsync();
        }
    }
}
