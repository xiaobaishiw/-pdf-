using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public sealed class RecentDocumentsService : IRecentDocumentsService
{
    private readonly Dictionary<string, RecentDocumentEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _nowProvider;

    public RecentDocumentsService(IEnumerable<DocumentCardItem>? seedDocuments = null, Func<DateTimeOffset>? nowProvider = null)
    {
        _nowProvider = nowProvider ?? (() => DateTimeOffset.Now);
        RecentDocuments = new ObservableCollection<DocumentCardItem>();

        var documents = seedDocuments ?? CreateDefaultSeedDocuments();
        var seedOrder = 0;
        foreach (var document in documents)
        {
            var fullPath = NormalizePath(document.FilePath);
            _entries[fullPath] = new RecentDocumentEntry(
                fullPath,
                document.Title,
                document.Badge,
                document.OpenedLabel,
                seedOrder++);
        }

        RebuildCollection();
    }

    public ObservableCollection<DocumentCardItem> RecentDocuments { get; }

    public void RecordOpened(PdfDocumentInfo document) => RecordActivity(document);

    public void RecordClosed(PdfDocumentInfo document) => RecordActivity(document);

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

    private void RebuildCollection()
    {
        RecentDocuments.Clear();

        foreach (var entry in _entries.Values
                     .OrderByDescending(item => item.LastAccessedAt ?? DateTimeOffset.MinValue)
                     .ThenBy(item => item.SeedOrder))
        {
            RecentDocuments.Add(new DocumentCardItem(
                entry.Title,
                entry.LastAccessedAt is null ? entry.InitialLabel : FormatAccessLabel(entry.LastAccessedAt.Value),
                entry.Badge,
                entry.FilePath));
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

        return extension.TrimStart('.').ToUpperInvariant();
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
        yield return new DocumentCardItem("会议纪要.pdf", "今天 09:20", "PDF", Path.Combine(AppContext.BaseDirectory, "会议纪要.pdf"));
        yield return new DocumentCardItem("合同草稿.pdf", "昨天 18:42", "PDF", Path.Combine(AppContext.BaseDirectory, "合同草稿.pdf"));
        yield return new DocumentCardItem("扫描件整理.pdf", "本周一 14:08", "PDF", Path.Combine(AppContext.BaseDirectory, "扫描件整理.pdf"));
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

        public string FilePath { get; }
        public string Title { get; set; }
        public string Badge { get; set; }
        public string InitialLabel { get; }
        public DateTimeOffset? LastAccessedAt { get; set; }
        public int SeedOrder { get; }
    }
}
