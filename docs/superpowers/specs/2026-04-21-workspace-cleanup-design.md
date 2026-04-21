# Workspace Cleanup Design

## Goal

Reduce workspace disk usage and file noise without changing application behavior, source code, or bundled runtime assets required by `InkboardPdfStudio`.

## Current Workspace Findings

- The largest reclaimable directory is `src/InkboardPdfStudio/bin` at about `144.75 MB`.
- Historical backups under `backups` consume about `39.95 MB`.
- Other generated directories are small but safe to rebuild:
  - `src/InkboardPdfStudio/obj`
  - `obj`
  - `buildtmp`
  - `_buildtemp`
  - `src/InkboardPdfStudio/artifacts`

## Approved Approach

Use a balanced cleanup strategy:

1. Delete generated build output directories that can be recreated by the next build.
2. Compress each existing backup directory into a `.zip` archive in place under `backups`.
3. Delete the original backup directories only after the corresponding archive is created successfully.
4. Add a root `.gitignore` to keep generated directories out of the main workspace going forward.

## In-Scope Changes

- Remove these generated directories if present:
  - `src/InkboardPdfStudio/bin`
  - `src/InkboardPdfStudio/obj`
  - `obj`
  - `buildtmp`
  - `_buildtemp`
  - `src/InkboardPdfStudio/artifacts`
- Archive each top-level directory inside `backups` into a matching `.zip`
- Remove archived backup directories after successful archive creation
- Add `.gitignore` rules for generated build output and temporary folders

## Out-of-Scope Changes

Do not modify or remove:

- Source files under `src`
- Product docs under `docs`
- Project metadata files such as `README.md`, `NuGet.Config`, and the solution file
- PDF viewer runtime assets under `src/InkboardPdfStudio/PdfViewer`
- Local environment caches such as `.nuget`, `.dotnet-cli`, `.dotnet-home`, `.edge-profile`, or `.appdata`
- Functional project behavior, references, or runtime configuration

## Safety Rules

- Archive backups before deleting their source folders
- Verify each archive exists and has non-zero size before deleting the original folder
- Avoid touching any directory outside the approved cleanup list
- Report reclaimed space after cleanup

## Verification

- Measure the target directories before cleanup
- Confirm backup archives exist after compression
- Confirm the approved generated directories are removed
- Measure the target directories again and summarize reclaimed space

## Risks And Mitigations

- Risk: deleting something needed at runtime
  - Mitigation: only remove known generated directories and leave shipped runtime assets untouched
- Risk: losing backup history
  - Mitigation: compress first, verify archive creation, then delete the original backup folders
- Risk: the workspace grows again later
  - Mitigation: add `.gitignore` entries for generated directories
