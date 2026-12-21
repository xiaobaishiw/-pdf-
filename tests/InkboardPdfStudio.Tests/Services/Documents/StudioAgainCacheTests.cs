using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioAgainCacheTests
{
    private const string FileName = "课堂例题.pdf";
    private const string First = "私密测试 · 数据通路的地址线";
    private const string Second = "复习题二 · 机器指令和时钟周期";
    private static EditorViewModel Open(string path)
    {
        var vm = StudioReopenTests.Create(new());
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        return vm;
    }

    private static (ReviewAgainIndex Index, ReviewItem[] Rows) Read(EditorViewModel editor)
    {
        var browser = new EditorViewModel.ReviewBrowser(editor);
        var collection = browser.ReadAsync(default).GetAwaiter().GetResult()!;
        var index = browser.IndexAgainAsync(collection, default).GetAwaiter().GetResult();
        return (index, collection.Items.ToArray());
    }

    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_AGAIN_READER") is { Length: > 0 } home)
        {
            AppContext.SetData("Inkboard.ReviewAgainPath", Path.Combine(home, "records"));
            var vm = Open(Path.Combine(home, FileName));
            var (index, items) = Read(vm);
            var selected = items.Where(index.Contains).ToArray();
            int expected = int.Parse(Environment.GetEnvironmentVariable("INKBOARD_TEST_AGAIN_COUNT")!);
            Console.WriteLine($"COLD AGAIN enabled={vm.RememberAgain} read={selected.Length}/{index.List.Count} expected={expected} status={vm.AgainStatus}");
            TestAssert.True(!vm.HasUnsavedChanges && vm.RememberAgain == (expected > 0));
            TestAssert.Equal(expected, selected.Length);
            if (expected > 0)
            {
                TestAssert.True(selected.Any(x => x.Text == First));
                TestAssert.True(selected.Any(x => !x.External && x.Kind == ReviewKind.Ink));
                TestAssert.True(selected.Any(x => x.Text == Second) == (expected == 3));
            }
            return;
        }
        var temp = Directory.CreateTempSubdirectory("inkboard-again-");
        var previous = AppContext.GetData("Inkboard.ReviewAgainPath");
        var records = Path.Combine(temp.FullName, "records");
        AppContext.SetData("Inkboard.ReviewAgainPath", records);
        try
        {
            var path = Path.Combine(temp.FullName, FileName);
            StudioTextTests.CreateDocument(path);
            var vm = Open(path);
            StudioReviewItemsTests.AddComment(vm, First);
            StudioReviewItemsTests.AddInk(vm, y: 263.137);
            TestAssert.True(vm.SaveDocumentAsync().GetAwaiter().GetResult());
            var source = File.ReadAllBytes(path);
            var (initial, rows) = Read(vm);
            TestAssert.True(vm.CanRememberAgain && !vm.RememberAgain && initial.List.Count == 0);
            var comment = rows.Single(x => x.Text == First);
            var ink = rows.Single(x => !x.External && x.Kind == ReviewKind.Ink);
            initial.Set(comment, true);
            initial.Set(ink, true);
            TestAssert.True(!Directory.Exists(records) && !vm.HasUnsavedChanges);
            TestAssert.True(vm.SetRememberAgainAsync(true).GetAwaiter().GetResult());
            var record = Directory.EnumerateFiles(records).Single();
            var bytes = File.ReadAllBytes(record);
            TestAssert.True(record.EndsWith(".ibagain") && !record.Contains(FileName));
            foreach (var value in new[] { First, FileName, path })
            {
                TestAssert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) < 0);
                TestAssert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)) < 0);
            }
            TestAssert.True(FileContent.Matches(path, source));
            Cold(temp.FullName, 2);

            var copy = Path.Combine(temp.FullName, "other.pdf");
            File.Copy(path, copy);
            var other = Open(copy);
            TestAssert.True(Read(other).Index.List.Count == 0 && !other.RememberAgain);
            var stale = Open(path);
            var (staleIndex, staleItems) = Read(stale);
            TestAssert.True(stale.RememberAgain);
            vm.SelectPage(2);
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            StudioReviewItemsTests.AddComment(vm, Second);
            var (changed, current) = Read(vm);
            changed.Set(current.Single(x => x.Text == Second), true);
            TestAssert.True(vm.HasUnsavedChanges && vm.AgainStatus.Contains("保存文档") && FileContent.Matches(record, bytes));
            Cold(temp.FullName, 2);
            TestAssert.True(vm.SaveDocumentAsync().GetAwaiter().GetResult());
            TestAssert.True(vm.ActiveAgainWrite.GetAwaiter().GetResult() && !vm.HasUnsavedChanges && vm.AgainStatus.Length == 0);
            Cold(temp.FullName, 3);
            var recent = File.ReadAllBytes(record);
            staleIndex.Set(staleItems.Single(x => x.Text == First), false);
            TestAssert.True(!stale.ActiveAgainWrite.GetAwaiter().GetResult() && !stale.CanRememberAgain &&
                stale.AgainStatus.Contains("其他窗口") && FileContent.Matches(record, recent));

            // Same path, size and timestamp, but different bytes.
            var saved = File.ReadAllBytes(path);
            var version = File.GetLastWriteTimeUtc(path);
            var different = saved.ToArray();
            different[^1] = different[^1] == 10 ? (byte)32 : (byte)10;
            File.WriteAllBytes(path, different);
            File.SetLastWriteTimeUtc(path, version);
            var replaced = Open(path);
            TestAssert.True(Read(replaced).Index.List.Count == 0 && !replaced.RememberAgain &&
                replaced.HasOldAgainRecord && replaced.AgainStatus.Contains("版本"));
            TestAssert.True(FileContent.Matches(record, recent));
            File.WriteAllBytes(path, saved);
            File.SetLastWriteTimeUtc(path, version);
            var answer = current.Single(x => x.Text == First);
            for (int i = 0; i < 10; i++) changed.Set(answer, i % 2 != 0);
            TestAssert.True(vm.SetRememberAgainAsync(false).GetAwaiter().GetResult() && !File.Exists(record));
            TestAssert.True(changed.List.Count == 3 && !vm.RememberAgain && !vm.HasUnsavedChanges);
            Cold(temp.FullName, 0);

            File.WriteAllBytes(record, recent[..(recent.Length / 2)]);
            var invalid = Open(path);
            TestAssert.True(Read(invalid).Index.List.Count == 0 && invalid.HasOldAgainRecord && !invalid.RememberAgain);
            TestAssert.True(invalid.SetRememberAgainAsync(false).GetAwaiter().GetResult() && !File.Exists(record));
            File.WriteAllBytes(record, recent);
            File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddDays(-31));
            var old = Open(path);
            TestAssert.True(Read(old).Index.List.Count == 0 && old.HasOldAgainRecord && old.AgainStatus.Contains("过期"));
            TestAssert.True(old.SetRememberAgainAsync(false).GetAwaiter().GetResult() && !File.Exists(record));
            TestAssert.True(FileContent.Matches(path, saved));
            ConflictAndLimits(path, records);
            SaveBeforeReview(temp.FullName);
            Console.WriteLine("PASS AGAIN CACHE four cold processes, opt-in, original unchanged, dirty save migration, path and revision, stale tab, click order, invalid, expired, quota and deletion");
        }
        finally
        {
            AppContext.SetData("Inkboard.ReviewAgainPath", previous);
            temp.Delete(true);
        }
    }

    private static void SaveBeforeReview(string root)
    {
        var path = Path.Combine(root, "before-review.pdf");
        var records = Path.Combine(root, "passive");
        AppContext.SetData("Inkboard.ReviewAgainPath", records);
        StudioTextTests.CreateDocument(path);
        var original = Open(path);
        StudioReviewItemsTests.AddComment(original, First);
        TestAssert.True(original.SaveDocumentAsync().GetAwaiter().GetResult() &&
            original.ActiveAgainWrite.GetAwaiter().GetResult() && !Directory.Exists(records));
        var (index, rows) = Read(original);
        index.Set(rows.Single(x => x.Text == First), true);
        TestAssert.True(original.SetRememberAgainAsync(true).GetAwaiter().GetResult());
        var record = Directory.GetFiles(records).Single();
        var before = File.ReadAllBytes(record);

        var next = Open(path);
        TestAssert.True(!next.CanRememberAgain);
        next.SelectPage(2);
        next.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        StudioReviewItemsTests.AddComment(next, Second);
        TestAssert.True(next.SaveDocumentAsync().GetAwaiter().GetResult());
        StudioReviewItemsTests.AddInk(next, y: 374.613);
        TestAssert.True(next.SaveDocumentAsync().GetAwaiter().GetResult());
        TestAssert.True(next.ActiveAgainWrite.GetAwaiter().GetResult() &&
            ReviewAgainCache.FinishPendingWrites(TimeSpan.FromSeconds(3)) && !FileContent.Matches(record, before));
        var restored = Open(path);
        var (again, answers) = Read(restored);
        TestAssert.True(restored.RememberAgain && !restored.HasUnsavedChanges && again.List.Count == 1 &&
            answers.Where(again.Contains).Single().Text == First && answers.Any(x => x.Text == Second));

        var recent = File.ReadAllBytes(record);
        using (File.Open(record, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            TestAssert.True(!restored.SetRememberAgainAsync(false).GetAwaiter().GetResult() &&
                restored.RememberAgain && restored.AgainStatus.Contains("未能删除") && FileContent.Matches(record, recent));
        }
        var untouched = File.ReadAllBytes(path);
        File.WriteAllBytes(path, [.. untouched, 32]);
        var external = Open(path);
        StudioReviewItemsTests.AddInk(external, y: 196.135);
        TestAssert.True(external.SaveDocumentAsync().GetAwaiter().GetResult() &&
            external.ActiveAgainWrite.GetAwaiter().GetResult() && !external.HasUnsavedChanges);
        var after = Open(path);
        TestAssert.True(Read(after).Index.List.Count == 0 && after.HasOldAgainRecord &&
            !after.RememberAgain && FileContent.Matches(record, recent));
        TestAssert.True(after.SetRememberAgainAsync(false).GetAwaiter().GetResult() && !File.Exists(record));
        Console.WriteLine("PASS AGAIN PASSIVE no creation, two saves before sidebar, 1 unchanged item, locked removal, rejected unrelated revision");
    }

    private static void ConflictAndLimits(string path, string directory)
    {
        var cache = new ReviewAgainCache(path);
        var revision = new Lazy<byte[]>(() => SHA256.HashData(File.ReadAllBytes(path)));
        TestAssert.True(cache.LoadAsync(revision).GetAwaiter().GetResult().Status == ReviewAgainCache.State.None);
        var key = Convert.ToHexString(SHA256.HashData("anonymous"u8));
        cache.SaveAsync(revision, [key]).GetAwaiter().GetResult();
        var record = Directory.GetFiles(directory, "*.ibagain").Single();
        var before = File.ReadAllBytes(record);
        foreach (var keys in new[] { new[] { key, key }, Enumerable.Repeat(key, 32769).ToArray() })
        {
            try { cache.SaveAsync(revision, keys).GetAwaiter().GetResult(); throw new Exception("Invalid list accepted"); }
            catch (InvalidDataException) { }
            TestAssert.True(FileContent.Matches(record, before));
        }
        var unrelated = Path.Combine(directory, "user.ibagain");
        File.WriteAllText(unrelated, "retain");
        for (int i = 0; i < 135; i++)
            File.WriteAllBytes(Path.Combine(directory, i.ToString("X64") + ".ibagain"), [17]);
        cache.SaveAsync(revision, []).GetAwaiter().GetResult();
        TestAssert.True(Directory.GetFiles(directory, "*.ibagain").Length == 129 &&
            File.ReadAllText(unrelated) == "retain" && File.Exists(record) && Directory.GetFiles(directory, "*.tmp").Length == 0);
        TestAssert.True(ReviewAgainCache.FinishPendingWrites(TimeSpan.FromSeconds(3)));
    }

    private static void Cold(string home, int expected)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(StudioAgainCacheTests).Assembly.Location);
        start.Environment["INKBOARD_TEST_FILTER"] = nameof(StudioAgainCacheTests);
        start.Environment["INKBOARD_TEST_AGAIN_READER"] = home;
        start.Environment["INKBOARD_TEST_AGAIN_COUNT"] = expected.ToString();
        using var process = Process.Start(start)!;
        var log = process.StandardOutput.ReadToEndAsync();
        TestAssert.True(process.WaitForExit(60000), "Again reader did not exit");
        var text = log.GetAwaiter().GetResult();
        TestAssert.Equal(0, process.ExitCode, text);
        TestAssert.True(text.Contains("COLD AGAIN") && text.Contains("ALL TESTS PASSED"));
        Console.WriteLine(text.Split('\n')[0].Trim());
    }
}
