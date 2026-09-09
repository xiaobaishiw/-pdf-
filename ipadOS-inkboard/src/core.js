export const STORAGE_KEY = "inkboard-ipados-debug-v1";

export const TOOLS = [
  { id: "select", label: "选择", glyph: "⌁" },
  { id: "pen", label: "钢笔", glyph: "✎" },
  { id: "highlighter", label: "荧光笔", glyph: "▰" },
  { id: "eraser", label: "橡皮擦", glyph: "⌫" },
  { id: "shape", label: "形状", glyph: "□" },
  { id: "lasso", label: "套索", glyph: "◌" },
  { id: "comment", label: "批注", glyph: "▤" },
];

export const RIBBON_TABS = ["文件", "开始", "编辑", "注释", "页面", "插入", "视图", "保护"];

export const COLORS = ["#1e2b3b", "#1d62d6", "#d34f45", "#e39a2f", "#35866b", "#8c5bb3"];

export function clampZoom(value) {
  return Math.min(1500, Math.max(25, Math.round(value)));
}

export function makeStroke({ points, tool = "pen", color = "#1e2b3b", thickness = 3, opacity = 1, smooth = true, pageNumber = 1 }) {
  return {
    id: `stroke-${Date.now()}-${Math.random().toString(16).slice(2)}`,
    tool,
    color,
    thickness,
    opacity,
    smooth,
    pageNumber,
    points: points.map((point) => ({
      x: Number(point.x.toFixed(5)),
      y: Number(point.y.toFixed(5)),
      pressure: Number((point.pressure ?? 0.65).toFixed(3)),
      timestampMs: Math.round(point.timestampMs ?? Date.now()),
    })),
  };
}

export function pagePointFromScreen(point, rect, { rotation = 0, zoom = 1 } = {}) {
  const x = (point.x - rect.left) / rect.width;
  const y = (point.y - rect.top) / rect.height;
  const normalizedZoom = Math.max(0.01, zoom);
  const centeredX = (x - 0.5) / normalizedZoom + 0.5;
  const centeredY = (y - 0.5) / normalizedZoom + 0.5;
  switch (((rotation % 360) + 360) % 360) {
    case 90:
      return { x: centeredY, y: 1 - centeredX };
    case 180:
      return { x: 1 - centeredX, y: 1 - centeredY };
    case 270:
      return { x: 1 - centeredY, y: centeredX };
    default:
      return { x: centeredX, y: centeredY };
  }
}

export function remapPageNumbers(items, fromIndex, delta) {
  return items.map((item) => ({ ...item, pageNumber: item.pageNumber >= fromIndex ? item.pageNumber + delta : item.pageNumber }));
}

export function keepRecent(items, max = 40) {
  return [...items].sort((a, b) => b.openedAt - a.openedAt).slice(0, max);
}

export function createInitialState() {
  const now = Date.now();
  return {
    view: "library",
    activeFolder: "全部文档",
    search: "",
    libraryMode: "cards",
    recentOpen: false,
    activeTool: "select",
    activeRibbon: "开始",
    toolSettings: {
      pen: { color: COLORS[0], thickness: 3, opacity: 1, smooth: true },
      highlighter: { color: "#e39a2f", thickness: 18, opacity: 0.38, smooth: true },
    },
    folders: [
      { id: "folder-course", title: "课程资料", color: "#4476ce", parent: "全部文档", count: 12 },
      { id: "folder-research", title: "研究项目", color: "#b76c4d", parent: "全部文档", count: 8 },
      { id: "folder-whiteboard", title: "白板草稿", color: "#7b68b4", parent: "全部文档", count: 4 },
    ],
    documents: [
      { id: "doc-design", kind: "pdf", title: "iPadOS 软件设计开发文档", detail: "24 页 · 2.8 MB", folder: "课程资料", color: "#dce9fb", openedAt: now - 1000 * 60 * 18, pages: 24 },
      { id: "doc-research", kind: "pdf", title: "研究计划与访谈记录", detail: "18 页 · 1.4 MB", folder: "研究项目", color: "#f5e0d8", openedAt: now - 1000 * 60 * 60 * 4, pages: 18 },
      { id: "doc-whiteboard", kind: "whiteboard", title: "产品路线图 · 春季", detail: "白板 · 1600 × 1000", folder: "白板草稿", color: "#e9e1f8", openedAt: now - 1000 * 60 * 60 * 22, pages: 1, background: "dot" },
      { id: "doc-geometry", kind: "pdf", title: "几何练习册", detail: "32 页 · 4.1 MB", folder: "课程资料", color: "#e5f1e9", openedAt: now - 1000 * 60 * 60 * 30, pages: 32 },
      { id: "doc-notes", kind: "whiteboard", title: "会议速记", detail: "白板 · 1600 × 1000", folder: "白板草稿", color: "#f5ecd4", openedAt: now - 1000 * 60 * 60 * 49, pages: 1, background: "grid" },
    ],
    recent: ["doc-design", "doc-research", "doc-whiteboard"],
    editor: null,
    recovery: null,
  };
}

export function loadState(storage = globalThis.localStorage) {
  const initial = createInitialState();
  if (!storage) return initial;
  try {
    const saved = JSON.parse(storage.getItem(STORAGE_KEY) || "null");
    if (!saved) return initial;
    const merged = {
      ...initial,
      ...saved,
      toolSettings: { ...initial.toolSettings, ...saved.toolSettings },
    };
    if (saved.editor) {
      const document = merged.documents.find((item) => item.id === saved.editor.documentId);
      const editorDefaults = editorForDocument(document || { id: saved.editor.documentId || "restored", kind: "pdf", pages: saved.editor.pageCount || 1 });
      merged.editor = {
        ...editorDefaults,
        ...saved.editor,
        shapes: saved.editor.shapes || [],
        history: saved.editor.history || [],
        future: saved.editor.future || [],
        selectedIds: saved.editor.selectedIds || [],
      };
    }
    return merged;
  } catch {
    return initial;
  }
}

export function saveState(state, storage = globalThis.localStorage) {
  if (!storage) return;
  storage.setItem(STORAGE_KEY, JSON.stringify(state));
}

export function editorForDocument(document) {
  return {
    documentId: document.id,
    page: 1,
    pageCount: document.pages || 1,
    zoom: 100,
    pageMode: "single",
    mode: "professional",
    thumbnailOpen: true,
    sidebarOpen: true,
    pages: Array.from({ length: document.pages || 1 }, (_, index) => ({ number: index + 1, label: `第 ${index + 1} 页` })),
    strokes: [],
    shapes: [],
    history: [],
    future: [],
    lassoPath: [],
    selectedIds: [],
    shapeKind: "rectangle",
    notes: document.kind === "whiteboard" ? [{ id: "note-1", x: 0.65, y: 0.25, title: "今天的重点", body: "用 Apple Pencil 写下灵感，再整理成可执行的下一步。", color: "#f9dfa0" }] : [],
  };
}

export function documentById(state, id) {
  return state.documents.find((document) => document.id === id) ?? null;
}

export function filteredDocuments(state) {
  const query = state.search.trim().toLowerCase();
  return state.documents.filter((document) => {
    const folderMatch = state.activeFolder === "全部文档" || document.folder === state.activeFolder;
    const queryMatch = !query || `${document.title} ${document.detail}`.toLowerCase().includes(query);
    return folderMatch && queryMatch;
  });
}
