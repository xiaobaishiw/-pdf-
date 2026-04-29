# Offline OCR and Selection Scroll Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the current OCR fallback with a true offline local engine and make the selected-text panel reliably scrollable when the recognized text is long.

**Architecture:** Keep the existing selection flow in `EditorViewModel` and `PdfWorkspace` intact. Swap the OCR service implementation to Tesseract, load language data from `src/InkboardPdfStudio/tessdata/`, and add a small wheel-scroll handler for the selected-text `TextBox` so long text can be browsed without affecting the page viewer.

**Tech Stack:** WPF, .NET 10, Tesseract OCR, existing test harness.

---

### Task 1: Offline OCR service

**Files:**
- Modify: `src/InkboardPdfStudio/Services/Documents/WindowsOfflineOcrService.cs`
- Modify: `src/InkboardPdfStudio/InkboardPdfStudio.csproj`
- Add: `src/InkboardPdfStudio/tessdata/eng.traineddata`
- Add: `src/InkboardPdfStudio/tessdata/chi_sim.traineddata`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/WindowsOfflineOcrServiceTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
var service = new WindowsOfflineOcrService();
var result = service.RecognizeAsync(pageImage, new Rect(0, 0, 800, 200), new Size(800, 200)).GetAwaiter().GetResult();

TestAssert.True(result.Text.Length > 0);
TestAssert.True(result.HighlightBounds.Count > 0);
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: fail in the OCR test because the current implementation still depends on the missing Windows OCR engine.

- [ ] **Step 3: Write minimal implementation**

Use `TesseractEngine` with `eng+chi_sim`, load `Pix` from the rendered crop, and map `PageIteratorLevel.Word` bounding boxes back to display coordinates.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: OCR test passes and highlight bounds are returned.

### Task 2: Selected-text scroll behavior

**Files:**
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Views/PdfWorkspaceTemplateTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
TestAssert.True(source.Contains("SelectedTextBox_PreviewMouseWheel"));
TestAssert.True(source.Contains("ScrollToLine"));
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: the selected-text scroll test fails because the handler does not exist yet.

- [ ] **Step 3: Write minimal implementation**

Add a `PreviewMouseWheel` handler to the selected-text `TextBox` and scroll the control by line while preserving selection and read-only behavior.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: the selected-text panel can be scrolled with the wheel and the test suite stays green.
