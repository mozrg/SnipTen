using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SnipTen.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace SnipTen.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateService _updateService;
    private readonly UpdateInfo _updateInfo;
    private readonly LocalizationService _loc;
    private readonly ThemeService _theme;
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
        _theme = theme;
        _exitApp = exitApp;

        var icon = TrayIconService.GetCachedWpfAppIcon(64);
        Icon = icon;
        AppIconImage.Source = icon;
        HeroIconImage.Source = icon;

        CurrentVersionPillText.Text = $"v{UpdateService.CurrentVersionString}";
        TargetVersionPillText.Text = $"v{updateInfo.Version.Major}.{updateInfo.Version.Minor}.{updateInfo.Version.Build}";
        RefreshLocalizedNotes();

        if (string.IsNullOrWhiteSpace(updateInfo.DownloadUrl))
        {
            BtnUpdateNow.Content = loc["UpdateOpenGitHub"];
            BtnOpenGitHubLink.Visibility = Visibility.Collapsed;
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
        if (_updateInfo.AssetSizeBytes > 0)
        {
            double mb = _updateInfo.AssetSizeBytes / (1024.0 * 1024.0);
            AssetSizeText.Text = string.Format(_loc["UpdateSizeFmt"], mb);
            SizeBadge.Visibility = Visibility.Visible;
        }
        else
        {
            SizeBadge.Visibility = Visibility.Collapsed;
        }

        string notes = _updateInfo.GetLocalizedNotes(_loc.CurrentLanguage);
        var sections = UpdateChangelogParser.Parse(notes, key => _loc[key]);

        ChangelogSectionsHost.Children.Clear();
        if (sections.Count == 0)
        {
            var fallback = new TextBlock
            {
                Text = _loc["UpdateNoNotes"],
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            };
            fallback.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            ChangelogSectionsHost.Children.Add(fallback);
            return;
        }

        bool showSectionHeaders = sections.Count > 1 || sections[0].Items.Count >= 2;
        bool isDark = _theme.IsDarkActive;

        for (int sIdx = 0; sIdx < sections.Count; sIdx++)
        {
            var section = sections[sIdx];
            WpfBrush categoryBrush = GetCategoryAccentBrush(section.Category, isDark);

            if (sIdx > 0)
            {
                var divider = new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 6, 0, 14)
                };
                divider.SetResourceReference(Border.BackgroundProperty, "DividerBrush");
                ChangelogSectionsHost.Children.Add(divider);
            }

            if (showSectionHeaders)
            {
                var headerRow = new StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    Margin = new Thickness(0, 0, 0, 10)
                };

                headerRow.Children.Add(new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = categoryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });

                var titleBlock = new TextBlock
                {
                    Text = section.Title,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                headerRow.Children.Add(titleBlock);

                var countBadge = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                countBadge.SetResourceReference(Border.BackgroundProperty, "ControlFillBrush");
                var countText = new TextBlock
                {
                    Text = section.Items.Count.ToString(),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                };
                countText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                countBadge.Child = countText;
                headerRow.Children.Add(countBadge);

                ChangelogSectionsHost.Children.Add(headerRow);
            }

            for (int iIdx = 0; iIdx < section.Items.Count; iIdx++)
            {
                var item = section.Items[iIdx];
                bool isLastInSection = iIdx == section.Items.Count - 1;

                var row = new Grid
                {
                    Margin = new Thickness(0, 0, 0, isLastInSection ? 8 : 10)
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var rail = new Border
                {
                    Width = 2.5,
                    CornerRadius = new CornerRadius(1.25),
                    Background = categoryBrush,
                    Opacity = 0.62,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Margin = new Thickness(2, 3, 0, 2)
                };
                Grid.SetColumn(rail, 0);
                row.Children.Add(rail);

                var textStack = new StackPanel();
                Grid.SetColumn(textStack, 1);

                if (!string.IsNullOrWhiteSpace(item.Lead))
                {
                    var leadText = new TextBlock
                    {
                        Text = item.Lead,
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 18.5,
                        Margin = new Thickness(0, 0, 0, 2)
                    };
                    leadText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                    textStack.Children.Add(leadText);

                    if (!string.IsNullOrWhiteSpace(item.Detail))
                    {
                        var detailText = new TextBlock
                        {
                            Text = item.Detail,
                            FontSize = 12.2,
                            TextWrapping = TextWrapping.Wrap,
                            LineHeight = 18.5
                        };
                        detailText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                        textStack.Children.Add(detailText);
                    }
                }
                else
                {
                    var bodyText = new TextBlock
                    {
                        Text = item.Detail,
                        FontSize = 12.6,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 19
                    };
                    bodyText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                    textStack.Children.Add(bodyText);
                }

                row.Children.Add(textStack);
                ChangelogSectionsHost.Children.Add(row);
            }
        }
    }

    private static WpfBrush GetCategoryAccentBrush(ChangelogCategory category, bool isDark)
    {
        WpfColor color = (category, isDark) switch
        {
            (ChangelogCategory.New, true) => WpfColor.FromRgb(0x60, 0xCD, 0xFF),
            (ChangelogCategory.New, false) => WpfColor.FromRgb(0x00, 0x67, 0xC0),
            (ChangelogCategory.Improved, true) => WpfColor.FromRgb(0x4A, 0xDE, 0x80),
            (ChangelogCategory.Improved, false) => WpfColor.FromRgb(0x15, 0x80, 0x3D),
            (ChangelogCategory.Fixed, true) => WpfColor.FromRgb(0xFB, 0xBF, 0x24),
            (ChangelogCategory.Fixed, false) => WpfColor.FromRgb(0xB4, 0x53, 0x09),
            (_, true) => WpfColor.FromRgb(0x9C, 0xA3, 0xAF),
            (_, false) => WpfColor.FromRgb(0x64, 0x74, 0x8B)
        };
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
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
                double maxW = ProgressTrack.ActualWidth > 10 ? ProgressTrack.ActualWidth : Math.Max(10, ActualWidth - 46);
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
