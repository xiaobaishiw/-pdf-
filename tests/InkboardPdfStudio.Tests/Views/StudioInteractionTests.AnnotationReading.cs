using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Display scaling must not create an edit, consume a redo or change the PDF.
    private static async Task ExerciseReadingAnnotations(EditorLayout layout, EditorViewModel vm, string path)
    {
        StudioTextTests.CreateDocument(path);
        vm.OpenDocument(path);
        vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
        vm.SelectTool(EditorToolKind.Select);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.BeginHistoryTransaction();
        var bounds = new Rect(68 * vm.PageScale, 190 * vm.PageScale, 88 * vm.PageScale, 53 * vm.PageScale);
        TestAssert.True(vm.AddShapeAnnotation(bounds) != null);
        var image = new ImageAnnotationViewModel(1,210,270,130,65,"img-" + Guid.NewGuid().ToString("N"));
        var bitmap = BitmapSource.Create(2,2,96,96,PixelFormats.Bgr32,null,
            new int[] { 0x2D70BE, 0x2668AD, 0xFAE083, 0xD64159 },8);
        bitmap.Freeze();
        image.SetImageForDisplaySize(bitmap,130*vm.PageScale,65*vm.PageScale);
        vm.CurrentPageImageAnnotations.Add(image);
        vm.EndHistoryTransaction();
        TestAssert.True(vm.HasUnsavedChanges && await vm.SaveDocumentAsync());
        var paper = File.ReadAllBytes(path);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } saveTo)
            File.WriteAllBytes(Path.Combine(saveTo,"square-picture-wpf.pdf"),paper);
        vm.OpenDocument(path);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        TestAssert.True(vm.CurrentPageImageAnnotations.Count==1 && vm.CurrentPageShapeAnnotations.Count==1);
        var before = vm.ReviewRevision;
        var changes = 0;
        void Changed(object? _, EventArgs args) => changes++;
        vm.ReviewContentChanged += Changed;
        try
        {
            foreach (var mode in new[] { PageDisplayMode.SinglePage, PageDisplayMode.Continuous })
            {
                vm.SetPageDisplayMode(mode);
                foreach (var factor in new[] { 1.65, .85 })
                {
                    vm.ZoomToPageZoom(factor);
                    await Settle();
                    vm.SelectPage(2);
                    await vm.EnsureCurrentPagePreviewLoadedAsync();
                    await Settle();
                    vm.SelectPage(1);
                    await vm.EnsureCurrentPagePreviewLoadedAsync();
                    await Settle();
                    TestAssert.True(!vm.HasUnsavedChanges && vm.ReviewRevision==before && !vm.CanUndo && !vm.CanRedo,
                        $"Reading changed saved annotations {mode} x{factor}, {before} -> {vm.ReviewRevision}, dirty={vm.HasUnsavedChanges}");
                    var shape = vm.CurrentPageShapeAnnotations.Single();
                    var layer = Find<System.Windows.Controls.Border>(layout).First(b =>
                        ReferenceEquals(b.DataContext, shape) && b.BorderBrush is SolidColorBrush brush &&
                        brush.Color == shape.StrokeColor && b.IsVisible);
                    TestAssert.True(Math.Abs(layer.BorderThickness.Left - shape.StrokeThickness * vm.PageScale) < .01,
                        $"Unexpected border {mode} {vm.PageScale} {layer.BorderThickness}");
                    TestAssert.True(Math.Abs(vm.CurrentPageShapeAnnotations.Single().BaseX-68)<.01 &&
                        vm.CurrentPageImageAnnotations.Single().BaseWidth==130);
                }
            }
        }
        finally { vm.ReviewContentChanged -= Changed; }
        TestAssert.True(changes==0 && FileContent.Matches(path,paper));
        Capture(layout,"objects-reading");
        var size=new Size(vm.CurrentPageLayoutWidth,vm.CurrentPageLayoutHeight);
        ShapeAnnotationViewModel Shape() => vm.CurrentPageShapeAnnotations.Single();
        ImageAnnotationViewModel Picture() => vm.CurrentPageImageAnnotations.Single();
        void Step(Action action, Func<bool> ok)
        {
            TestAssert.True(!vm.HasUnsavedChanges && !ok());
            vm.BeginHistoryTransaction();
            action();
            vm.EndHistoryTransaction();
            TestAssert.True(vm.HasUnsavedChanges && ok() && vm.CanUndo);
            TestAssert.True(vm.Undo() && !ok() && !vm.HasUnsavedChanges);
            vm.ZoomToPageZoom(vm.PageZoom>1 ? .91 : 1.25);
            TestAssert.True(vm.CanRedo && !vm.HasUnsavedChanges);
            TestAssert.True(vm.Redo() && ok() && vm.HasUnsavedChanges && vm.Undo() && !ok() && !vm.HasUnsavedChanges);
        }
        Step(()=>Shape().MoveByDisplayDelta(new Vector(12*vm.PageScale,0),vm.PageScale,size),()=>Shape().BaseX>77);
        Step(()=>Shape().ScaleFromDisplayBounds(new Rect(10,120,178*vm.PageScale,50),vm.PageScale,size),()=>Shape().BaseWidth>160);
        Step(()=>Shape().StrokeColor=Colors.Teal,()=>Shape().StrokeColor==Colors.Teal);
        Step(()=>Picture().MoveByDisplayDelta(new Vector(0,21*vm.PageScale),vm.PageScale,size),()=>Picture().BaseY>285);
        Step(()=>Picture().ScaleBy(1.15,vm.PageScale,size),()=>Picture().BaseWidth>142);
        Step(()=>Picture().RotateBy(27),()=>Picture().Rotation==27);
        Step(()=>Picture().BorderColor=Colors.Coral,()=>Picture().BorderColor==Colors.Coral);
        TestAssert.True(!vm.HasUnsavedChanges && FileContent.Matches(path,paper));
        Console.WriteLine("PASS GEOMETRY WPF two layouts and four zooms, zero content events, seven object edits undo redo and preserved disk");

        // Simulate an external tool keeping the normal PDF annotations only.
        var detached = Path.ChangeExtension(path, "reader.pdf");
        string[] originalAnnotations;
        using (var pdf = new iText.Kernel.Pdf.PdfDocument(new iText.Kernel.Pdf.PdfReader(path),
            new iText.Kernel.Pdf.PdfWriter(detached)))
        {
            var root = pdf.GetCatalog();
            originalAnnotations = pdf.GetPage(1).GetAnnotations()
                .Select(a => a.GetName().ToUnicodeString()).Order().ToArray();
            TestAssert.True(originalAnnotations.Length == 4 && originalAnnotations.Contains("outside") &&
                originalAnnotations.Contains("foreign"));
            var files = pdf.GetAssociatedFiles();
            for (int i = files.Size() - 1; i >= 0; --i)
                if (files.GetAsDictionary(i).ContainsKey(new iText.Kernel.Pdf.PdfName("InkboardOwner"))) files.Remove(i);
            files.SetModified();
            var names = root.GetNameTree(iText.Kernel.Pdf.PdfName.EmbeddedFiles);
            names.RemoveEntry(new iText.Kernel.Pdf.PdfString("InkboardHandwriting.json"));
        }
        var old = File.ReadAllBytes(detached);
        async Task OpenDetached(int expected)
        {
            vm.OpenDocument(detached);
            vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
            vm.ZoomToPageZoom(.9);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.ActiveOcrCache;
            await Settle();
            TestAssert.True(!vm.HasUnsavedChanges && vm.CurrentPageImageAnnotations.Count == 0 &&
                vm.CurrentPageShapeAnnotations.Count == expected);
        }

        await OpenDetached(0);
        Capture(layout, "detached-opened");
        vm.BeginHistoryTransaction();
        TestAssert.True(vm.AddShapeAnnotation(new Rect(44 * vm.PageScale, 101 * vm.PageScale,
            67 * vm.PageScale, 33 * vm.PageScale)) != null);
        vm.EndHistoryTransaction();
        TestAssert.True(vm.CurrentPageShapeAnnotations.Count == 1 && vm.Undo() &&
            vm.CurrentPageShapeAnnotations.Count == 0 && vm.Redo() &&
            vm.CurrentPageShapeAnnotations.Count == 1 && FileContent.Matches(detached, old));
        TestAssert.True(vm.HasUnsavedChanges && await vm.SaveDocumentAsync());
        await OpenDetached(1);
        Capture(layout, "detached-reopened");
        TestAssert.True(FileContent.Matches(path, paper));
        using (var pdf = new iText.Kernel.Pdf.PdfDocument(new iText.Kernel.Pdf.PdfReader(detached)))
        {
            var all = pdf.GetPage(1).GetAnnotations();
            var retained = all.Where(a => !InkboardPdfStudio.Services.PdfEngine.AnnotationDisplay
                .Managed(a.GetPdfObject())).Select(a => a.GetName().ToUnicodeString()).Order();
            TestAssert.True(all.Count == 5 && retained.SequenceEqual(originalAnnotations),
                $"Expected the original Ink, Highlight, Square and Stamp plus a new rectangle. Found {all.Count}.");
        }
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } outDir)
        {
            File.WriteAllBytes(Path.Combine(outDir, "detached-wpf-source.pdf"), old);
            File.Copy(detached, Path.Combine(outDir, "detached-wpf-after.pdf"), true);
        }
        Console.WriteLine("PASS DETACHED WPF removed attachment, Stamp and Square retained, own new shape undo redo save reopen");
    }
}
