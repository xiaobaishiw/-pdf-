# Folder management implementation plan

## Goal

Turn the local document library into a safe, multi-level folder manager with named creation, rename, colors, move, delete, navigation, and persisted presentation metadata.

## Plan

- [completed] Audit the current folder service and home-page folder controls.
- [completed] Add safe folder operations and persistent color metadata.
- [completed] Add creation, rename, color, move, and delete UI actions with confirmation.
- [completed] Add service, view-model, and template regressions.
- [completed] Run formatting and diff checks after the final source pass.

## Guardrails

- Folder targets must always remain below the library root.
- Move cannot target the folder itself or one of its descendants.
- Delete only removes an empty folder after explicit confirmation.
- Metadata follows a folder when it is renamed or moved and is removed on delete.

## Verification

- Solution build: 0 warnings, 0 errors.
- Full custom test harness: all suites pass, including folder management regressions.
- Debug startup smoke test: application remained alive for five seconds.
- Formatter verification and diff whitespace checks passed; Git reports only existing LF/CRLF conversion notices.
