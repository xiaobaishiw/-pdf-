using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Queue an Input-priority button invocation 85ms into a known sheet.
    // Separate time to acknowledge the request from time to release the file.
    private static async Task CancelHandoutAtSheet(EditorLayout layout, EditorViewModel vm, string output,
        int[] pages, int index)
    {
        var study = layout.Study;
        var dispatcher = layout.Dispatcher;
        var original = "prior student copy"u8.ToArray();
        File.WriteAllBytes(output, original);
        var files = Directory.GetFiles(Path.GetDirectoryName(output)!).Order().ToArray();
        var clock = Stopwatch.StartNew();
        long start = -1, sent = -1, delivered = -1, acknowledged = -1;
        Task? click = null;
        async Task PostCancel()
        {
            await Task.Delay(85).ConfigureAwait(false);
            sent = clock.ElapsedMilliseconds;
            await dispatcher.InvokeAsync(() =>
            {
                delivered = clock.ElapsedMilliseconds;
                var button = Find<Button>(layout.RecognitionNotice).Single(b =>
                    b.IsVisible && AutomationProperties.GetName(b) == "取消或关闭");
                TestAssert.True(button.IsEnabled && vm.IsExporting);
                ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            }, DispatcherPriority.Input);
        }
        void TrackProgress(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(vm.WorkspaceMessage) || !vm.IsExporting) return;
            if (vm.WorkspaceMessage.Contains("正在取消导出"))
                acknowledged = clock.ElapsedMilliseconds;
            else if (click == null && vm.WorkspaceMessage.Contains($"原第 {pages[index-1]} 页"))
            {
                start = clock.ElapsedMilliseconds;
                click = PostCancel();
            }
            else TestAssert.True(acknowledged == -1, "Queued progress replaced the cancellation message.");
        }
        vm.PropertyChanged += TrackProgress;
        try
        {
            await InvokeButton(study, "导出讲义 PDF");
            var accepted = await study.ActiveReviewExport;
            long finished = clock.ElapsedMilliseconds;
            TestAssert.True(click != null, "The target phase was never reached.");
            await click!;
            TestAssert.True(!accepted && !vm.IsExporting && vm.WorkspaceMessage.Contains("已取消导出") &&
                acknowledged >= delivered && delivered >= sent && sent >= start);
            TestAssert.True(FileContent.Matches(output, original) &&
                files.SequenceEqual(Directory.GetFiles(Path.GetDirectoryName(output)!).Order()),
                "Cancellation replaced the target or left temporary files.");
            TestAssert.True(study.CreateHandout.IsVisible && study.CreateHandout.IsEnabled);
            Console.WriteLine($"PASS CANCEL sheet={index}/{pages.Length} posted after={sent-start}ms queue={delivered-sent}ms feedback={acknowledged-sent}ms finished={finished-sent}ms original target preserved");
        }
        finally { vm.PropertyChanged -= TrackProgress; }
    }
}
