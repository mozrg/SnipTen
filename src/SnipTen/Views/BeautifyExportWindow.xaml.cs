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
    private readonly double _previewScale;
    private readonly AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly Action _saveSettings;
    private readonly Action<BitmapSource> _applyToEditor;
    private bool _initializing = true;
    private int _selectedPresetIndex;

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

        // Downscale once for instant zero-lag GPU preview (full-res _source is used only on final Copy/Save/Apply!)
        int maxDim = Math.Max(source.PixelWidth, source.PixelHeight);
        _previewScale = maxDim > 960 ? 960.0 / maxDim : 1.0;
        BitmapSource previewBmp = _previewScale < 0.99
            ? ScreenCaptureService.NormalizeTo96DpiBgra32(new TransformedBitmap(source, new ScaleTransform(_previewScale, _previewScale)))
            : source;

        var imgBrush = new ImageBrush(previewBmp) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(imgBrush, BitmapScalingMode.HighQuality);
        imgBrush.Freeze();
        PreviewScreenshotRect.Fill = imgBrush;
        PreviewImageContainer.Width = previewBmp.PixelWidth;
        PreviewImageContainer.Height = previewBmp.PixelHeight;
        PreviewScreenshotRect.Width = previewBmp.PixelWidth;
        PreviewScreenshotRect.Height = previewBmp.PixelHeight;
        PreviewShadowBox.Width = previewBmp.PixelWidth;
        PreviewShadowBox.Height = previewBmp.PixelHeight;

        _selectedPresetIndex = Math.Clamp(settings.BeautifyPresetIndex, 0, BeautifyExportService.Presets.Count - 1);
        SliderPadding.Value = Math.Clamp(settings.BeautifyPadding, 0, 140);
        SliderRadius.Value = Math.Clamp(settings.BeautifyCornerRadius, 0, 36);
        SliderShadow.Value = Math.Clamp(settings.BeautifyShadowPercent, 0, 100);
        ComboAspect.SelectedIndex = Math.Clamp(settings.BeautifyAspectIndex, 0, 3);

        BuildPresetButtons();
        _initializing = false;
        UpdateLivePreview();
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
                ToolTip = _loc.CurrentLanguage == "ru" ? preset.NameRu : preset.NameEn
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
                UpdateLivePreview();
            };

            PresetsPanel.Children.Add(btn);
        }
    }

    private BeautifyOptions GetCurrentOptions() => new()
    {
        PresetIndex = _selectedPresetIndex,
        Padding = (int)Math.Round(SliderPadding.Value),
        CornerRadius = (int)Math.Round(SliderRadius.Value),
        ShadowOpacity = SliderShadow.Value / 100.0,
        AspectModeIndex = Math.Clamp(ComboAspect.SelectedIndex, 0, 3)
    };

    private void UpdateLivePreview()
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

        // Calculate exact full-res output size for the readout badge
        int outW = _source.PixelWidth + pad * 2;
        int outH = _source.PixelHeight + pad * 2;
        double? targetAspect = aspect switch
        {
            1 => 16.0 / 9.0,
            2 => 4.0 / 3.0,
            3 => 1.0,
            _ => null
        };
        if (targetAspect.HasValue)
        {
            double cur = (double)outW / outH;
            if (cur < targetAspect.Value) outW = (int)Math.Ceiling(outH * targetAspect.Value);
            else if (cur > targetAspect.Value) outH = (int)Math.Ceiling(outW / targetAspect.Value);
        }
        OutputSizeText.Text = $"{outW} × {outH} px";

        // Update lightweight GPU-native XAML properties (sub-millisecond, zero allocations!)
        PreviewStageRoot.Width = Math.Max(1, outW * _previewScale);
        PreviewStageRoot.Height = Math.Max(1, outH * _previewScale);

        var preset = BeautifyExportService.Presets[Math.Clamp(_selectedPresetIndex, 0, BeautifyExportService.Presets.Count - 1)];
        PreviewBackdrop.Background = preset.IsTransparent
            ? (TryFindResource("CheckerDarkBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Transparent)
            : preset.CreateBrush();

        double scaledRad = Math.Clamp(rad * _previewScale, 0, Math.Min(PreviewImageContainer.Width, PreviewImageContainer.Height) * 0.5);
        PreviewScreenshotRect.RadiusX = scaledRad;
        PreviewScreenshotRect.RadiusY = scaledRad;
        PreviewShadowBox.CornerRadius = new CornerRadius(scaledRad);

        if (shd <= 1)
        {
            PreviewShadowBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            PreviewShadowBox.Visibility = Visibility.Visible;
            PreviewDropShadow.Opacity = (shd / 100.0) * 0.65;
            PreviewDropShadow.ShadowDepth = Math.Clamp(pad * _previewScale * 0.22, 3, 20);
            PreviewDropShadow.BlurRadius = Math.Clamp(pad * _previewScale * 0.55, 10, 42);
        }
    }

    private void Control_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        UpdateLivePreview();
    }

    private void ComboAspect_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _saveSettings();
        UpdateLivePreview();
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        _saveSettings();
        var rendered = BeautifyExportService.RenderBeautified(_source, GetCurrentOptions());
        if (ImageExportService.CopyToClipboard(rendered))
        {
            StatusText.Text = $"✓ {_loc["StatusCopied"]}";
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        _saveSettings();
        var rendered = BeautifyExportService.RenderBeautified(_source, GetCurrentOptions());

        string prefix = _loc.CurrentLanguage == "ru" ? "Красивый снимок" : "SnipTen Export";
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
                ImageExportService.SaveToFile(rendered, dlg.FileName, fmt);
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
        _saveSettings();
        var rendered = BeautifyExportService.RenderBeautified(_source, GetCurrentOptions());
        _applyToEditor(rendered);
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
