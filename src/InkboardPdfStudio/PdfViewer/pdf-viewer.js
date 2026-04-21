import * as pdfjsLib from "./pdfjs/build/pdf.mjs?v=20260417-3";
import {
  EventBus,
  GenericL10n,
  PDFLinkService,
  PDFViewer,
  ScrollMode,
  SpreadMode
} from "./pdfjs/web/pdf_viewer.mjs?v=20260417-3";

const PDF_URL = "./document.pdf?v=20260417-3";
const PDFJS_ROOT = "./pdfjs";
const MIN_SCALE = 0.2;
const MAX_SCALE = 4.0;
const ZOOM_STEP = 0.1;

pdfjsLib.GlobalWorkerOptions.workerSrc = `${PDFJS_ROOT}/build/pdf.worker.mjs?v=20260417-3`;

const viewerContainer = document.getElementById("viewerContainer");
const viewerElement = document.getElementById("viewer");
const eventBus = new EventBus();
const linkService = new PDFLinkService({ eventBus });
const l10n = new GenericL10n();

const pdfViewer = new PDFViewer({
  container: viewerContainer,
  viewer: viewerElement,
  eventBus,
  linkService,
  l10n,
  textLayerMode: 1,
  removePageBorders: false,
  useOnlyCssZoom: true,
  imageResourcesPath: `${PDFJS_ROOT}/web/images/`
});

linkService.setViewer(pdfViewer);

function applyInteractionMode(allowTextSelection) {
  const allowSelection = Boolean(allowTextSelection);
  viewerElement.classList.toggle("noUserSelect", !allowSelection);
  viewerElement.style.userSelect = allowSelection ? "" : "none";

  if (!allowSelection && typeof window.getSelection === "function") {
    const selection = window.getSelection();
    if (selection && !selection.isCollapsed) {
      selection.removeAllRanges();
    }
  }
}

applyInteractionMode(false);

let pdfDocument = null;
let currentLoadTask = null;
let stateQueued = false;
let lastPointerX = Number.NaN;
let lastPointerY = Number.NaN;
let activeInkPointerPageNumber = -1;
const inkStateCache = new Map();
const inkRenderQueue = new Set();
let inkRenderQueued = false;

function applyTheme(theme) {
  if (typeof window.inkboardApplyTheme === "function") {
    window.inkboardApplyTheme(theme);
  }
}

function postViewerMessage(message) {
  if (!window.chrome?.webview) {
    return;
  }

  window.chrome.webview.postMessage(message);
}

postViewerMessage({
  kind: "boot",
  href: location.href,
  readyState: document.readyState
});

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function getViewerViewportSize() {
  const rect = viewerContainer.getBoundingClientRect();
  const width = rect.width || viewerContainer.clientWidth || viewerElement.clientWidth || window.innerWidth || 0;
  const height = rect.height || viewerContainer.clientHeight || viewerElement.clientHeight || window.innerHeight || 0;
  return { width, height };
}

function getViewerViewportCenter() {
  const { width, height } = getViewerViewportSize();
  return {
    x: width / 2,
    y: height / 2
  };
}

function getViewerAnchorFromClient(clientX, clientY) {
  const rect = viewerContainer.getBoundingClientRect();
  const { width, height } = getViewerViewportSize();

  return {
    x: clamp(clientX - rect.left, 0, width),
    y: clamp(clientY - rect.top, 0, height)
  };
}

function updateLastPointer(event) {
  const anchor = getViewerAnchorFromClient(event.clientX, event.clientY);
  lastPointerX = anchor.x;
  lastPointerY = anchor.y;
}

function queueState() {
  if (stateQueued) {
    return;
  }

  stateQueued = true;
  requestAnimationFrame(() => {
    stateQueued = false;
    postState();
  });
}

function getCurrentPageRect() {
  const currentPage = pdfViewer.currentPageNumber || 1;
  const pageView = pdfViewer._pages?.[currentPage - 1];
  const rect = getPageRectForPageView(pageView);
  if (!rect) {
    return null;
  }

  return {
    left: rect.left,
    top: rect.top,
    width: rect.width,
    height: rect.height
  };
}

function postState() {
  if (!pdfDocument) {
    return;
  }

  postViewerMessage({
    kind: "state",
    pageNumber: pdfViewer.currentPageNumber || 1,
    pageCount: pdfDocument.numPages || 0,
    scale: pdfViewer.currentScale || 1,
    scaleValue: pdfViewer.currentScaleValue || "page-width",
    scrollTop: viewerContainer.scrollTop,
    scrollLeft: viewerContainer.scrollLeft,
    containerWidth: viewerContainer.clientWidth,
    containerHeight: viewerContainer.clientHeight,
    pageRect: getCurrentPageRect()
  });
}

function postReady() {
  postViewerMessage({
    kind: "ready",
    pageNumber: pdfViewer.currentPageNumber || 1,
    pageCount: pdfDocument?.numPages || 0,
    scale: pdfViewer.currentScale || 1
  });
}

function getPageRectForPageView(pageView) {
  if (!pageView?.div) {
    return null;
  }

  return pageView.div.querySelector?.(".canvasWrapper")?.getBoundingClientRect?.() ||
    pageView.div.getBoundingClientRect?.() ||
    null;
}

function getPageNumberForPageView(pageView) {
  const pageNumber = Number(pageView?.div?.dataset?.pageNumber ?? pageView?.id ?? 0);
  return Number.isFinite(pageNumber) && pageNumber > 0 ? pageNumber : 0;
}

function getInkState(pageNumber) {
  const safePageNumber = clamp(Math.round(Number(pageNumber) || 1), 1, pdfDocument?.numPages || Math.max(pageNumber || 1, 1));
  let state = inkStateCache.get(safePageNumber);
  if (!state) {
    state = {
      surfaceWidth: 0,
      surfaceHeight: 0,
      strokes: [],
      previewStroke: null,
      pointer: null,
      canvas: null,
      resizeObserver: null
    };
    inkStateCache.set(safePageNumber, state);
  }

  return state;
}

function clearInkState() {
  for (const state of inkStateCache.values()) {
    if (state.resizeObserver) {
      try {
        state.resizeObserver.disconnect();
      } catch {
        // Ignore observer teardown issues while the viewer is reloading.
      }
      state.resizeObserver = null;
    }

    if (state.canvas?.isConnected) {
      state.canvas.remove();
    }
  }

  inkStateCache.clear();
  inkRenderQueue.clear();
  inkRenderQueued = false;
  activeInkPointerPageNumber = -1;
}

function normalizeInkPoint(point) {
  return {
    x: Number(point?.x ?? point?.X) || 0,
    y: Number(point?.y ?? point?.Y) || 0,
    pressure: Number(point?.pressure ?? point?.Pressure) || 0
  };
}

function normalizeInkStroke(stroke) {
  if (!stroke) {
    return null;
  }

  const points = Array.isArray(stroke.points ?? stroke.Points) ? (stroke.points ?? stroke.Points).map(normalizeInkPoint) : [];
  if (points.length === 0) {
    return null;
  }

  return {
    points,
    style: {
      r: Number(stroke.style?.r ?? stroke.style?.R) || 0,
      g: Number(stroke.style?.g ?? stroke.style?.G) || 0,
      b: Number(stroke.style?.b ?? stroke.style?.B) || 0,
      a: Number(stroke.style?.a ?? stroke.style?.A) || 255,
      width: Number(stroke.style?.width ?? stroke.style?.Width) || 1,
      height: Number(stroke.style?.height ?? stroke.style?.Height) || Number(stroke.style?.width ?? stroke.style?.Width) || 1,
      isHighlighter: Boolean(stroke.style?.isHighlighter ?? stroke.style?.IsHighlighter),
      ignorePressure: Boolean(stroke.style?.ignorePressure ?? stroke.style?.IgnorePressure)
    }
  };
}

function queueInkRender(pageNumber) {
  if (!Number.isFinite(Number(pageNumber)) || Number(pageNumber) <= 0) {
    return;
  }

  inkRenderQueue.add(Math.round(Number(pageNumber)));
  if (inkRenderQueued) {
    return;
  }

  inkRenderQueued = true;
  requestAnimationFrame(() => {
    inkRenderQueued = false;
    const pending = [...inkRenderQueue];
    inkRenderQueue.clear();
    for (const pendingPage of pending) {
      renderInkLayer(pendingPage);
    }
  });
}

function queueInkRenderAll() {
  for (const pageNumber of inkStateCache.keys()) {
    inkRenderQueue.add(pageNumber);
  }

  if (inkStateCache.size === 0) {
    return;
  }

  if (inkRenderQueued) {
    return;
  }

  inkRenderQueued = true;
  requestAnimationFrame(() => {
    inkRenderQueued = false;
    const pending = [...inkRenderQueue];
    inkRenderQueue.clear();
    for (const pendingPage of pending) {
      renderInkLayer(pendingPage);
    }
  });
}

function ensureInkLayer(pageView) {
  const pageNumber = getPageNumberForPageView(pageView);
  if (pageNumber <= 0 || !pageView?.div) {
    return null;
  }

  const state = getInkState(pageNumber);
  let canvas = state.canvas;
  if (!canvas || !canvas.isConnected) {
    canvas = document.createElement("canvas");
    canvas.className = "inkboard-page-ink-layer";
    canvas.setAttribute("aria-hidden", "true");
    canvas.style.position = "absolute";
    canvas.style.inset = "0";
    canvas.style.pointerEvents = "none";
    canvas.style.width = "100%";
    canvas.style.height = "100%";
    canvas.style.zIndex = "20";
    pageView.div.appendChild(canvas);
    state.canvas = canvas;

    if (typeof ResizeObserver === "function" && !state.resizeObserver) {
      state.resizeObserver = new ResizeObserver(() => queueInkRender(pageNumber));
      state.resizeObserver.observe(pageView.div);
    }
  }

  return canvas;
}

function buildInkStrokeGeometry(stroke) {
  const points = stroke?.points ?? [];
  const style = stroke?.style ?? {};
  const colorAlpha = clamp((Number(style.a ?? style.A) || 255) / 255, 0, 1);
  const opacity = clamp(colorAlpha, 0, 1);
  return {
    points,
    color: `rgba(${clamp(Number(style.r ?? style.R) || 0, 0, 255)}, ${clamp(Number(style.g ?? style.G) || 0, 0, 255)}, ${clamp(Number(style.b ?? style.B) || 0, 0, 255)}, ${opacity})`,
    width: Math.max(0.25, Number(style.width ?? style.Width) || 1),
    isHighlighter: Boolean(style.isHighlighter ?? style.IsHighlighter)
  };
}

function drawInkStroke(ctx, stroke) {
  const geometry = buildInkStrokeGeometry(stroke);
  if (geometry.points.length === 0) {
    return;
  }

  ctx.save();
  ctx.globalCompositeOperation = geometry.isHighlighter ? "multiply" : "source-over";
  ctx.strokeStyle = geometry.color;
  ctx.fillStyle = geometry.color;
  ctx.lineWidth = geometry.width;
  ctx.lineCap = "round";
  ctx.lineJoin = "round";
  ctx.beginPath();

  if (geometry.points.length === 1) {
    const point = geometry.points[0];
    ctx.arc(point.x, point.y, Math.max(0.5, geometry.width / 2), 0, Math.PI * 2);
    ctx.fill();
    ctx.restore();
    return;
  }

  ctx.moveTo(geometry.points[0].x, geometry.points[0].y);
  if (geometry.points.length === 2) {
    ctx.lineTo(geometry.points[1].x, geometry.points[1].y);
  } else {
    for (let index = 1; index < geometry.points.length - 1; index++) {
      const previous = geometry.points[index];
      const next = geometry.points[index + 1];
      const midX = (previous.x + next.x) / 2;
      const midY = (previous.y + next.y) / 2;
      ctx.quadraticCurveTo(previous.x, previous.y, midX, midY);
    }

    const lastPoint = geometry.points[geometry.points.length - 1];
    ctx.lineTo(lastPoint.x, lastPoint.y);
  }

  ctx.stroke();
  ctx.restore();
}

function drawInkPointer(ctx, pointer, scaleX, scaleY) {
  if (!pointer || !Number.isFinite(pointer.x) || !Number.isFinite(pointer.y)) {
    return;
  }

  const safeScaleX = Math.max(scaleX, 0.0001);
  const safeScaleY = Math.max(scaleY, 0.0001);
  const safeScale = Math.max(Math.min(safeScaleX, safeScaleY), 0.0001);
  const outerRadiusX = Math.max(4, 9 / safeScaleX);
  const outerRadiusY = Math.max(4, 9 / safeScaleY);
  const innerRadiusX = Math.max(1.5, 2.3 / safeScaleX);
  const innerRadiusY = Math.max(1.5, 2.3 / safeScaleY);
  const strokeWidth = Math.max(1, 1.4 / safeScale);

  ctx.save();
  ctx.globalCompositeOperation = "source-over";
  ctx.fillStyle = "rgba(255, 255, 255, 0.13)";
  ctx.strokeStyle = "rgba(30, 92, 78, 0.98)";
  ctx.lineWidth = strokeWidth;
  ctx.beginPath();
  ctx.ellipse(pointer.x, pointer.y, outerRadiusX, outerRadiusY, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.stroke();

  ctx.fillStyle = pointer.isContact ? "rgba(30, 92, 78, 0.98)" : "rgba(30, 92, 78, 0.84)";
  ctx.beginPath();
  ctx.ellipse(pointer.x, pointer.y, innerRadiusX, innerRadiusY, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

function renderInkLayer(pageNumber) {
  const state = inkStateCache.get(pageNumber);
  if (!state) {
    return;
  }

  const pageView = pdfViewer._pages?.[pageNumber - 1];
  if (!pageView?.div) {
    return;
  }

  const canvas = ensureInkLayer(pageView);
  if (!canvas) {
    return;
  }

  const pageWidth = pageView.div.clientWidth || pageView.viewport?.width || 0;
  const pageHeight = pageView.div.clientHeight || pageView.viewport?.height || 0;
  if (pageWidth <= 0 || pageHeight <= 0) {
    return;
  }

  const dpr = window.devicePixelRatio || 1;
  const pixelWidth = Math.max(1, Math.round(pageWidth * dpr));
  const pixelHeight = Math.max(1, Math.round(pageHeight * dpr));
  if (canvas.width !== pixelWidth || canvas.height !== pixelHeight) {
    canvas.width = pixelWidth;
    canvas.height = pixelHeight;
  }

  const ctx = canvas.getContext("2d");
  if (!ctx) {
    return;
  }

  const surfaceWidth = state.surfaceWidth > 0 ? state.surfaceWidth : pageWidth;
  const surfaceHeight = state.surfaceHeight > 0 ? state.surfaceHeight : pageHeight;
  const scaleX = surfaceWidth > 0 ? pageWidth / surfaceWidth : 1;
  const scaleY = surfaceHeight > 0 ? pageHeight / surfaceHeight : 1;

  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.setTransform(dpr * scaleX, 0, 0, dpr * scaleY, 0, 0);

  for (const stroke of state.strokes) {
    drawInkStroke(ctx, stroke);
  }

  if (state.previewStroke) {
    drawInkStroke(ctx, state.previewStroke);
  }

  if (state.pointer) {
    drawInkPointer(ctx, state.pointer, scaleX, scaleY);
  }
}

function renderAllInkLayers() {
  for (const pageNumber of inkStateCache.keys()) {
    renderInkLayer(pageNumber);
  }
}

function setInkPageState(message) {
  const pageNumber = clamp(Math.round(Number(message.pageNumber) || 1), 1, pdfDocument?.numPages || Math.max(1, Number(message.pageNumber) || 1));
  const state = getInkState(pageNumber);
  state.surfaceWidth = Number(message.surfaceWidth) || state.surfaceWidth;
  state.surfaceHeight = Number(message.surfaceHeight) || state.surfaceHeight;
  state.strokes = Array.isArray(message.strokes) ? message.strokes.map(normalizeInkStroke).filter(Boolean) : [];
  state.previewStroke = null;
  queueInkRender(pageNumber);
}

function setInkPreview(message) {
  const pageNumber = clamp(Math.round(Number(message.pageNumber) || 1), 1, pdfDocument?.numPages || Math.max(1, Number(message.pageNumber) || 1));
  const state = getInkState(pageNumber);
  state.surfaceWidth = Number(message.surfaceWidth) || state.surfaceWidth;
  state.surfaceHeight = Number(message.surfaceHeight) || state.surfaceHeight;
  state.previewStroke = normalizeInkStroke(message.stroke);
  queueInkRender(pageNumber);
}

function normalizeInkPointer(message) {
  if (!message) {
    return null;
  }

  const x = Number(message.x ?? message.X);
  const y = Number(message.y ?? message.Y);
  if (!Number.isFinite(x) || !Number.isFinite(y)) {
    return null;
  }

  return {
    x,
    y,
    isContact: Boolean(message.isContact ?? message.IsContact)
  };
}

function setInkPointer(message) {
  const pageNumber = clamp(Math.round(Number(message.pageNumber) || 1), 1, pdfDocument?.numPages || Math.max(1, Number(message.pageNumber) || 1));
  const state = getInkState(pageNumber);
  state.surfaceWidth = Number(message.surfaceWidth) || state.surfaceWidth;
  state.surfaceHeight = Number(message.surfaceHeight) || state.surfaceHeight;

  const pointer = normalizeInkPointer(message);
  if (!pointer) {
    return;
  }

  if (activeInkPointerPageNumber > 0 && activeInkPointerPageNumber !== pageNumber) {
    const previousState = inkStateCache.get(activeInkPointerPageNumber);
    if (previousState?.pointer) {
      previousState.pointer = null;
      queueInkRender(activeInkPointerPageNumber);
    }
  }

  activeInkPointerPageNumber = pageNumber;
  state.pointer = pointer;
  queueInkRender(pageNumber);
}

function clearInkPointer() {
  if (activeInkPointerPageNumber > 0) {
    const state = inkStateCache.get(activeInkPointerPageNumber);
    if (state?.pointer) {
      state.pointer = null;
      queueInkRender(activeInkPointerPageNumber);
    }
  }

  activeInkPointerPageNumber = -1;
}

function applyZoomAtAnchor(targetScale, anchorX, anchorY) {
  const oldScale = pdfViewer.currentScale || 1;
  const newScale = clamp(targetScale, MIN_SCALE, MAX_SCALE);
  if (Math.abs(newScale - oldScale) < 0.0001) {
    return;
  }

  const { width, height } = getViewerViewportSize();
  const safeAnchorX = clamp(anchorX, 0, width);
  const safeAnchorY = clamp(anchorY, 0, height);
  pdfViewer.updateScale({
    scaleFactor: newScale / oldScale,
    origin: [safeAnchorX, safeAnchorY]
  });
  queueState();
}

function postZoomShortcut(delta, anchorX, anchorY, source) {
  postViewerMessage({
    kind: "zoomShortcut",
    delta,
    anchorX,
    anchorY,
    source
  });
}

async function loadDocument() {
  if (currentLoadTask) {
    try {
      await currentLoadTask.destroy();
    } catch {
      // Ignore cancellation errors while replacing the current document.
    }
  }

  pdfDocument = null;
  lastPointerX = Number.NaN;
  lastPointerY = Number.NaN;
  clearInkState();
  postViewerMessage({
    kind: "load-start",
    url: PDF_URL
  });
  currentLoadTask = pdfjsLib.getDocument({
    url: PDF_URL,
    cMapUrl: `${PDFJS_ROOT}/cmaps/`,
    cMapPacked: true,
    iccUrl: `${PDFJS_ROOT}/iccs/`,
    standardFontDataUrl: `${PDFJS_ROOT}/standard_fonts/`,
    wasmUrl: `${PDFJS_ROOT}/wasm/`
  });

  try {
    pdfDocument = await currentLoadTask.promise;
    pdfViewer.setDocument(pdfDocument);
    linkService.setDocument(pdfDocument, null);
    postViewerMessage({
      kind: "load-success",
      pageCount: pdfDocument.numPages || 0
    });
  } catch (error) {
    if (window.chrome?.webview) {
      window.chrome.webview.postMessage({
        kind: "error",
        message: error?.message ?? String(error)
      });
    }
    throw error;
  }
}

eventBus.on("pagesinit", () => {
  pdfViewer.scrollMode = ScrollMode.VERTICAL;
  pdfViewer.spreadMode = SpreadMode.NONE;
  pdfViewer.currentScaleValue = "page-width";
  pdfViewer.currentPageNumber = 1;
  viewerContainer.focus();
  postReady();
  queueState();
  queueInkRenderAll();
});

eventBus.on("pagechanging", queueState);
eventBus.on("scalechanging", queueState);
eventBus.on("updateviewarea", queueState);
eventBus.on("pagesloaded", queueState);
eventBus.on("pagechanging", queueInkRenderAll);
eventBus.on("scalechanging", queueInkRenderAll);
eventBus.on("updateviewarea", queueInkRenderAll);
eventBus.on("pagesloaded", queueInkRenderAll);

viewerContainer.addEventListener("pointerdown", updateLastPointer, { passive: true });
viewerContainer.addEventListener("pointermove", updateLastPointer, { passive: true });
viewerContainer.addEventListener("mousemove", updateLastPointer, { passive: true });
viewerContainer.addEventListener("scroll", queueState, { passive: true });
window.addEventListener("resize", queueState);
window.addEventListener("resize", queueInkRenderAll);
viewerContainer.addEventListener("wheel", (event) => {
  if (!event.ctrlKey || event.altKey || event.metaKey) {
    return;
  }

  event.preventDefault();
  event.stopPropagation();

  const anchor = getViewerAnchorFromClient(event.clientX, event.clientY);
  postZoomShortcut(event.deltaY < 0 ? ZOOM_STEP : -ZOOM_STEP, anchor.x, anchor.y, "wheel");
}, { capture: true, passive: false });

window.addEventListener("keydown", (event) => {
  if (!event.ctrlKey || event.altKey || event.metaKey) {
    return;
  }

  if (event.key === "s" || event.key === "S" || event.code === "KeyS") {
    event.preventDefault();
    event.stopPropagation();
    postViewerMessage({ kind: "saveShortcut" });
  }
}, true);

window.chrome?.webview?.addEventListener("message", (event) => {
  const message = event.data ?? {};

  switch (message.type) {
    case "setPage": {
      const pageNumber = clamp(Math.round(Number(message.pageNumber) || 1), 1, pdfDocument?.numPages || 1);
      pdfViewer.currentPageNumber = pageNumber;
      queueState();
      break;
    }
    case "setScale": {
      if (typeof message.scaleValue === "string" && message.scaleValue.length > 0) {
        pdfViewer.currentScaleValue = message.scaleValue;
      } else {
        const scale = clamp(Number(message.scale) || 1, MIN_SCALE, MAX_SCALE);
        pdfViewer.currentScale = scale;
      }
      queueState();
      break;
    }
    case "zoomAt": {
      const targetScale = Number(message.targetScale);
      const fallbackCenter = getViewerViewportCenter();
      const anchorX = Number.isFinite(Number(message.anchorX)) ? Number(message.anchorX) : fallbackCenter.x;
      const anchorY = Number.isFinite(Number(message.anchorY)) ? Number(message.anchorY) : fallbackCenter.y;
      const nextScale = Number.isFinite(targetScale) ? targetScale : (pdfViewer.currentScale || 1) + (Number(message.delta) || 0);
      applyZoomAtAnchor(nextScale, anchorX, anchorY);
      break;
    }
    case "zoomShortcut": {
      const delta = Number(message.delta) || 0;
      const fallbackCenter = getViewerViewportCenter();
      const anchorX = Number.isFinite(Number(message.anchorX)) ? Number(message.anchorX) : fallbackCenter.x;
      const anchorY = Number.isFinite(Number(message.anchorY)) ? Number(message.anchorY) : fallbackCenter.y;
      const source = typeof message.source === "string" ? message.source : "";

      if (Math.abs(delta) < 0.0001 && source === "key-reset") {
        applyZoomAtAnchor(1.0, anchorX, anchorY);
        break;
      }

      applyZoomAtAnchor((pdfViewer.currentScale || 1) + delta, anchorX, anchorY);
      break;
    }
    case "scrollBy": {
      const leftDelta = Number(message.leftDelta) || 0;
      const topDelta = Number(message.topDelta) || 0;
      viewerContainer.scrollLeft = Math.max(0, viewerContainer.scrollLeft + leftDelta);
      viewerContainer.scrollTop = Math.max(0, viewerContainer.scrollTop + topDelta);
      queueState();
      break;
    }
    case "scrollTo": {
      viewerContainer.scrollLeft = Math.max(0, Number(message.left) || 0);
      viewerContainer.scrollTop = Math.max(0, Number(message.top) || 0);
      queueState();
      break;
    }
    case "fitWidth": {
      pdfViewer.currentScaleValue = "page-width";
      queueState();
      break;
    }
    case "reload":
      loadDocument().catch(() => {});
      break;
    case "setTheme":
      applyTheme(typeof message.theme === "string" ? message.theme : "light");
      break;
    case "setInteractionMode":
      applyInteractionMode(Boolean(message.allowTextSelection));
      break;
    case "setInkPageState":
      setInkPageState(message);
      break;
    case "setInkPreview":
      setInkPreview(message);
      break;
    case "setInkPointer":
      setInkPointer(message);
      break;
    case "clearInkPointer":
      clearInkPointer();
      break;
    case "clearInkState":
      clearInkState();
      break;
    case "renderInkState":
      renderAllInkLayers();
      break;
    default:
      break;
  }
});

loadDocument()
  .then(() => {
    queueState();
  })
  .catch(() => {
    // Error is already reported to the host.
  });
