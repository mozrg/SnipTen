using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using SnipTen.Services;
using WpfButton = System.Windows.Controls.Button;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class BeautifyExportWindow : Window
{
    private readonly BitmapSource _source;
    private readonly AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action _saveSettings;
    private readonly Action<BitmapSource> _applyToEditor;
    private bool _initializing = true;
    private int _selectedPresetIndex;
    private BitmapSource? _currentRendered;

    public BeautifyExportWindow(
        BitmapSource source,
        AppSettings settings,
        LocalizationService loc,
        ThemeService theme,
        Action saveSettings,
        Action<BitmapSource> applyToEditor)
    {
        InitializeComponent();
        _source = source;
        _settings = settings;
        _loc = loc;
        _saveSettings = saveSettings;
        _applyToEditor = applyToEditor;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);

        _selectedPresetIndex = Math.Clamp(settings.BeautifyPresetIndex, 0, BeautifyExportService.Presets.Count - 1);
        SliderPadding.Value = Math.Clamp(settings.BeautifyPadding, 0, 140);
        SliderRadius.Value = Math.Clamp(settings.BeautifyCornerRadius, 0, 36);
        SliderShadow.Value = Math.Clamp(settings.BeautifyShadowPercent, 0, 100);
        ComboAspect.SelectedIndex = Math.Clamp(settings.BeautifyAspectIndex, 0, 3);

        BuildPresetButtons();
        _initializing = false;
        RenderPreview();
    }

    private void BuildPresetButtons()
    {
        PresetsPanel.Children.Clear();
        var accent = TryFindResource("AccentBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.DeepSkyBlue;

        for (int i = 0; i < BeautifyExportService.Presets.Count; i++)
        {
            var preset = BeautifyExportService.Presets[i];
            int idx = i;
            bool isSelected = i == _selectedPresetIndex;

            var swatch = new Border
            {
                Width = 50,
                Height = 36,
                CornerRadius = new CornerRadius(7),
                Background = preset.IsTransparent
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x36, 0x36, 0x36))
                    : preset.CreateBrush(),
                BorderBrush = isSelected ? accent : new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(isSelected ? 2.5 : 1),
                ToolTip = _loc.CurrentLanguage == "en" ? preset.NameEn : preset.NameRu
            };

            if (preset.IsTransparent)
            {
                swatch.Child = new TextBlock
                {
                    Text = "PNG",
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            var btn = new WpfButton
            {
                Content = swatch,
                Margin = new Thickness(0, 0, 8, 8),
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null
            };
            var tpl = new ControlTemplate(typeof(WpfButton));
            var pres = new FrameworkElementFactory(typeof(ContentPresenter));
            tpl.VisualTree = pres;
            btn.Template = tpl;

            btn.Click += (_, _) =>
            {
                _selectedPresetIndex = idx;
                _settings.BeautifyPresetIndex = idx;
                _saveSettings();
                BuildPresetButtons();
                RenderPreview();
            };

            PresetsPanel.Children.Add(btn);
        }
    }

    private void RenderPreview()
    {
        if (_initializing) return;

        int pad = (int)Math.Round(SliderPadding.Value);
        int rad = (int)Math.Round(SliderRadius.Value);
        int shd = (int)Math.Round(SliderShadow.Value);
        int aspect = Math.Clamp(ComboAspect.SelectedIndex, 0, 3);

        PaddingValText.Text = $"{pad} px";
        RadiusValText.Text = $"{rad} px";
        ShadowValText.Text = $"{shd}%";

        _settings.BeautifyPadding = pad;
        _settings.BeautifyCornerRadius = rad;
        _settings.BeautifyShadowPercent = shd;
        _settings.BeautifyAspectIndex = aspect;

        var opts = new BeautifyOptions
        {
            PresetIndex = _selectedPresetIndex,
            Padding = pad,
            CornerRadius = rad,
            ShadowOpacity = shd / 100.0,
            AspectModeIndex = aspect
        };

        _currentRendered = BeautifyExportService.RenderBeautified(_source, opts);
        PreviewImage.Source = _currentRendered;
        OutputSizeText.Text = $"{_currentRendered.PixelWidth} × {_currentRendered.PixelHeight} px";
    }

    private void Control_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        RenderPreview();
    }

    private void ComboAspect_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _saveSettings();
        RenderPreview();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRendered == null) return;
        _saveSettings();
        if (ImageExportService.CopyToClipboard(_currentRendered))
        {
            StatusText.Text = $"✓ {_loc["StatusCopied"]}";
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRendered == null) return;
        _saveSettings();

        string prefix = _loc.CurrentLanguage == "en" ? "SnipTen Export" : "Красивый снимок";
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = _loc["DialogSaveTitle"],
            Filter = _loc["ImageFilter"],
            FileName = $"{prefix} {DateTime.Now:yyyy-MM-dd HHmmss}",
            InitialDirectory = Directory.Exists(_settings.AutoSaveFolder)
                ? _settings.AutoSaveFolder
                : AppSettings.GetDefaultScreenshotsFolder(),
            AddExtension = true
        };

        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                var fmt = ImageExportService.FormatFromExtension(dlg.FileName);
                ImageExportService.SaveToFile(_currentRendered, dlg.FileName, fmt);
                StatusText.Text = $"✓ {_loc["StatusSaved"]}";
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnApplyToEditor_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRendered == null) return;
        _saveSettings();
        _applyToEditor(_currentRendered);
        Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        _saveSettings();
        Close();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
