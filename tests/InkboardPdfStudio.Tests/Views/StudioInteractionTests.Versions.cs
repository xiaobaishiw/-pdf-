using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseVersions(EditorLayout layout, EditorViewModel vm, string folder)
    {
        var path = Path.Combine(folder, "Class Notes.pdf");
        StudioTextTests.CreateDocument(path);
        AppContext.SetData("Inkboard.VersionsPath", Path.Combine(folder, "vault"));
        var panel = layout.Versions;
        bool first = true;
        async Task Open()
        {
            vm.OpenDocument(path);
            await vm.ActiveVersions;
            await vm.ActiveOcrCache;
            if (first)
            {
                first = false;
                vm.StartRecognition([1, 2]);
                await vm.ActiveRecognition;
                TestAssert.True(await vm.SetRememberOcrAsync(true));
            }
            TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount == 2, "missing OCR on reopen");
            vm.SelectTool(EditorToolKind.Select);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            vm.SelectedRibbonTab=EditorRibbonTab.Start;
            await Settle();
            var history=Find<Button>(layout).Single(b=>b.IsVisible &&
                System.Windows.Automation.AutomationProperties.GetName(b)=="历史记录");
            var badge=Find<System.Windows.Shapes.Ellipse>(history).Single();
            TestAssert.Equal(vm.HasPendingRecovery,badge.IsVisible,"Recovery indicator out of sync");
            if (vm.HasPendingRecovery) Capture(layout,"versions-badge");
            vm.EnterPdfEditing();
            await vm.ActiveEditLoad;
            await Settle();
        }

        async Task Browse()
        {
            await InvokeButton(layout, "编辑历史");
            var history = PresentationSource.CurrentSources.OfType<PresentationSource>()
                .Where(s => s.RootVisual != null && s.Dispatcher == layout.Dispatcher)
                .SelectMany(s => Find<EditHistoryPanel>(s.RootVisual!)).FirstOrDefault(p => p.IsVisible);
            TestAssert.True(history?.LocalButton.IsVisible == true, "no versions in edit history");
            await InvokeButton(history!, "本机版本");
            await WaitUntil(() => panel.IsVisible, "version browser");
            await panel.Pending;
        }

        async Task Match(string value)
        {
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.EditBlocks.Any(b => b.TextBox?.Text == value), "missing " + value);
        }

        void Type(string previous, string text)
        {
            TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox?.Text == previous)));
            vm.UpdateDraft(text, vm.BoxDraft!.Style);
        }

        await Open();
        await Browse();
        Capture(layout, "versions-optin");
        await InvokeButton(panel, "为此文件开启");
        await WaitUntil(() => vm.HasLocalVersions && panel.Preview.Source != null, "local version preview");
        await InvokeButton(panel, "版本预览下一页");
        await panel.Pending;
        TestAssert.True(vm.CurrentPageNumber == 1 && panel.PageStatus.Text == "2 / 2");
        await InvokeButton(panel, "关闭本机版本");
        Type("Inkboard PDF Studio", "Saved work");
        TestAssert.True(await vm.SaveDocumentAsync(), vm.RecognitionMessage);
        await Match("Saved work");
        var saved = File.ReadAllBytes(path);
        await Open();
        TestAssert.True(layout.TryPdfHistoryShortcut(Key.Z, ModifierKeys.Control));
        TestAssert.True(await vm.ActiveVersionSwitch && vm.HasUnsavedChanges, vm.RecognitionMessage);
        await Match("Inkboard PDF Studio");
        TestAssert.True(layout.TryPdfHistoryShortcut(Key.Y, ModifierKeys.Control));
        TestAssert.True(await vm.ActiveVersionSwitch && !vm.HasUnsavedChanges);
        await Match("Saved work");
        Type("Saved work", "Recovery");
        await WaitUntil(() => vm.Versions?.Recovery is { } draft &&
            Directory.EnumerateFiles(Path.Combine(folder, "cache"), "*." + draft.Id.ToString("N") + ".ivocr").Any(),
            "idle PDF and recognition draft");
        TestAssert.True(vm.HasDraftChanges && vm.BoxDraft?.Text == "Recovery" && vm.CanUndo);
        await Open();
        TestAssert.True(vm.HasPendingRecovery && !vm.HasUnsavedChanges);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        await Browse();
        TestAssert.True(panel.Restore.IsEnabled && panel.Preview.Source != null && panel.Timeline.Items.Count == 3, vm.VersionMessage);
        Capture(layout, "versions-dark");
        await InvokeButton(panel, "丢弃暂存");
        await InvokeButton(panel, "取消");
        TestAssert.True(vm.HasPendingRecovery);
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        await Settle();
        Capture(layout, "versions-light");
        await InvokeButton(panel, "恢复到工作区");
        TestAssert.True(await vm.ActiveVersionSwitch, vm.RecognitionMessage);
        await Match("Recovery");
        TestAssert.True(vm.RememberedPageCount == 2 &&
            (await vm.ReadTextPageAsync(2))!.Lines.Any(l => l.Text == "HELLO WORLD" && l.HasOcr));
        TestAssert.True(!panel.IsVisible && !vm.HasPendingRecovery && vm.HasUnsavedChanges);
        TestAssert.True(File.ReadAllBytes(path).SequenceEqual(saved), "restoration wrote the original file");
        TestAssert.True(layout.TryPdfHistoryShortcut(Key.Z, ModifierKeys.Control) && await vm.ActiveVersionSwitch);
        await Match("Saved work");
        TestAssert.True(layout.TryPdfHistoryShortcut(Key.Y, ModifierKeys.Control) && await vm.ActiveVersionSwitch);
        await Match("Recovery");
        TestAssert.True(await vm.SaveDocumentAsync());
        await vm.ActiveOcrCache;
        TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount == 2, "recovered OCR after saving");
        await Open();
        await Match("Recovery");
        TestAssert.True(vm.Versions?.Saved.Length == 3 && vm.Versions.Recovery == null);
        await Browse();
        await InvokeButton(panel, "关闭并清除");
        TestAssert.True(vm.HasLocalVersions);
        await InvokeButton(panel, "确认关闭并清除");
        await WaitUntil(() => !vm.HasLocalVersions, "removing encrypted versions");
        await InvokeButton(panel, "关闭本机版本");
        await Open();
        TestAssert.True(!vm.CanUndo && !vm.HasPendingRecovery && vm.Studio.Boxes.Single().Text == "Recovery");
        Console.WriteLine("VERSIONS WPF real popup, opt-in, preview page, cold Ctrl+Z/Y, 10s idle draft with two OCR pages, dark/light, explicit save, OCR preference and removal OK");
    }
}
