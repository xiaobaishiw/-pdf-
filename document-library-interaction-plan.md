# Document library interaction correction plan

## Goal

Make recent files a true floating dialog, ensure documents created in a selected
folder are reliably created and refreshed in that folder with document-level
management actions, replace the text-based parent action with compact
back/forward navigation, and publish an execution-ready specification.

## Plan

- [completed] Audit Home view, dialog behavior, document commands, and navigation state.
- [completed] Repair creation/import refresh and add safe document delete/move operations.
- [completed] Replace the parent action with compact backward/forward history controls.
- [completed] Create the consolidated implementation document and regression coverage.
- [completed] Build, run the full harness, and format-check touched files.

## Guardrails

- Preserve all existing uncommitted work.
- Only allow document moves/deletes for supported files inside the library root.
- Do not discard user data if an operation or filesystem action fails.

## Findings

- Recent files are currently an overlay grid inside `HomeView`; it must become an owned modeless WPF window.
- New-document dialogs only default to the current directory. After creation, the document must be materialized through `Home.ImportDocument` before opening so the selected library folder is always refreshed and populated.
- Document move/delete/rename needs a library service API, recent-file path maintenance, and a guard against touching documents that are open in editor tabs.

## Verification

- The `Verify` configuration built both application and custom test runner with 0 warnings and 0 errors.
- The full custom test harness passed, including the added document-management, navigation-history, and floating-window template coverage.
- `dotnet format --verify-no-changes` passed for all touched source and test files.
- The default Debug application build also completed with 0 warnings and 0 errors after the running executable was no longer locked.
