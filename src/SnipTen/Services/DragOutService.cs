using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;

namespace SnipTen.Services;

public static class DragOutService
{
    private static string DragTempFolder => Path.Combine(Path.GetTempPath(), "SnipTenDrag");

    public static void CleanupOldDragFiles()
    {
        try
        {
            if (!Directory.Exists(DragTempFolder)) return;
            var cutoff = DateTime.UtcNow.AddHours(-1);
            foreach (var file in Directory.GetFiles(DragTempFolder))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
    }

    public static void StartImageDrag(DependencyObject dragSource, BitmapSource image, string? existingFilePath = null)
    {
        try
        {
            string filePath;
            if (!string.IsNullOrWhiteSpace(existingFilePath) && File.Exists(existingFilePath))
            {
                filePath = existingFilePath;
            }
            else
            {
                Directory.CreateDirectory(DragTempFolder);
                filePath = Path.Combine(DragTempFolder, $"SnipTen_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                ImageExportService.SaveToFile(image, filePath, SaveImageFormat.Png);
            }

            var data = new WpfDataObject();
            data.SetData(WpfDataFormats.FileDrop, new[] { filePath });
            data.SetImage(image);

            WpfDragDrop.DoDragDrop(dragSource, data, WpfDragDropEffects.Copy);
        }
        catch
        {
            // Ignore drag cancellation / OLE errors
        }
    }
}
