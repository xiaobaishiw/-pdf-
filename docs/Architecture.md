# Architecture Notes

## Product target

The application is meant to behave like a full offline PDF editor with pen-first interaction, while also supporting an infinite whiteboard mode for mixed note-taking.

## Core runtime layers

### 1. Shell layer

- Hosts the main window, dockable panels, command routing, and the two UI modes:
  - `Professional`
  - `Focus`
- Keeps all workspace state local and offline

### 2. Document layer

- Opens PDF files
- Rasterizes visible pages for display
- Tracks zoom, scroll, viewport, page cache, and thumbnails
- Maintains page transforms so ink can stay aligned at every zoom level

### 3. Ink layer

- Captures stylus packets from Windows pen APIs
- Stores strokes in document coordinates, not screen coordinates
- Supports pressure, width curves, opacity, tilt, hover, and eraser-end detection
- Separates logical stroke data from rendered geometry for fast redraw

### 4. Annotation layer

- Adds PDF-aware objects on top of raw strokes:
  - highlights
  - text boxes
  - lasso selection
  - move/resize handles
  - signatures
  - shape tools

### 5. Export layer

- `Overlay export`: renders PDF pages plus overlay ink into a new saved PDF
- `True write-back`: writes vector strokes, images, or flattened page content into the PDF itself

### 6. Whiteboard layer

- Provides an infinite canvas
- Lets users insert PDF pages as movable cards
- Keeps the same inking engine and selection tools as the PDF workspace

## Recommended implementation path

### Milestone 1

- WPF shell
- Professional / Focus mode switching
- Open local PDF
- Render a single page
- Capture mouse and stylus strokes on an overlay canvas

### Milestone 2

- Multi-page navigation
- Zoom and pan
- Undo / redo stroke history
- Pressure-sensitive brush rendering
- Basic eraser

### Milestone 3

- Stroke selection and move
- Highlighter blending
- Text annotations
- Signature preset tool
- Save and reopen local project sessions

### Milestone 4

- Export a new PDF with overlay ink merged in
- Add a dedicated command to commit overlay ink into the PDF output
- Improve coordinate fidelity and page rotation handling

### Milestone 5

- Infinite whiteboard
- Insert PDF pages into whiteboard space
- Multi-document tabs or split views
- More advanced shape and annotation tooling

## Wacom and pressure support

For the target quality level, pressure support should be treated as a first-class subsystem.

- Primary path:
  - Windows stylus packet data
- Fallback path:
  - Wintab integration for devices or driver configurations that expose richer pen data there
- Important requirements:
  - Do not reduce stylus input to mouse events
  - Preserve pressure values at capture time
  - Store enough information to re-render strokes at different zoom levels

## PDF write-back strategy

There should be two save modes because they solve different user needs.

- `Project save`
  - Saves raw editable strokes and session metadata locally
  - Best for later editing
- `Export to PDF`
  - Produces a portable PDF with the visible ink applied
- `Commit into PDF`
  - A stronger export action that embeds the written result into the final PDF output rather than leaving it only as a runtime overlay

## Suggested dependencies later

- PDF rendering:
  - `PdfiumViewer` wrapper or native `PDFium` binding
- PDF writing:
  - `iText 7` if you want the strongest control over content generation
- Input:
  - Windows Ink APIs plus optional Wintab interop

## Local-first rules

- No network dependency in the editor runtime
- All files stored on disk
- No cloud sync assumptions in core architecture
