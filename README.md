# Inkboard PDF Studio

`Inkboard PDF Studio` is a Windows-first offline PDF handwriting editor designed for pen displays and drawing tablets such as Wacom devices.

## Product direction

The target experience combines:

- A professional PDF markup workflow similar to Drawboard PDF
- A freeform whiteboard workspace similar to OneNote canvas
- Native pen-first interaction with pressure-aware inking
- Two shell modes:
  - `Professional`: full toolbar, page tools, layer controls
  - `Focus`: minimal chrome for full-screen writing and reviewing

## Proposed stack

- UI: `C# + WPF`
- PDF rendering: `PDFium` or `MuPDF` wrapper
- PDF write-back: `iText 7` or `PDFsharp` depending on write fidelity requirements
- Inking engine: `Windows Ink / RealTimeStylus / Wintab bridge`
- Local storage: project metadata in `JSON`, stroke cache in binary or compressed JSON

## Module overview

- `Document`
  - PDF loading, page rasterization, zoom, viewport state
- `Ink`
  - Stroke capture, pressure curve mapping, brush engine, eraser logic
- `Annotation`
  - Selection, moving strokes, lasso, comments, signatures, highlights
- `Export`
  - Overlay export and destructive write-back into the PDF content stream
- `Workspace`
  - Whiteboard mode, mixed PDF + blank canvas notes, notebook sessions
- `Shell`
  - Professional/Focus UI modes, command routing, tool palettes

## Pressure support note

For Wacom support with full pressure levels, the application should avoid relying only on the basic mouse promotion path. The implementation should prefer tablet/stylus packet data through Windows pen APIs and provide a Wintab fallback for devices or drivers that expose richer pressure information there.

## Current state

This repository currently contains the first project skeleton and shell UI so the app can be expanded into a full editor.

## OpenAI model config

If you later wire an OpenAI-powered feature into this app, the shared model default is `gpt-5.5`.

- Override with the `OPENAI_MODEL` environment variable
- The helper lives in `src/InkboardPdfStudio/Services/OpenAI/OpenAiSettings.cs`
- The model resolver falls back to `gpt-5.5` when nothing is configured
