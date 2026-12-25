using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Services;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfImage = System.Windows.Controls.Image;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;

namespace SnipTen.Views;

public partial class HistoryWindow : Window
{
    private readonly CaptureHistoryService _historyService;
    private readonly LocalizationService _loc;
    private readonly Action<string> _onOpenImageInEditor;
    private readonly Action<string> _onTrimVideo;
    private readonly Action<string, bool> _onCompressFile;
    private string _activeFilter = "All";

    public HistoryWindow(
        CaptureHistoryService historyService,
        LocalizationService loc,
        ThemeService theme,
        Action<string> onOpenImageInEditor,
        Action<string> onTrimVideo,
        Action<string, bool> onCompressFile)
    {
        InitializeComponent();
        _historyService = historyService;
        _loc = loc;
        _onOpenImageInEditor = onOpenImageInEditor;
        _onTrimVideo = onTrimVideo;
        _onCompressFile = onCompressFile;

        Icon = TrayIconService.GetCachedWpfAppIcon(64);
        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, theme.IsDarkActive);
        _historyService.HistoryChanged += OnHistoryChanged;
        Closed += (_, _) =>
        {
            _historyService.HistoryChanged -= OnHistoryChanged;
            ItemsStack.Children.Clear(); // Release all decoded thumbnails immediately
        };

        RefreshList();
    }

    private void OnHistoryChanged() => Dispatcher.BeginInvoke(RefreshList);

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            _activeFilter = tag;
            RefreshList();
        }
    }

    public void RefreshList()
    {
        ItemsStack.Children.Clear();
        var entries = _historyService.GetEntries(onlyExisting: true);
        IEnumerable<CaptureHistoryEntry> filtered = _activeFilter switch
        {
            "Images" => entries.Where(x => !x.IsVideo),
            "Videos" => entries.Where(x => x.IsVideo),
            _ => entries
        };

        var list = filtered.ToList();
        EmptyPlaceholder.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnClearHistory.IsEnabled = entries.Count > 0;

        bool videoAddonInstalled = VideoAddonService.IsInstalled();

        foreach (var entry in list)
            ItemsStack.Children.Add(BuildEntryCard(entry, videoAddonInstalled));
    }

    private Border BuildEntryCard(CaptureHistoryEntry entry, bool videoAddonInstalled)
    {
        var card = new Border
        {
            Background = (System.Windows.Media.Brush)FindResource("CardBgBrush"),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = WpfCursors.Hand
        };

        // Drag-and-drop the whole card directly into Telegram, Discord, browser, or folder!
        WpfPoint dragStart = default;
        bool armed = false;
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            dragStart = e.GetPosition(card);
            armed = true;
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
            var cur = e.GetPosition(card);
            if (Math.Abs(cur.X - dragStart.X) > 7 || Math.Abs(cur.Y - dragStart.Y) > 7)
            {
                armed = false;
                if (File.Exists(entry.FilePath))
                {
                    var data = new WpfDataObject(WpfDataFormats.FileDrop, new[] { entry.FilePath });
                    WpfDragDrop.DoDragDrop(card, data, WpfDragDropEffects.Copy);
                }
            }
        };
        card.PreviewMouseLeftButtonUp += (_, _) => armed = false;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Thumbnail box
        var thumbBorder = new Border
        {
            Width = 86,
            Height = 56,
            CornerRadius = new CornerRadius(6),
            Background = (System.Windows.Media.Brush)FindResource("CanvasBgBrush"),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BorderStrongBrush"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (entry.IsVideo)
        {
            var vGrid = new Grid { Background = new SolidColorBrush(MediaColor.FromRgb(0x1B, 0x1E, 0x2B)) };
            var cam = new WpfPath
            {
                Data = (Geometry)FindResource("IconVideoCamera"),
                Stroke = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x53, 0x50)),
                StrokeThickness = 1.6,
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            vGrid.Children.Add(cam);

            var extBadge = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromArgb(0xCC, 0x11, 0x11, 0x15)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 4, 4),
                Child = new TextBlock
                {
                    Text = Path.GetExtension(entry.FilePath).TrimStart('.').ToUpperInvariant(),
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold
                }
            };
            vGrid.Children.Add(extBadge);
            thumbBorder.Child = vGrid;
        }
        else
        {
            var img = new WpfImage
            {
                Stretch = Stretch.UniformToFill,
                Source = LoadLightweightThumbnail(entry.FilePath)
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant);
            thumbBorder.Child = img;
        }
        Grid.SetColumn(thumbBorder, 0);
        grid.Children.Add(thumbBorder);

        // File Info
        var infoStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 12, 0)
        };
        infoStack.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(entry.FilePath),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        string sizeStr = FormatFileSize(entry.FileSizeBytes);
        string dateStr = entry.TimestampUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
        string extra = entry.IsVideo
            ? FormatDuration(entry.DurationSeconds)
            : (entry.Width > 0 && entry.Height > 0 ? $"{entry.Width}×{entry.Height}" : "");
        string metaLine = string.IsNullOrEmpty(extra)
            ? $"{dateStr} • {sizeStr}"
            : $"{dateStr} • {extra} • {sizeStr}";

        infoStack.Children.Add(new TextBlock
        {
            Text = metaLine,
            Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"),
            FontSize = 11.5,
            Margin = new Thickness(0, 3, 0, 0)
        });
        Grid.SetColumn(infoStack, 1);
        grid.Children.Add(infoStack);

        // Action Buttons
        var actions = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // Copy
        var btnCopy = MakeActionButton("IconCopy", _loc["OcrCopyShort"], () => CopyEntry(entry));
        actions.Children.Add(btnCopy);

        // Open
        var btnOpen = MakeActionButton("IconOpen", _loc["SettingsOpenFolderBtn"], () => OpenEntry(entry));
        actions.Children.Add(btnOpen);

        // Trim Video (for videos only — disabled when Video Addon is NOT installed!)
        if (entry.IsVideo)
        {
            var btnTrim = MakeActionButton("IconTrim",
                videoAddonInstalled ? _loc["VideoTrimBtn"] : _loc["VideoTrimNeedsAddon"],
                () => _onTrimVideo(entry.FilePath));
            btnTrim.IsEnabled = videoAddonInstalled;
            if (!videoAddonInstalled) btnTrim.Opacity = 0.4;
            actions.Children.Add(btnTrim);
        }

        // Compress for Send (always active for images; disabled for video if Video Addon is missing!)
        bool canCompress = !entry.IsVideo || videoAddonInstalled;
        var btnCompress = MakeActionButton("IconCompress",
            canCompress ? _loc["CompressTitle"] : _loc["VideoTrimNeedsAddon"],
            () => _onCompressFile(entry.FilePath, entry.IsVideo));
        btnCompress.IsEnabled = canCompress;
        if (!canCompress) btnCompress.Opacity = 0.4;
        actions.Children.Add(btnCompress);

        // Show in Explorer
        var btnFolder = MakeActionButton("IconFolder", _loc["StatusOpenSavedTooltip"], () => ShowInFolder(entry.FilePath));
        actions.Children.Add(btnFolder);

        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        card.Child = grid;
        return card;
    }

    private WpfButton MakeActionButton(string iconKey, string tooltip, Action onClick)
    {
        var btn = new WpfButton
        {
            Style = (Style)FindResource("ToolIconButtonStyle"),
            Width = 32,
            Height = 32,
            MinWidth = 32,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = tooltip,
            Content = new WpfPath
            {
                Data = (Geometry)FindResource(iconKey),
                Stroke = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
                StrokeThickness = 1.5,
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform
            }
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static bool IsInsideButton(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is WpfButton) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    private static BitmapSource? LoadLightweightThumbnail(string filePath)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160; // Ultra-low RAM thumbnail!
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void CopyEntry(CaptureHistoryEntry entry)
    {
        if (!File.Exists(entry.FilePath)) return;
        try
        {
            if (entry.IsVideo)
            {
                var files = new System.Collections.Specialized.StringCollection { entry.FilePath };
                System.Windows.Clipboard.SetFileDropList(files);
            }
            else
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(entry.FilePath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                var dobj = new WpfDataObject();
                dobj.SetImage(bmp);
                dobj.SetFileDropList(new System.Collections.Specialized.StringCollection { entry.FilePath });
                System.Windows.Clipboard.SetDataObject(dobj, true);
            }
            StatusText.Text = $"✓ {_loc["StatusCopied"]}: {Path.GetFileName(entry.FilePath)}";
        }
        catch { }
    }

    private void OpenEntry(CaptureHistoryEntry entry)
    {
        if (!UpdateService.IsSafeMediaFileToOpen(entry.FilePath)) return;
        if (!entry.IsVideo)
        {
            _onOpenImageInEditor(entry.FilePath);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(entry.FilePath) { UseShellExecute = true });
        }
        catch { }
    }

    private static void ShowInFolder(string filePath)
    {
        if (!File.Exists(filePath)) return;
        try
        {
            Process.Start("explorer.exe", $"/select,\"{filePath}\"");
        }
        catch { }
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }

    private static string FormatDuration(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _historyService.ClearListOnly();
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
