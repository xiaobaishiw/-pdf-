using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    internal Task<bool> ExportHandoutAsync(ReviewSelection selection, ReviewBrowser browser, string destination,
        bool includeNotes, CancellationToken cancellation = default, bool searchable = false) =>
        RunExportAsync("正在准备复习讲义…", async token =>
        {
            FinalizeActiveInkGesture("export handout");
            if (!browser.IsCurrentFor(this) || selection.Pages.Length == 0)
                throw new InvalidOperationException("重点已更新，请核对当前列表后再导出。");
            var path = DocumentPath;
            var snapshot = ForPdfWrite(BuildHandwritingDocumentState());
            // Pin only the chosen pages' immutable results. The worker reads
            // native text from the exact bytes it renders for this export.
            var results = searchable
                ? selection.Pages.Where(_recognizedPages.ContainsKey).ToDictionary(n => n, n => _recognizedPages[n])
                : null;
            var progress = new Progress<ReviewHandout.Progress>(update =>
            {
                if (_exportJob?.Token == token && !token.IsCancellationRequested)
                    ShowExportProgress(update.Message, update.CompletedSheets);
            });
            var result = await Task.Run(() => ReviewHandout.Write(path, destination, snapshot, selection,
                includeNotes, progress, token, results), token);
            return $"已导出 {result.Pages} 页讲义" + (searchable ? $" · 正文可搜索 {result.Searchable}/{result.Pages} 页" : "") +
                (result.SkippedLines > 0 ? $" · 有 {result.SkippedLines} 行未加入搜索" : "") + (result.Summary > 0 ? $" · {result.Summary} 页摘录" : "") +
                (result.MissingGlyphs ? " · 缺少字体的字符已标注编码" : "");
        }, cancellation, sheets: selection.Pages.Length);

    internal Task<bool> ExportExercisesAsync(ReviewSelection selection, ReviewBrowser browser, string destination,
        CancellationToken cancellation = default, bool ruled = false, bool questionsOnly = false) =>
        RunExportAsync(ruled ? "正在准备 A4 作答纸…" : "正在准备遮字练习…", async token =>
        {
            FinalizeActiveInkGesture("export exercises");
            var set = new RecallSet(selection.Items);
            if (!browser.IsCurrentFor(this) || set.Questions.Length == 0 || set.Questions.Length != selection.Items.Length)
                throw new InvalidOperationException("重点已更新，请核对当前列表后再导出。");
            var path = DocumentPath;
            var snapshot = ForPdfWrite(BuildHandwritingDocumentState());
            var progress = new Progress<ReviewHandout.Progress>(update =>
            {
                if (_exportJob?.Token == token && !token.IsCancellationRequested)
                    ShowExportProgress(update.Message, update.CompletedSheets);
            });
            await Task.Run(() => RecallWorkbook.Write(path, destination, snapshot, set, progress, token, ruled, questionsOnly), token);
            if (questionsOnly) return $"已导出 {(ruled ? "A4 题页" : "练习题页")} · 共 {selection.Pages.Length} 页 · 不附原文页";
            if (ruled) return $"已导出 A4 作答纸 · {selection.Pages.Length} 页练习和 {selection.Pages.Length} 页订正 · 可手写或打印";
            return $"已导出 {selection.Pages.Length} 页练习和 {selection.Pages.Length} 页原文 · 点页眉可来回核对";
        }, cancellation, sheets: selection.Pages.Length);

    internal Task<bool> ExportNotesAsync(ReviewSelection selection, ReviewBrowser browser, string destination,
        CancellationToken cancellation = default) =>
        RunExportAsync("正在导出重点摘录…", async token =>
        {
            if (!browser.IsCurrentFor(this) || selection.Items.Length == 0)
                throw new InvalidOperationException("重点已更新，请核对当前列表后再导出。");
            var path = DocumentPath;
            var expected = _pdfRevision?.Current;
            await Task.Run(() => ExportFile.Write(path, destination, ".md",
                () => selection.Markdown(path, token), token, expected), token);
            return $"已导出 Markdown 摘录 · {selection.Summary}";
        }, cancellation);
}
