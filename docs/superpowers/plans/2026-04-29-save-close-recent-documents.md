# Save, Close, and Recent Documents Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an unsaved-changes close prompt and make the home page recent-files list update immediately when documents are opened or closed.

**Architecture:** Keep the current WPF/MVVM structure. Add one shared recent-documents service that owns the observable collection shown on the home page, and a small prompt service for the close confirmation dialog. Track document dirtiness inside `EditorViewModel` so close handling can stay deterministic and testable.

**Tech Stack:** WPF, .NET, MVVM view models, `ObservableCollection<T>`, existing custom test harness.

---

### Task 1: Add failing tests

**Files:**
- Modify: `tests/InkboardPdfStudio.Tests/Program.cs`
- Create: `tests/InkboardPdfStudio.Tests/Services/Documents/RecentDocumentsServiceTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/ViewModels/HomeViewModelTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelHandwritingTests.cs`

- [ ] **Step 1: Write the failing tests**

Add coverage for:
- Recent files move to the top when a PDF is opened or closed.
- `HomeViewModel` reflects updates from the shared recent-files collection.
- `EditorViewModel` exposes and clears `HasUnsavedChanges` when ink/comments change and when saving.
- `EditorViewModel` asks the close prompt before discarding unsaved changes.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: failures for the missing recent-files service and dirty-state APIs.

### Task 2: Implement the recent-files service

**Files:**
- Create: `src/InkboardPdfStudio/Services/Documents/IRecentDocumentsService.cs`
- Create: `src/InkboardPdfStudio/Services/Documents/RecentDocumentsService.cs`
- Modify: `src/InkboardPdfStudio/Models/DocumentCardItem.cs` only if needed

- [ ] **Step 1: Write the minimal implementation**

Create a shared observable collection that seeds the home page and exposes `RecordOpened` / `RecordClosed`.

- [ ] **Step 2: Run the targeted tests**

Run: `dotnet test tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj --filter RecentDocumentsServiceTests`
Expected: pass.

### Task 3: Add unsaved-close prompting and dirty tracking

**Files:**
- Create: `src/InkboardPdfStudio/Services/Documents/IUnsavedChangesPromptService.cs`
- Create: `src/InkboardPdfStudio/Services/Documents/MessageBoxUnsavedChangesPromptService.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs`
- Modify: `src/InkboardPdfStudio/MainWindow.xaml.cs`

- [ ] **Step 1: Write the minimal implementation**

Track `HasUnsavedChanges` from ink/comment edits, reset it after save/merge/open, and show a save/discard prompt on close.

- [ ] **Step 2: Run the targeted tests**

Run: `dotnet test tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj --filter EditorViewModel`
Expected: pass.

### Task 4: Verify full suite

**Files:**
- All modified files

- [ ] **Step 1: Run the full test suite**

Run: `dotnet test tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: all tests pass.

- [ ] **Step 2: Build the solution**

Run: `dotnet build src/InkboardPdfStudio.sln`
Expected: build succeeds without new errors.
