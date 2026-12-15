using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public sealed class RecentDocumentsService : IRecentDocumentsService
{
    private const int MaxRecentDocuments = 40;
    private readonly Dictionary<string, RecentDocumentEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _deletedSeedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly string _persistencePath;
    private readonly object _persistenceQueueLock = new();
    private Task _persistenceQueue = Task.CompletedTask;

    public RecentDocumentsService(IEnumerable<DocumentCardItem>? seedDocuments = null, Func<DateTimeOffset>? nowProvider = null)
        : this(GetDefaultPersistencePath(), seedDocuments, nowProvider)
    {
    }

    public RecentDocumentsService(string persistencePath, IEnumerable<DocumentCardItem>? seedDocuments = null, Func<DateTimeOffset>? nowProvider = null)
    {
        _nowProvider = nowProvider ?? (() => DateTimeOffset.Now);
        _persistencePath = persistencePath;
        RecentDocuments = new ObservableCollection<DocumentCardItem>();

        var seedOrder = 0;
        foreach (var document in seedDocuments ?? CreateDefaultSeedDocuments())
        {
            var fullPath = NormalizePath(document.FilePath);
            if (!File.Exists(fullPath) || !IsSupportedDocument(fullPath))
            {
                continue;
            }
            _entries[fullPath] = new RecentDocumentEntry(
                fullPath,
                document.Title,
                document.Badge,
                document.OpenedLabel,
                seedOrder++);
        }

        LoadPersistedEntries();

        foreach (var deletedPath in _deletedSeedPaths)
        {
            _entries.Remove(deletedPath);
        }

        RebuildCollection(persist: false);
    }

    public ObservableCollection<DocumentCardItem> RecentDocuments { get; }

    public Task FlushAsync()
    {
        lock (_persistenceQueueLock)
        {
            return _persistenceQueue;
        }
    }

    public void RecordOpened(PdfDocumentInfo document) => RecordActivity(document);

    public void RecordClosed(PdfDocumentInfo document) => RecordActivity(document);

    public void RecordOpened(string filePath, string title)
        => RecordActivity(new PdfDocumentInfo(filePath, title, 1, false));

    public void RecordClosed(string filePath, string title)
        => RecordActivity(new PdfDocumentInfo(filePath, title, 1, false));

    public void RemoveDocument(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        var fullPath = NormalizePath(filePath);
        if (_entries.Remove(fullPath))
        {
            _deletedSeedPaths.Add(fullPath);
            RebuildCollection();
        }
    }

    public void ReplaceDocumentPath(string previousPath, string currentPath, string? title = null)
    {
        if (string.IsNullOrWhiteSpace(previousPath) || string.IsNullOrWhiteSpace(currentPath))
        {
            return;
        }

        var previousFullPath = NormalizePath(previousPath);
        var currentFullPath = NormalizePath(currentPath);
        if (string.Equals(previousFullPath, currentFullPath, StringComparison.OrdinalIgnoreCase) ||
            !_entries.Remove(previousFullPath, out var entry))
        {
            return;
        }

        entry.FilePath = currentFullPath;
        entry.Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(currentFullPath) : title;
        entry.Badge = GetBadge(currentFullPath);
        _deletedSeedPaths.Add(previousFullPath);
        _entries[currentFullPath] = entry;
        RebuildCollection();
    }

    private void RecordActivity(PdfDocumentInfo document)
    {
        if (document.IsSampleDocument || string.IsNullOrWhiteSpace(document.FilePath))
        {
            return;
        }

        var fullPath = NormalizePath(document.FilePath);
        if (!_entries.TryGetValue(fullPath, out var entry))
        {
            entry = new RecentDocumentEntry(
                fullPath,
                GetDocumentTitle(document, fullPath),
                GetBadge(fullPath),
                string.Empty,
                _entries.Count);
            _entries[fullPath] = entry;
        }

        entry.Title = GetDocumentTitle(document, fullPath);
        entry.Badge = GetBadge(fullPath);
        entry.LastAccessedAt = _nowProvider();
        RebuildCollection();
    }

    private void RebuildCollection(bool persist = true)
    {
        RecentDocuments.Clear();

        var orderedEntries = _entries.Values
            .OrderByDescending(item => item.LastAccessedAt ?? DateTimeOffset.MinValue)
            .ThenBy(item => item.SeedOrder)
            .Take(MaxRecentDocuments)
            .ToArray();
        var retainedPaths = orderedEntries
            .Select(entry => entry.FilePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stalePath in _entries.Keys.Where(path => !retainedPaths.Contains(path)).ToArray())
        {
            _entries.Remove(stalePath);
        }

        foreach (var entry in orderedEntries)
        {
            RecentDocuments.Add(new DocumentCardItem(
                entry.Title,
                entry.LastAccessedAt is null ? entry.InitialLabel : FormatAccessLabel(entry.LastAccessedAt.Value),
                entry.Badge,
                entry.FilePath));
        }

        if (persist)
        {
            QueuePersistence();
        }
    }

    private void LoadPersistedEntries()
    {
        try
        {
            if (!File.Exists(_persistencePath))
            {
                return;
            }

            var json = File.ReadAllText(_persistencePath);
            var doc = JsonDocument.Parse(json);

            List<PersistedEntry> entries;
            HashSet<string> deleted;

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                entries = JsonSerializer.Deserialize<List<PersistedEntry>>(json) ?? new();
                deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var wrapper = JsonSerializer.Deserialize<PersistedData>(json);
                entries = wrapper?.Entries ?? new();
                deleted = new HashSet<string>(wrapper?.Deleted ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            }

            foreach (var path in deleted)
            {
                _deletedSeedPaths.Add(NormalizePath(path));
            }

            foreach (var item in entries)
            {
                if (string.IsNullOrWhiteSpace(item.FilePath))
                {
                    continue;
                }

                var fullPath = NormalizePath(item.FilePath);
                if (_deletedSeedPaths.Contains(fullPath)
                    || !File.Exists(fullPath)
                    || !IsSupportedDocument(fullPath))
                {
                    continue;
                }

                DateTimeOffset? lastAccessed = null;
                if (!string.IsNullOrWhiteSpace(item.LastAccessedAt)
                    && DateTimeOffset.TryParse(item.LastAccessedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                {
                    lastAccessed = parsed;
                }

                if (_entries.TryGetValue(fullPath, out var existing))
                {
                    if (lastAccessed.HasValue)
                    {
                        existing.LastAccessedAt = lastAccessed;
                    }

                    if (!string.IsNullOrWhiteSpace(item.Title))
                    {
                        existing.Title = item.Title;
                    }
                }
                else
                {
                    _entries[fullPath] = new RecentDocumentEntry(
                        fullPath,
                        item.Title ?? Path.GetFileName(fullPath),
                        GetBadge(fullPath),
                        string.Empty,
                        _entries.Count)
                    {
                        LastAccessedAt = lastAccessed,
                    };
                }
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Recent documents load failed", exception);
        }
    }

    private void QueuePersistence()
    {
        var entries = _entries.Values
            .Select(e => new PersistedEntry
            {
                FilePath = e.FilePath,
                Title = e.Title,
                LastAccessedAt = e.LastAccessedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            })
            .ToList();
        var deleted = _deletedSeedPaths.ToList();

        lock (_persistenceQueueLock)
        {
            _persistenceQueue = _persistenceQueue.ContinueWith(
                _ => PersistEntries(entries, deleted),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private void PersistEntries(IReadOnlyList<PersistedEntry> entries, IReadOnlyList<string> deleted)
    {
        try
        {
            var directory = Path.GetDirectoryName(_persistencePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var data = new PersistedData { Entries = entries.ToList(), Deleted = deleted.ToList() };
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(_persistencePath, json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Recent documents save failed", exception);
        }
    }

    private static string GetDocumentTitle(PdfDocumentInfo document, string fullPath)
        => string.IsNullOrWhiteSpace(document.Title) ? Path.GetFileName(fullPath) : document.Title;

    private static string GetBadge(string fullPath)
    {
        var extension = Path.GetExtension(fullPath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            return "PDF";
        }

        return string.Equals(extension, WhiteboardDocumentService.FileExtension, StringComparison.OrdinalIgnoreCase)
            ? "白板"
            : extension.TrimStart('.').ToUpperInvariant();
    }

    private static string NormalizePath(string filePath) => Path.GetFullPath(filePath);

    private string FormatAccessLabel(DateTimeOffset accessTime)
    {
        var now = _nowProvider();
        var accessDate = accessTime.DateTime.Date;
        var nowDate = now.DateTime.Date;
        var time = accessTime.DateTime.ToString("HH:mm", CultureInfo.InvariantCulture);

        if (accessDate == nowDate)
        {
            return FormattableString.Invariant($"今天 {time}");
        }

        if (accessDate == nowDate.AddDays(-1))
        {
            return FormattableString.Invariant($"昨天 {time}");
        }

        if (accessDate >= nowDate.AddDays(-6))
        {
            return FormattableString.Invariant($"{GetChineseDayOfWeek(accessDate.DayOfWeek)} {time}");
        }

        return accessTime.DateTime.ToString("yyyy/M/d HH:mm", CultureInfo.InvariantCulture);
    }

    private static string GetChineseDayOfWeek(DayOfWeek dayOfWeek)
        => dayOfWeek switch
        {
            DayOfWeek.Monday => "星期一",
            DayOfWeek.Tuesday => "星期二",
            DayOfWeek.Wednesday => "星期三",
            DayOfWeek.Thursday => "星期四",
            DayOfWeek.Friday => "星期五",
            DayOfWeek.Saturday => "星期六",
            _ => "星期日",
        };

    private static IEnumerable<DocumentCardItem> CreateDefaultSeedDocuments()
    {
        return Array.Empty<DocumentCardItem>();
    }

    private static bool IsSupportedDocument(string path)
        => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase)
           || string.Equals(Path.GetExtension(path), WhiteboardDocumentService.FileExtension, StringComparison.OrdinalIgnoreCase);

    private static string GetDefaultPersistencePath()
    {
        if (AppContext.GetData("Inkboard.RecentDocumentsPath") is string isolatedPath)
            return isolatedPath;
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "recent-documents.json");
    }

    private sealed class RecentDocumentEntry
    {
        public RecentDocumentEntry(string filePath, string title, string badge, string initialLabel, int seedOrder)
        {
            FilePath = filePath;
            Title = title;
            Badge = badge;
            InitialLabel = initialLabel;
            SeedOrder = seedOrder;
        }

        public string FilePath { get; set; }
        public string Title { get; set; }
        public string Badge { get; set; }
        public string InitialLabel { get; }
        public DateTimeOffset? LastAccessedAt { get; set; }
        public int SeedOrder { get; }
    }

    private sealed class PersistedData
    {
        public List<PersistedEntry> Entries { get; set; } = new();
        public List<string> Deleted { get; set; } = new();
    }

    private sealed class PersistedEntry
    {
        public string FilePath { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string LastAccessedAt { get; set; } = string.Empty;
    }
}
