# Handwriting System Design

> Goal: Add a fully editable handwriting system for the PDF editor, where save writes editable ink data into the PDF and merge flattens ink into the page content.

## Goal

Build a commercial-style handwriting workflow that works with pen tablets and mouse input, keeps ink editable after save and reopen, and only becomes permanent when the user clicks merge.

## Core Rules

- Save must write ink into the PDF file, but the ink must remain editable after reopening.
- Merge must flatten ink into the PDF page content and remove editability for that content.
- The user must be able to continue editing handwritten ink after saving and reopening the same file.
- No status badge or ink state hint is shown in the UI.
- Existing PDF rendering, text selection, OCR, and page navigation must stay intact.

## Architecture

The system is split into four layers:

- File layer: stores PDF pages plus editable handwriting data in the same file.
- Ink data layer: stores strokes, sampled points, tool type, color, thickness, pressure, page number, and timestamps.
- Rendering layer: draws PDF content below and handwriting on a transparent overlay above it.
- Input layer: routes stylus, pen tablet, mouse, erase, and selection input according to the active tool.

This keeps handwriting independent from the PDF renderer and lets us refresh ink when zoom or page scale changes.

## Save Model

Save uses a dual-write approach:

- Standard PDF annotation layer for basic compatibility.
- Embedded editor-owned handwriting payload for full fidelity restoration.

On open, the editor loads the embedded payload first. If it is missing, the app may fall back to compatible annotation data when possible.

This preserves editability after save and reopen while still writing to the PDF file itself.

## Ink Model

Each stroke is represented as a vector object, not a bitmap.

Stroke data includes:

- Page number
- Tool kind
- Color
- Thickness
- Pressure support flag
- Creation timestamp
- Ordered sampled points

Point sampling should reuse the existing sampler pattern so the system can smooth jitter and reduce noise without losing responsiveness.

## Rendering Model

The workspace uses three visual layers:

- Bottom: rendered PDF page image
- Middle: handwriting overlay
- Top: selection, OCR, and helper overlays

Ink is stored in page coordinates rather than screen coordinates. When zoom changes, the overlay recalculates its display geometry from the stored page-relative data.

## Input Model

Input modes:

- Pen
- Highlighter
- Eraser
- Select
- View

Rules:

- Pen and highlighter create new strokes.
- Eraser removes parts of existing strokes.
- Select is used for selecting and moving ink objects.
- View disables handwriting input and keeps the page as read-only.

Stylus input should be preferred when available so pressure can be captured. Mouse input must still work as a fallback.

## Editing Model

Editing capabilities:

- Undo
- Redo
- Select ink
- Move ink
- Delete ink
- Partial erase

Undo and redo operate on discrete actions such as stroke creation, erase operations, and move operations.

## Merge Model

Merge is a one-way export action:

- Flatten handwriting into the PDF page content.
- Produce a permanent PDF result.
- Remove editability for the flattened ink.

Merge should be separate from save so the user can keep editable ink until they explicitly choose to flatten it.

## UI Placement

Handwriting controls belong in the `开始` ribbon area as a dedicated group.

Suggested controls:

- Pen
- Highlighter
- Eraser
- Lasso
- Color
- Thickness
- Pressure toggle
- Undo
- Redo
- Save
- Merge

The UI must not show an ink status prompt or badge.

## Open and Reopen Behavior

- Opening a PDF restores the editable handwriting layer automatically when the embedded data is present.
- Reopening after save should behave the same as the prior session.
- Merge creates a flattened output, but save keeps editability.

## Non-Goals

- No bitmap-only ink system.
- No always-visible ink status banner.
- No deep refactor of PDF rendering outside the handwriting overlay.
- No removal of the current text selection or OCR pipeline.

## Testing

Add tests for:

- Saving writes editable handwriting payload.
- Reopening restores the saved ink.
- Merge produces flattened output.
- Zoom changes keep strokes anchored to the page.
- Stylus and mouse routing respect the selected tool.

## Rollout Notes

This design should be implemented incrementally:

- First add ink data structures and overlay rendering.
- Then add save/reopen persistence.
- Then add merge flattening.
- Finally add polish for stylus and erase behavior.
