using System.IO;
using System.Text;
using System.Text.Json;

namespace SnipTen.Services;

public sealed class CaptureHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = "";
    public bool IsVideo { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public int Width { get; set; }
    public int Height { get; set; }
    public double DurationSeconds { get; set; }
    public long FileSizeBytes { get; set; }
}

/// <summary>
/// Lightweight JSON index of recent screenshots and video recordings (max 50 entries).
/// Stores only file paths & metadata so background RAM stays near zero; thumbnails are
/// decoded on demand inside HistoryWindow and released when closed.
/// </summary>
public sealed class CaptureHistoryService
{
    private const int MaxEntries = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _historyPath;
    private readonly object _lock = new();
    private List<CaptureHistoryEntry> _entries = [];

    public event Action? HistoryChanged;

    public CaptureHistoryService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipTen");
        Directory.CreateDirectory(dir);
        _historyPath = Path.Combine(dir, "history.json");
        Load();
    }

    internal CaptureHistoryService(string customPath)
    {
        string? dir = Path.GetDirectoryName(customPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _historyPath = customPath;
        Load();
    }

    public IReadOnlyList<CaptureHistoryEntry> GetEntries(bool onlyExisting = true)
    {
        lock (_lock)
        {
            var list = new List<CaptureHistoryEntry>(_entries.Count);
            bool pruned = false;
            foreach (var entry in _entries)
            {
                if (onlyExisting && !File.Exists(entry.FilePath))
                {
                    pruned = true;
                    continue;
                }
                if (File.Exists(entry.FilePath))
                {
                    try { entry.FileSizeBytes = new FileInfo(entry.FilePath).Length; } catch { }
                }
                list.Add(entry);
            }

            if (pruned)
            {
                _entries = list.ToList();
                SaveLocked();
            }

            return list;
        }
    }

    public void RecordImage(string filePath, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        AddOrUpdateEntry(new CaptureHistoryEntry
        {
            FilePath = filePath,
            IsVideo = false,
            TimestampUtc = DateTime.UtcNow,
            Width = width,
            Height = height,
            FileSizeBytes = SafeFileSize(filePath)
        });
    }

    public void RecordVideo(string filePath, TimeSpan duration, int width = 0, int height = 0)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        AddOrUpdateEntry(new CaptureHistoryEntry
        {
            FilePath = filePath,
            IsVideo = true,
            TimestampUtc = DateTime.UtcNow,
            Width = width,
            Height = height,
            DurationSeconds = Math.Max(0, duration.TotalSeconds),
            FileSizeBytes = SafeFileSize(filePath)
        });
    }

    public void RemoveEntry(string filePath)
    {
        lock (_lock)
        {
            int removed = _entries.RemoveAll(e =>
                string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
                SaveLocked();
        }
        HistoryChanged?.Invoke();
    }

    public void ClearListOnly()
    {
        lock (_lock)
        {
            _entries.Clear();
            SaveLocked();
        }
        HistoryChanged?.Invoke();
    }

    private void AddOrUpdateEntry(CaptureHistoryEntry entry)
    {
        lock (_lock)
        {
            _entries.RemoveAll(e =>
                string.Equals(e.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase));
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries)
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            SaveLocked();
        }
        HistoryChanged?.Invoke();
    }

    private void Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_historyPath)) return;
                var json = File.ReadAllText(_historyPath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<List<CaptureHistoryEntry>>(json, JsonOptions);
                if (parsed != null)
                    _entries = parsed.Take(MaxEntries).ToList();
            }
            catch
            {
                _entries = [];
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            string tmp = _historyPath + ".tmp";
            string json = JsonSerializer.Serialize(_entries, JsonOptions);
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, _historyPath, overwrite: true);
        }
        catch { }
    }

    private static long SafeFileSize(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }
}
