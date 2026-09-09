import {
  COLORS,
  RIBBON_TABS,
  STORAGE_KEY,
  TOOLS,
  clampZoom,
  createInitialState,
  documentById,
  editorForDocument,
  filteredDocuments,
  keepRecent,
  loadState,
  makeStroke,
  pagePointFromScreen,
  saveState,
} from "./core.js";

const app = document.querySelector("#app");
const toast = document.querySelector("#toast");
let state = loadState();
let drawing = null;
let moving = null;
let toastTimer = null;

const escapeHtml = (value) => String(value).replace(/[&<>'"]/g, (char) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "'": "&#39;", '"': "&quot;" })[char]);
const icon = (symbol, label = "") => `<span class="icon" aria-hidden="true">${symbol}</span>${label ? `<span>${label}</span>` : ""}`;
const activeDoc = () => (state.editor ? documentById(state, state.editor.documentId) : null);
const activeTool = () => TOOLS.find((tool) => tool.id === state.activeTool) ?? TOOLS[0];
const isWhiteboard = () => activeDoc()?.kind === "whiteboard";
const currentPage = () => state.editor?.page || 1;

function cloneEditor(editor) {
  return JSON.parse(JSON.stringify({
    page: editor.page,
    pageCount: editor.pageCount,
    zoom: editor.zoom,
    pageMode: editor.pageMode,
    mode: editor.mode,
    thumbnailOpen: editor.thumbnailOpen,
    pages: editor.pages,
    strokes: editor.strokes,
    shapes: editor.shapes || [],
    notes: editor.notes || [],
    selectedIds: editor.selectedIds || [],
    shapeKind: editor.shapeKind || "rectangle",
  }));
}

function commitHistory() {
  const editor = state.editor;
  editor.history = [...(editor.history || []), cloneEditor(editor)].slice(-30);
  editor.future = [];
}

function restoreEditorSnapshot(snapshot) {
  const keep = state.editor;
  state.editor = { ...keep, ...snapshot, history: keep.history || [], future: keep.future || [], dirty: true };
}

function objectIdSet() {
  return new Set([...(state.editor?.selectedIds || [])]);
}

function showToast(message, tone = "") {
  toast.textContent = message;
  toast.className = `toast show ${tone}`;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { toast.className = "toast"; }, 2400);
}

function persist() {
  saveState(state);
}

function openDocument(id) {
  const document = documentById(state, id);
  if (!document) return;
  state.editor = state.editor?.documentId === id ? state.editor : editorForDocument(document);
  state.view = "editor";
  state.recent = keepRecent([
    { id, openedAt: Date.now() },
    ...state.recent.map((recentId) => ({ id: recentId, openedAt: recentId === id ? 0 : Date.now() - 1 })),
  ]).map((item) => item.id).filter((recentId, index, items) => items.indexOf(recentId) === index);
  persist();
  render();
}

function createDocument() {
  const titleInput = document.querySelector("#new-document-title");
  const kindInput = document.querySelector("input[name='document-kind']:checked");
  const title = titleInput?.value.trim() || (kindInput?.value === "whiteboard" ? "未命名白板" : "未命名文档");
  const kind = kindInput?.value || "pdf";
  const id = `doc-${Date.now()}`;
  const newDoc = { id, kind, title, detail: kind === "whiteboard" ? "白板 · 1600 × 1000" : "1 页 · 本地草稿", folder: state.activeFolder === "全部文档" ? "课程资料" : state.activeFolder, color: kind === "whiteboard" ? "#e9e1f8" : "#dce9fb", openedAt: Date.now(), pages: kind === "whiteboard" ? 1 : 1, background: "dot" };
  state.documents.unshift(newDoc);
  state.recent.unshift(id);
  state.editor = editorForDocument(newDoc);
  state.view = "editor";
  persist();
  render();
  showToast(`${kind === "whiteboard" ? "白板" : "PDF"} 已创建`);
}

function render() {
  app.innerHTML = state.view === "editor" ? renderEditor() : renderLibrary();
  bindEvents();
  if (state.view === "editor") setupCanvas();
}

function renderLibrary() {
  const docs = filteredDocuments(state);
  const folders = state.folders.filter((folder) => folder.parent === state.activeFolder || state.activeFolder === "全部文档");
  return `
    <div class="app-shell library-shell">
      <aside class="library-rail">
        <div class="brand-mark"><span class="brand-glyph">i</span><div><strong>INKBOARD</strong><small>PDF STUDIO</small></div></div>
        <div class="rail-section-label">工作区</div>
        <button class="rail-item active" data-action="library"><span class="rail-icon">▦</span><span>文档库</span><em>${state.documents.length}</em></button>
        <button class="rail-item" data-action="recent"><span class="rail-icon">◷</span><span>最近打开</span><em>${state.recent.length}</em></button>
        <button class="rail-item" data-action="whiteboards"><span class="rail-icon">✧</span><span>白板</span></button>
        <div class="rail-section-label folder-label">文件夹</div>
        ${state.folders.map((folder) => `<button class="rail-item folder-item ${state.activeFolder === folder.title ? "active" : ""}" data-folder="${escapeHtml(folder.title)}"><span class="folder-dot" style="background:${folder.color}"></span><span>${escapeHtml(folder.title)}</span><em>${folder.count}</em></button>`).join("")}
        <div class="rail-spacer"></div>
        <div class="rail-footer"><span class="sync-dot"></span><span>本地模式</span><button class="ghost-icon" title="诊断" data-action="diagnostics">⌁</button></div>
      </aside>
      <main class="library-main">
        <header class="library-topbar">
          <div class="breadcrumb"><span>文档库</span><b>/</b><strong>${escapeHtml(state.activeFolder)}</strong></div>
          <div class="topbar-actions">
            <button class="quiet-button" data-action="recent">最近 <span class="count-pill">${state.recent.length}</span></button>
            <button class="quiet-button" data-action="settings">⌘ 设置</button>
            <div class="avatar">Y</div>
          </div>
        </header>
        <section class="library-content">
          <div class="library-hero reveal-1">
            <div><p class="eyebrow">OFFLINE · PENCIL FIRST</p><h1>把想法，留在纸上。</h1><p class="hero-copy">在 PDF、手写与无限白板之间自然切换。所有内容默认只保存在这台设备。</p></div>
            <div class="hero-actions"><button class="primary-button" data-action="new"><span>＋</span> 新建</button><button class="outline-button" data-action="import">↥ 导入文件</button></div>
          </div>
          <div class="library-toolbar reveal-2">
            <div class="section-heading"><h2>${escapeHtml(state.activeFolder)}</h2><span>${docs.length} 个项目</span></div>
            <div class="view-tools"><label class="search-box">⌕<input id="library-search" value="${escapeHtml(state.search)}" placeholder="搜索当前文件夹" /></label><button class="seg-button ${state.libraryMode === "cards" ? "selected" : ""}" data-mode="cards">▦</button><button class="seg-button ${state.libraryMode === "list" ? "selected" : ""}" data-mode="list">☷</button><button class="filter-button" data-action="filter">筛选 <span>⌄</span></button></div>
          </div>
          ${folders.length ? `<div class="folder-row reveal-3">${folders.map(renderFolderCard).join("")}</div>` : ""}
          <div class="documents-grid ${state.libraryMode === "list" ? "list-mode" : "reveal-4"}">${docs.length ? docs.map(renderDocumentCard).join("") : `<div class="empty-state"><span>⌂</span><h3>这里还没有匹配的内容</h3><p>尝试换个关键词，或从 Files 导入一份 PDF。</p></div>`}</div>
          <div class="library-note"><span class="sync-dot"></span>已启用本地自动保存 <span>·</span> 恢复快照会在需要时出现</div>
        </section>
      </main>
      ${state.recentOpen ? renderRecentSheet() : ""}
      ${renderModalIfNeeded()}
    </div>`;
}

function renderFolderCard(folder) {
  return `<button class="folder-card" data-folder="${escapeHtml(folder.title)}"><div class="folder-card-icon" style="--folder-color:${folder.color}">▰</div><div class="folder-card-copy"><strong>${escapeHtml(folder.title)}</strong><span>${folder.count} 个项目</span></div><span class="card-chevron">›</span></button>`;
}

function renderDocumentCard(document) {
  if (state.libraryMode === "list") return `<button class="document-list-row" data-open="${document.id}"><span class="list-type ${document.kind}">${document.kind === "pdf" ? "PDF" : "WB"}</span><span class="list-title">${escapeHtml(document.title)}</span><span>${escapeHtml(document.detail)}</span><span>${formatRelativeTime(document.openedAt)}</span><span>···</span></button>`;
  return `<button class="document-card ${document.kind}" data-open="${document.id}"><div class="document-preview ${document.kind}" style="--card-tint:${document.color}">${document.kind === "pdf" ? `<div class="paper-mini"><span class="mini-kicker">INKBOARD / ${String(document.pages).padStart(2, "0")}</span><strong>${escapeHtml(document.title)}</strong><i></i><i></i><i></i><small>本地编辑副本</small></div>` : `<div class="whiteboard-mini ${document.background || "dot"}"><span class="mini-note">Ideas<br/><b>→</b> next</span><span class="mini-line"></span><span class="mini-note yellow">草稿</span></div>`}<span class="preview-badge">${document.kind === "pdf" ? "PDF" : "WHITEBOARD"}</span></div><div class="card-meta"><div><strong>${escapeHtml(document.title)}</strong><span>${escapeHtml(document.detail)}</span></div><span class="more-dot">···</span></div><div class="card-footer"><span>${escapeHtml(document.folder)}</span><span>${formatRelativeTime(document.openedAt)}</span></div></button>`;
}

function renderRecentSheet() {
  const docs = state.recent.map((id) => documentById(state, id)).filter(Boolean);
  return `<div class="sheet-backdrop" data-action="close-recent"><section class="recent-sheet" onclick="event.stopPropagation()"><div class="sheet-handle"></div><div class="sheet-header"><div><p class="eyebrow">RECENTLY OPENED</p><h2>最近打开</h2></div><button class="close-button" data-action="close-recent">×</button></div><div class="recent-list">${docs.map((doc, index) => `<button class="recent-row" data-open="${doc.id}"><span class="recent-number">${String(index + 1).padStart(2, "0")}</span><span class="recent-type ${doc.kind}">${doc.kind === "pdf" ? "PDF" : "WB"}</span><span class="recent-title"><strong>${escapeHtml(doc.title)}</strong><small>${escapeHtml(doc.detail)}</small></span><span>${formatRelativeTime(doc.openedAt)}</span><span class="row-arrow">›</span></button>`).join("")}</div><p class="sheet-footnote">点击项目即可继续编辑 · 最多保留 40 条记录</p></section></div>`;
}

function renderEditor() {
  const document = activeDoc();
  const editor = state.editor;
  const tool = activeTool();
  const settings = state.toolSettings[state.activeTool] || state.toolSettings.pen;
  const pageLabel = isWhiteboard() ? "无限画布" : `第 ${editor.page} / ${editor.pageCount} 页`;
  return `<div class="app-shell editor-shell ${editor.mode === "focus" ? "focus-mode" : ""}">
    <header class="editor-topbar"><button class="back-button" data-action="back-library">‹ <span>文档库</span></button><div class="editor-document-title"><span class="doc-type-mark ${document.kind}">${document.kind === "pdf" ? "P" : "W"}</span><div><strong>${escapeHtml(document.title)}</strong><span>${document.kind === "pdf" ? `${editor.pageCount} 页 PDF` : "本地白板"}${editor.dirty ? " · 未保存" : ""}</span></div></div><div class="document-tabs">${state.documents.slice(0, 3).map((doc) => `<button class="doc-tab ${doc.id === document.id ? "active" : ""}" data-open="${doc.id}">${escapeHtml(doc.title)}${doc.id === document.id && editor.dirty ? " ·" : ""}</button>`).join("")}</div><div class="editor-actions"><button class="icon-button" data-action="undo" title="撤销">↶</button><button class="icon-button" data-action="redo" title="重做">↷</button><span class="topbar-divider"></span><button class="save-button" data-action="save">${editor.dirty ? "保存" : "已保存"}</button><button class="export-button" data-action="export">↗ 导出</button><button class="focus-toggle ${editor.mode === "focus" ? "active" : ""}" data-action="toggle-focus">${editor.mode === "focus" ? "退出专注" : "专注模式"}</button></div></header>
    <div class="editor-body">
      ${editor.mode === "focus" ? "" : renderRibbon()}
      <div class="workspace-row">
        ${editor.mode === "focus" ? "" : renderThumbnailSidebar()}
        <main class="work-area ${isWhiteboard() ? "whiteboard-area" : ""}">
          ${editor.mode === "focus" ? `<button class="focus-menu" data-action="toggle-focus">☰</button>` : ""}
          <div class="canvas-stage" data-stage>
            ${isWhiteboard() ? renderWhiteboardSurface() : renderPdfSurface()}
            <canvas id="ink-canvas" class="ink-canvas" aria-label="手写绘制画布"></canvas>
            ${renderSelectionOverlay()}
            ${renderFloatingToolbar(tool, settings)}
          </div>
          ${renderBottomBar(pageLabel)}
        </main>
      </div>
    </div>
    ${state.editor.sheet === "pages" ? renderPageManager() : ""}
    ${state.editor.sheet === "settings" ? renderSettingsSheet() : ""}
  </div>`;
}

function renderRibbon() {
  return `<div class="ribbon"><div class="ribbon-tabs">${RIBBON_TABS.map((tab) => `<button class="ribbon-tab ${state.activeRibbon === tab ? "active" : ""}" data-ribbon="${tab}">${tab}</button>`).join("")}<span class="ribbon-context">${isWhiteboard() ? "白板工具" : "PDF 编辑"}</span></div><div class="ribbon-tools"><div class="ribbon-group"><button data-tool="select">${icon("⌁", "选择")}</button><button data-tool="pen">${icon("✎", "钢笔")}</button><button data-tool="highlighter">${icon("▰", "高亮")}</button><button data-tool="eraser">${icon("⌫", "橡皮")}</button></div><span class="ribbon-vline"></span><div class="ribbon-group"><button data-tool="shape">${icon("□", "形状")}</button><button data-tool="lasso">${icon("◌", "套索")}</button><button data-tool="comment">${icon("▤", "批注")}</button></div><span class="ribbon-vline"></span><div class="ribbon-group"><button data-action="open-pages">${icon("▦", "页面")}</button><button data-action="add-note">${icon("＋", "插入")}</button><button data-action="toggle-page-mode">${icon("⇵", state.editor.pageMode === "single" ? "连续" : "单页")}</button></div><div class="ribbon-spacer"></div><div class="ribbon-status"><span class="status-dot"></span>已同步到本地</div></div></div>`;
}

function renderThumbnailSidebar() {
  const editor = state.editor;
  return `<aside class="thumbnail-sidebar ${editor.thumbnailOpen ? "" : "closed"}"><div class="thumbnail-head"><span>页面</span><button data-action="toggle-thumbnails">${editor.thumbnailOpen ? "‹" : "›"}</button></div>${editor.thumbnailOpen ? `<div class="thumbnail-scroll">${editor.pages.slice(0, 12).map((page) => `<button class="thumbnail ${page.number === editor.page ? "active" : ""}" data-page="${page.number}"><span class="thumb-number">${String(page.number).padStart(2, "0")}</span><div class="thumb-paper"><i></i><i></i><i></i><b>${page.number}</b></div></button>`).join("")}${editor.pageCount > 12 ? `<span class="more-pages">+ ${editor.pageCount - 12} 页</span>` : ""}</div>` : ""}<button class="thumbnail-manage" data-action="open-pages">⊞ 页面管理</button></aside>`;
}

function renderPdfSurface() {
  const page = state.editor.page;
  if (state.editor.pageMode === "continuous") {
    const start = Math.max(1, page - 1);
    const end = Math.min(state.editor.pageCount, page + 1);
    return `<div class="continuous-viewport" data-page-surface>${Array.from({ length: end - start + 1 }, (_, index) => renderPaperPage(start + index)).join("")}</div>`;
  }
  return `<div class="page-viewport" data-page-surface>${renderPaperPage(page)}</div>`;
}

function renderPaperPage(page) {
  return `<article class="paper-page" data-page-number="${page}" style="--paper-rotation:0deg"><div class="paper-header"><span>INKBOARD PDF STUDIO</span><span>${String(page).padStart(2, "0")} / ${String(state.editor.pageCount).padStart(2, "0")}</span></div><div class="paper-title">${page === 1 ? "把复杂的事，写得更清楚" : page === 2 ? "研究中的四个关键转折" : "工作笔记与下一步"}</div><p class="paper-lead">${page === 1 ? "一份面向 iPadOS 的离线优先工作流设计。" : "从阅读、标注到整理，让每一次思考都有落点。"}</p><div class="paper-rule"></div><div class="paper-columns"><div><h4>01 / CONTEXT</h4><p>真正顺手的工具，会让注意力回到内容本身。它不需要用户学习复杂的操作，只需要在需要时安静地出现。</p><p>我们把 PDF 视作一张可以继续思考的纸：原文是底色，笔迹是语气，白板是发散。</p></div><div class="paper-aside"><div class="aside-box"><b>${page === 1 ? "离线优先" : "APPLE PENCIL"}</b><span>${page === 1 ? "数据留在设备" : "压力 · 预测 · 对齐"}</span></div><div class="aside-lines"></div></div></div><div class="paper-chart"><span></span><span></span><span></span><span></span><i></i></div><div class="paper-footer"><span>INKBOARD / WORKING COPY</span><span>本地编辑副本</span></div></article>`;
}

function renderWhiteboardSurface() {
  const notes = state.editor.notes || [];
  return `<div class="whiteboard-surface ${activeDoc()?.background || "dot"}" data-page-surface><div class="whiteboard-label"><span class="wb-pulse"></span>无限白板 <small>1600 × 1000 pt</small></div>${notes.map((note) => `<article class="sticky-note ${objectIdSet().has(note.id) ? "selected-object" : ""}" data-object-id="${note.id}" style="left:${note.x * 100}%;top:${note.y * 100}%;background:${note.color}"><span class="pin"></span><strong>${escapeHtml(note.title)}</strong><p>${escapeHtml(note.body)}</p><small>刚刚</small></article>`).join("")}<div class="wb-arrow">→</div><div class="wb-caption">将零散的想法<br /><em>连接起来</em></div></div>`;
}

function renderSelectionOverlay() {
  return state.editor.selectedIds?.length ? `<div class="selection-box"><span class="selection-label">${state.editor.selectedIds.length} 个对象</span><button class="selection-delete" data-action="delete-selection">删除</button><i></i><i></i><i></i><i></i></div>` : "";
}

function renderFloatingToolbar(tool, settings) {
  return `<div class="floating-tools"><div class="floating-tool-label">${tool.label}</div>${TOOLS.map((item) => `<button class="floating-tool ${item.id === state.activeTool ? "active" : ""}" data-tool="${item.id}" title="${item.label}" aria-label="${item.label}">${item.glyph}</button>${item.id === state.activeTool ? `<button class="tool-more ${state.editor.toolSettingsOpen ? "active" : ""}" data-action="toggle-tool-settings">···</button>` : ""}`).join("")}<span class="floating-separator"></span><button class="floating-tool" data-action="add-note" title="插入便签">＋</button>${state.editor.toolSettingsOpen ? renderToolPopover(settings) : ""}</div>`;
}

function renderToolPopover(settings) {
  return `<div class="tool-popover"><div class="popover-title"><strong>${activeTool().label}设置</strong><button data-action="toggle-tool-settings">×</button></div>${state.activeTool === "shape" ? `<div class="shape-picker"><span>形状</span><div><button class="shape-kind ${state.editor.shapeKind === "rectangle" ? "selected" : ""}" data-shape-kind="rectangle">矩形</button><button class="shape-kind ${state.editor.shapeKind === "ellipse" ? "selected" : ""}" data-shape-kind="ellipse">椭圆</button><button class="shape-kind ${state.editor.shapeKind === "line" ? "selected" : ""}" data-shape-kind="line">直线</button></div></div>` : ""}<div class="setting-row"><span>颜色</span><div class="swatches">${COLORS.map((color) => `<button class="swatch ${settings.color === color ? "selected" : ""}" style="background:${color}" data-color="${color}" aria-label="${color}"></button>`).join("")}<button class="swatch custom">＋</button></div></div><label class="range-row"><span>粗细 <b>${settings.thickness} pt</b></span><input type="range" min="1" max="32" value="${settings.thickness}" data-setting="thickness" /></label><label class="range-row"><span>透明度 <b>${Math.round(settings.opacity * 100)}%</b></span><input type="range" min="10" max="100" value="${Math.round(settings.opacity * 100)}" data-setting="opacity" /></label><label class="switch-row"><span>平滑线条</span><input type="checkbox" data-setting="smooth" ${settings.smooth ? "checked" : ""} /><i></i></label><div class="popover-footer"><span>每个工具独立保存</span><button data-action="reset-tool">重置</button></div></div>`;
}

function renderBottomBar(pageLabel) {
  return `<footer class="editor-bottom"><div class="page-controls">${isWhiteboard() ? `<span class="wb-status">● ${pageLabel}</span>` : `<button data-action="prev-page" ${state.editor.page <= 1 ? "disabled" : ""}>‹</button><button class="page-count" data-action="page-jump">${pageLabel}</button><button data-action="next-page" ${state.editor.page >= state.editor.pageCount ? "disabled" : ""}>›</button>`}</div><div class="bottom-center"><button data-action="fit-page">适合页面</button><span class="bottom-divider"></span><button data-action="reset-zoom">${state.editor.zoom}%</button><button data-action="zoom-out">−</button><input aria-label="缩放" type="range" min="25" max="1500" value="${state.editor.zoom}" data-zoom-range /><button data-action="zoom-in">＋</button></div><div class="bottom-right"><span class="save-state"><i></i>${state.editor.dirty ? "有未保存修改" : "全部保存"}</span><button class="bottom-icon" data-action="open-settings">⚙</button></div></footer>`;
}

function renderPageManager() {
  return `<div class="sheet-backdrop" data-action="close-sheet"><section class="page-manager" onclick="event.stopPropagation()"><div class="sheet-handle"></div><div class="sheet-header"><div><p class="eyebrow">DOCUMENT STRUCTURE</p><h2>页面管理</h2></div><div class="sheet-actions"><button class="outline-button compact" data-action="add-page">＋ 新增页面</button><button class="close-button" data-action="close-sheet">×</button></div></div><div class="page-manager-grid">${state.editor.pages.map((page) => `<button class="manager-page ${page.number === state.editor.page ? "active" : ""}" data-page="${page.number}"><span>${String(page.number).padStart(2, "0")}</span><div class="manager-paper"><i></i><i></i><i></i><b>${page.number}</b></div><small>${page.label}</small></button>`).join("")}</div><div class="manager-footer"><span>删除最后一页将被拒绝 · 页面操作会同步重映射笔迹</span><div><button class="quiet-button" data-action="duplicate-page">复制当前页</button><button class="danger-button" data-action="delete-page">删除当前页</button></div></div></section></div>`;
}

function renderSettingsSheet() {
  return `<div class="sheet-backdrop" data-action="close-sheet"><section class="settings-sheet" onclick="event.stopPropagation()"><div class="sheet-handle"></div><div class="sheet-header"><div><p class="eyebrow">LOCAL WORKSPACE</p><h2>调试设置</h2></div><button class="close-button" data-action="close-sheet">×</button></div><div class="settings-card"><div><strong>项目隔离</strong><span>浏览器状态键：${STORAGE_KEY}</span></div><span class="setting-check">已启用</span></div><div class="settings-card"><div><strong>本地恢复</strong><span>每次编辑后自动写入浏览器快照</span></div><button class="outline-button compact" data-action="clear-recovery">清除快照</button></div><div class="settings-card"><div><strong>开发工具</strong><span>导出当前状态用于原生 SwiftUI 迁移</span></div><button class="outline-button compact" data-action="export-state">导出 JSON</button></div><p class="sheet-footnote">此调试版不读取 Windows 工程的 localStorage、文件或配置。</p></section></div>`;
}

let modal = null;
function renderModalIfNeeded() {
  if (modal !== "new") return "";
  return `<div class="modal-backdrop" data-action="close-modal"><section class="new-modal" onclick="event.stopPropagation()"><div class="modal-top"><div><p class="eyebrow">CREATE NEW</p><h2>新建一个工作空间</h2></div><button class="close-button" data-action="close-modal">×</button></div><div class="kind-picker"><label class="kind-option selected"><input type="radio" name="document-kind" value="pdf" checked /><span class="kind-icon">P</span><strong>空白 PDF</strong><small>适合打印、阅读与批注</small></label><label class="kind-option"><input type="radio" name="document-kind" value="whiteboard" /><span class="kind-icon wb">✧</span><strong>无限白板</strong><small>适合发散、整理与画图</small></label></div><label class="new-title">标题<input id="new-document-title" placeholder="例如：周一会议笔记" autofocus /></label><div class="modal-footer"><span>保存位置：${escapeHtml(state.activeFolder === "全部文档" ? "课程资料" : state.activeFolder)}</span><button class="primary-button" data-action="create-document">开始书写 →</button></div></section></div>`;
}

function bindEvents() {
  app.querySelectorAll("[data-action]").forEach((element) => element.addEventListener("click", (event) => handleAction(element.dataset.action, event, element)));
  app.querySelectorAll("[data-open]").forEach((element) => element.addEventListener("click", () => openDocument(element.dataset.open)));
  app.querySelectorAll("[data-folder]").forEach((element) => element.addEventListener("click", () => { state.activeFolder = element.dataset.folder; state.search = ""; persist(); render(); }));
  app.querySelectorAll("[data-mode]").forEach((element) => element.addEventListener("click", () => { state.libraryMode = element.dataset.mode; persist(); render(); }));
  app.querySelectorAll("[data-ribbon]").forEach((element) => element.addEventListener("click", () => { state.activeRibbon = element.dataset.ribbon; if (element.dataset.ribbon === "页面") state.editor.sheet = "pages"; persist(); render(); }));
  app.querySelectorAll("[data-tool]").forEach((element) => element.addEventListener("click", () => { state.activeTool = element.dataset.tool; if (state.activeTool === "comment") addNote(); else { persist(); render(); } }));
  app.querySelectorAll("[data-page]").forEach((element) => element.addEventListener("click", () => { state.editor.page = Number(element.dataset.page); state.editor.sheet = null; persist(); render(); }));
  app.querySelectorAll("[data-object-id]").forEach((element) => element.addEventListener("pointerdown", (event) => selectObject(element.dataset.objectId, event)));
  const search = app.querySelector("#library-search");
  search?.addEventListener("input", (event) => { state.search = event.target.value; renderLibraryOnly(); });
  app.querySelectorAll("[data-setting]").forEach((element) => element.addEventListener("input", () => updateToolSetting(element)));
  app.querySelectorAll("[data-color]").forEach((element) => element.addEventListener("click", () => { const tool = state.activeTool === "highlighter" ? "highlighter" : "pen"; state.toolSettings[tool].color = element.dataset.color; persist(); render(); }));
  app.querySelectorAll("[data-shape-kind]").forEach((element) => element.addEventListener("click", () => { state.editor.shapeKind = element.dataset.shapeKind; persist(); render(); }));
  app.querySelector("[data-zoom-range]")?.addEventListener("input", (event) => { state.editor.zoom = clampZoom(Number(event.target.value)); state.editor.dirty = true; persist(); updateZoomLabel(); });
}

function renderLibraryOnly() {
  const content = app.querySelector(".library-content");
  if (!content) return render();
  const fresh = document.createElement("div");
  fresh.innerHTML = renderLibrary();
  app.replaceChildren(fresh.firstElementChild);
  bindEvents();
}

function handleAction(action, event, element) {
  if (action === "new") { modal = "new"; render(); return; }
  if (action === "close-modal") { modal = null; render(); return; }
  if (action === "create-document") { modal = null; createDocument(); return; }
  if (action === "recent") { state.recentOpen = true; render(); return; }
  if (action === "close-recent") { state.recentOpen = false; render(); return; }
  if (action === "library") { state.view = "library"; state.activeFolder = "全部文档"; render(); return; }
  if (action === "whiteboards") { state.view = "library"; state.activeFolder = "白板草稿"; render(); return; }
  if (action === "back-library") { state.view = "library"; state.editor = null; persist(); render(); return; }
  if (action === "toggle-focus") { state.editor.mode = state.editor.mode === "focus" ? "professional" : "focus"; persist(); render(); return; }
  if (action === "toggle-thumbnails") { state.editor.thumbnailOpen = !state.editor.thumbnailOpen; persist(); render(); return; }
  if (action === "toggle-tool-settings") { state.editor.toolSettingsOpen = !state.editor.toolSettingsOpen; render(); return; }
  if (action === "open-pages") { state.editor.sheet = "pages"; render(); return; }
  if (action === "close-sheet") { state.editor.sheet = null; render(); return; }
  if (action === "open-settings") { state.editor.sheet = "settings"; render(); return; }
  if (action === "toggle-page-mode") { state.editor.pageMode = state.editor.pageMode === "single" ? "continuous" : "single"; showToast(`已切换为${state.editor.pageMode === "single" ? "单页" : "连续"}模式`); persist(); render(); return; }
  if (action === "prev-page") { state.editor.page = Math.max(1, state.editor.page - 1); persist(); render(); return; }
  if (action === "next-page") { state.editor.page = Math.min(state.editor.pageCount, state.editor.page + 1); persist(); render(); return; }
  if (action === "page-jump") { const value = window.prompt(`跳转到第 1-${state.editor.pageCount} 页`, state.editor.page); if (value) { state.editor.page = Math.min(state.editor.pageCount, Math.max(1, Number(value) || 1)); persist(); render(); } return; }
  if (action === "zoom-in") { state.editor.zoom = clampZoom(state.editor.zoom + 25); state.editor.dirty = true; persist(); render(); return; }
  if (action === "zoom-out") { state.editor.zoom = clampZoom(state.editor.zoom - 25); state.editor.dirty = true; persist(); render(); return; }
  if (action === "reset-zoom") { state.editor.zoom = 100; persist(); render(); return; }
  if (action === "fit-page") { state.editor.zoom = 82; persist(); render(); return; }
  if (action === "save") { state.editor.dirty = false; state.editor.lastSavedAt = Date.now(); persist(); showToast("已保存到本地工作区", "success"); render(); return; }
  if (action === "export") { downloadJson({ document: activeDoc(), editor: state.editor }, `${activeDoc().title}.inkboard-preview.json`); showToast("已导出调试副本", "success"); return; }
  if (action === "undo") { undo(); return; }
  if (action === "redo") { redo(); return; }
  if (action === "add-note") { addNote(); return; }
  if (action === "add-page") { addPage(); return; }
  if (action === "duplicate-page") { duplicatePage(); return; }
  if (action === "delete-page") { deletePage(); return; }
  if (action === "delete-selection") { deleteSelected(); return; }
  if (action === "reset-tool") { const tool = state.activeTool === "highlighter" ? "highlighter" : "pen"; state.toolSettings[tool] = createInitialState().toolSettings[tool]; persist(); render(); return; }
  if (action === "export-state") { downloadJson(state, "inkboard-ipados-debug-state.json"); showToast("状态 JSON 已下载", "success"); return; }
  if (action === "clear-recovery") { state.recovery = null; persist(); showToast("恢复快照已清除"); return; }
  if (action === "import") { openImportPicker(); return; }
  if (action === "diagnostics" || action === "settings" || action === "filter") { showToast(action === "filter" ? "筛选入口已预留，搜索可立即使用" : "该入口已预留给后续原生能力"); return; }
}

function updateToolSetting(element) {
  const tool = state.activeTool === "highlighter" ? "highlighter" : "pen";
  const settings = state.toolSettings[tool];
  if (element.dataset.setting === "opacity") settings.opacity = Number(element.value) / 100;
  else if (element.dataset.setting === "thickness") settings.thickness = Number(element.value);
  else if (element.dataset.setting === "smooth") settings.smooth = element.checked;
  state.editor.dirty = true;
  persist();
  render();
}

function addNote() {
  commitHistory();
  if (!state.editor.notes) state.editor.notes = [];
  state.editor.notes.push({ id: `note-${Date.now()}`, x: 0.18 + Math.random() * 0.46, y: 0.2 + Math.random() * 0.42, title: "新便签", body: "点击这里记录一个想法。", color: "#f9dfa0" });
  state.editor.dirty = true;
  state.activeTool = "select";
  persist(); render(); showToast("已插入可编辑便签");
}

function addPage() {
  commitHistory();
  state.editor.pageCount += 1;
  state.editor.pages.push({ number: state.editor.pageCount, label: `第 ${state.editor.pageCount} 页` });
  state.editor.page = state.editor.pageCount;
  state.editor.dirty = true;
  persist(); render(); showToast("已新增空白页面");
}

function duplicatePage() {
  commitHistory();
  const index = state.editor.page;
  state.editor.pageCount += 1;
  state.editor.pages.splice(index, 0, { number: index + 1, label: `第 ${index + 1} 页（副本）` });
  state.editor.pages = state.editor.pages.map((page, pageIndex) => ({ ...page, number: pageIndex + 1, label: `第 ${pageIndex + 1} 页` }));
  state.editor.dirty = true;
  persist(); render(); showToast("当前页已复制");
}

function deletePage() {
  if (state.editor.pageCount <= 1) { showToast("至少需要保留一页", "warning"); return; }
  commitHistory();
  state.editor.pages.splice(state.editor.page - 1, 1);
  state.editor.pageCount -= 1;
  state.editor.page = Math.min(state.editor.page, state.editor.pageCount);
  state.editor.pages = state.editor.pages.map((page, pageIndex) => ({ ...page, number: pageIndex + 1, label: `第 ${pageIndex + 1} 页` }));
  state.editor.dirty = true;
  persist(); render(); showToast("页面已删除");
}

function setupCanvas() {
  const canvas = document.querySelector("#ink-canvas");
  const stage = document.querySelector("[data-stage]");
  if (!canvas || !stage) return;
  const resize = () => { const rect = canvas.getBoundingClientRect(); const ratio = window.devicePixelRatio || 1; canvas.width = Math.max(1, Math.round(rect.width * ratio)); canvas.height = Math.max(1, Math.round(rect.height * ratio)); canvas.getContext("2d").setTransform(ratio, 0, 0, ratio, 0, 0); renderInk(canvas); };
  new ResizeObserver(resize).observe(stage);
  resize();
  canvas.addEventListener("pointerdown", onPointerDown);
  canvas.addEventListener("pointermove", onPointerMove);
  canvas.addEventListener("pointerup", onPointerUp);
  canvas.addEventListener("pointercancel", onPointerUp);
}

function localPoint(event, canvas) {
  const rect = canvas.getBoundingClientRect();
  return pagePointFromScreen({ x: event.clientX, y: event.clientY }, rect, { zoom: state.editor.zoom / 100 });
}

function onPointerDown(event) {
  const canvas = event.currentTarget;
  if (state.activeTool === "select") {
    const point = localPoint(event, canvas);
    const hit = hitTestObject(point);
    if (!hit) { state.editor.selectedIds = []; persist(); render(); return; }
    commitHistory();
    state.editor.selectedIds = event.shiftKey ? [...new Set([...(state.editor.selectedIds || []), hit.id])] : [hit.id];
    moving = { canvas, start: point, ids: [...state.editor.selectedIds] };
    event.currentTarget.setPointerCapture(event.pointerId);
    return;
  }
  if (!["pen", "highlighter", "eraser", "shape", "lasso"].includes(state.activeTool)) return;
  event.currentTarget.setPointerCapture(event.pointerId);
  const point = localPoint(event, canvas);
  drawing = { canvas, points: [point], startedAt: Date.now(), tool: state.activeTool };
  if (state.activeTool === "shape") drawing.shapeKind = state.editor.shapeKind || "rectangle";
  if (state.activeTool === "lasso") drawing.points = [point];
  if (state.activeTool === "eraser") { commitHistory(); eraseAt(point); }
  renderInk(canvas);
}

function onPointerMove(event) {
  if (moving) {
    const point = localPoint(event, moving.canvas);
    const delta = { x: point.x - moving.start.x, y: point.y - moving.start.y };
    for (const stroke of state.editor.strokes || []) if (moving.ids.includes(stroke.id)) stroke.points = stroke.points.map((candidate) => ({ ...candidate, x: candidate.x + delta.x, y: candidate.y + delta.y }));
    for (const shape of state.editor.shapes || []) if (moving.ids.includes(shape.id)) { shape.x += delta.x; shape.y += delta.y; }
    for (const note of state.editor.notes || []) if (moving.ids.includes(note.id)) { note.x += delta.x; note.y += delta.y; }
    moving.start = point;
    renderInk(moving.canvas);
    return;
  }
  if (!drawing) return;
  const point = localPoint(event, drawing.canvas);
  if (drawing.tool === "eraser") { eraseAt(point); renderInk(drawing.canvas); return; }
  drawing.points.push({ ...point, pressure: event.pressure || 0.65, timestampMs: Date.now() });
  renderInk(drawing.canvas, drawing);
}

function onPointerUp() {
  if (moving) {
    moving = null;
    state.editor.dirty = true;
    persist();
    render();
    showToast("对象已移动");
    return;
  }
  if (!drawing) return;
  if (drawing.tool === "lasso" && drawing.points.length > 2) {
    selectByLasso(drawing.points);
  } else if (drawing.tool === "shape" && drawing.points.length > 1) {
    commitHistory();
    const start = drawing.points[0];
    const end = drawing.points.at(-1);
    state.editor.shapes ||= [];
    state.editor.shapes.push({ id: `shape-${Date.now()}`, pageNumber: currentPage(), kind: drawing.shapeKind, x: Math.min(start.x, end.x), y: Math.min(start.y, end.y), width: Math.abs(end.x - start.x), height: Math.abs(end.y - start.y), color: state.toolSettings.pen.color, thickness: state.toolSettings.pen.thickness });
    state.editor.dirty = true;
  } else if (drawing.tool !== "eraser" && drawing.points.length > 1) {
    commitHistory();
    const settings = state.toolSettings[drawing.tool === "highlighter" ? "highlighter" : "pen"];
    state.editor.strokes.push(makeStroke({ points: drawing.points, tool: drawing.tool, pageNumber: currentPage(), ...settings }));
    state.editor.dirty = true;
    state.editor.undoStack = [...(state.editor.undoStack || []), state.editor.strokes.at(-1)];
    persist();
  }
  drawing = null;
  render();
}

function renderInk(canvas, preview = null) {
  const context = canvas.getContext("2d");
  const rect = canvas.getBoundingClientRect();
  context.clearRect(0, 0, rect.width, rect.height);
  for (const shape of state.editor.shapes || []) if (shape.pageNumber === currentPage()) drawShape(context, rect, shape);
  for (const stroke of state.editor.strokes || []) if ((stroke.pageNumber || 1) === currentPage()) drawStroke(context, rect, stroke);
  if (preview) {
    const settings = state.toolSettings[preview.tool === "highlighter" ? "highlighter" : "pen"];
    if (preview.tool === "shape") {
      const start = preview.points[0]; const end = preview.points.at(-1);
      drawShape(context, rect, { x: Math.min(start.x, end.x), y: Math.min(start.y, end.y), width: Math.abs(end.x - start.x), height: Math.abs(end.y - start.y), color: settings.color, thickness: settings.thickness });
    } else drawStroke(context, rect, { ...settings, tool: preview.tool, points: preview.points });
  }
}

function drawShape(context, rect, shape) {
  context.save();
  context.strokeStyle = shape.color || "#1d62d6";
  context.lineWidth = (shape.thickness || 3) * (rect.width / 720);
  context.lineJoin = "round";
  const x = shape.x * rect.width; const y = shape.y * rect.height; const width = shape.width * rect.width; const height = shape.height * rect.height;
  context.beginPath();
  if (shape.kind === "ellipse") context.ellipse(x + width / 2, y + height / 2, Math.abs(width / 2), Math.abs(height / 2), 0, 0, Math.PI * 2);
  else if (shape.kind === "line") context.moveTo(x, y), context.lineTo(x + width, y + height);
  else context.rect(x, y, width, height);
  context.stroke(); context.restore();
}

function selectByLasso(path) {
  const selected = [];
  for (const stroke of state.editor.strokes || []) {
    if ((stroke.pageNumber || 1) !== currentPage()) continue;
    const inside = stroke.points.filter((point) => pointInPolygon(point, path)).length / Math.max(1, stroke.points.length);
    if (inside >= 0.8) selected.push(stroke.id);
  }
  for (const shape of state.editor.shapes || []) if (shape.pageNumber === currentPage() && pointInPolygon({ x: shape.x + shape.width / 2, y: shape.y + shape.height / 2 }, path)) selected.push(shape.id);
  state.editor.selectedIds = selected;
  state.activeTool = "select";
  persist(); render(); showToast(selected.length ? `已选择 ${selected.length} 个对象` : "套索区域内没有完整对象");
}

function hitTestObject(point) {
  const threshold = 0.035;
  for (const shape of [...(state.editor.shapes || [])].reverse()) {
    if (shape.pageNumber === currentPage() && point.x >= shape.x - threshold && point.x <= shape.x + shape.width + threshold && point.y >= shape.y - threshold && point.y <= shape.y + shape.height + threshold) return shape;
  }
  for (const stroke of [...(state.editor.strokes || [])].reverse()) {
    if ((stroke.pageNumber || 1) === currentPage() && stroke.points.some((candidate) => Math.hypot(candidate.x - point.x, candidate.y - point.y) < threshold)) return stroke;
  }
  for (const note of [...(state.editor.notes || [])].reverse()) {
    if (note.x <= point.x && point.x <= note.x + 0.2 && note.y <= point.y && point.y <= note.y + 0.3) return note;
  }
  return null;
}

function deleteSelected() {
  const selected = objectIdSet();
  if (!selected.size) { showToast("请先选择对象"); return; }
  commitHistory();
  state.editor.strokes = (state.editor.strokes || []).filter((stroke) => !selected.has(stroke.id));
  state.editor.shapes = (state.editor.shapes || []).filter((shape) => !selected.has(shape.id));
  state.editor.notes = (state.editor.notes || []).filter((note) => !selected.has(note.id));
  state.editor.selectedIds = [];
  state.editor.dirty = true;
  persist(); render(); showToast("已删除选择对象");
}

function pointInPolygon(point, polygon) {
  let inside = false;
  for (let index = 0, previous = polygon.length - 1; index < polygon.length; previous = index++) {
    const intersect = ((polygon[index].y > point.y) !== (polygon[previous].y > point.y)) && point.x < (polygon[previous].x - polygon[index].x) * (point.y - polygon[index].y) / (polygon[previous].y - polygon[index].y) + polygon[index].x;
    if (intersect) inside = !inside;
  }
  return inside;
}

function drawStroke(context, rect, stroke) {
  if (!stroke.points?.length) return;
  context.save();
  context.globalAlpha = stroke.opacity ?? 1;
  context.strokeStyle = stroke.color || "#1e2b3b";
  context.lineWidth = (stroke.thickness || 3) * (rect.width / 720) * (stroke.tool === "highlighter" ? 1.15 : 1);
  context.lineCap = "round";
  context.lineJoin = "round";
  if (stroke.tool === "highlighter") context.globalCompositeOperation = "multiply";
  context.beginPath();
  stroke.points.forEach((point, index) => { const x = point.x * rect.width; const y = point.y * rect.height; if (index === 0) context.moveTo(x, y); else context.lineTo(x, y); });
  context.stroke();
  context.restore();
}

function eraseAt(point) {
  const threshold = 0.025;
  const before = state.editor.strokes.length + state.editor.shapes.length;
  const remaining = (state.editor.strokes || []).filter((stroke) => !stroke.points.some((candidate) => (stroke.pageNumber || 1) === currentPage() && Math.hypot(candidate.x - point.x, candidate.y - point.y) < threshold));
  state.editor.shapes = (state.editor.shapes || []).filter((shape) => shape.pageNumber !== currentPage() || !(point.x >= shape.x - threshold && point.x <= shape.x + shape.width + threshold && point.y >= shape.y - threshold && point.y <= shape.y + shape.height + threshold));
  if (remaining.length + state.editor.shapes.length !== before) { state.editor.strokes = remaining; state.editor.dirty = true; persist(); }
}

function undo() {
  const editor = state.editor;
  if (!editor?.history?.length) { showToast("没有可撤销的操作"); return; }
  editor.future = [...(editor.future || []), cloneEditor(editor)].slice(-30);
  restoreEditorSnapshot(editor.history.at(-1));
  editor.history.pop(); persist(); render(); showToast("已撤销");
}

function redo() {
  const editor = state.editor;
  if (!editor?.future?.length) { showToast("没有可重做的操作"); return; }
  editor.history = [...(editor.history || []), cloneEditor(editor)].slice(-30);
  restoreEditorSnapshot(editor.future.at(-1));
  editor.future.pop(); persist(); render(); showToast("已重做");
}

function selectObject(id, event) {
  if (state.activeTool !== "select") return;
  event.stopPropagation();
  commitHistory();
  state.editor.selectedIds = event.shiftKey ? [...new Set([...(state.editor.selectedIds || []), id])] : [id];
  persist(); render();
}

function openImportPicker() {
  const input = document.createElement("input");
  input.type = "file"; input.accept = ".pdf,.inkboard,application/pdf,application/json";
  input.addEventListener("change", () => {
    const file = input.files?.[0];
    if (!file) return;
    const kind = file.name.toLowerCase().endsWith(".inkboard") ? "whiteboard" : "pdf";
    const id = `import-${Date.now()}`;
    const imported = { id, kind, title: file.name.replace(/\.[^.]+$/, ""), detail: `${kind === "pdf" ? "PDF" : "白板"} · ${(file.size / 1024).toFixed(0)} KB · 已导入副本`, folder: state.activeFolder === "全部文档" ? "课程资料" : state.activeFolder, color: kind === "whiteboard" ? "#e9e1f8" : "#dce9fb", openedAt: Date.now(), pages: 1, background: "dot" };
    state.documents.unshift(imported); state.recent.unshift(id); state.editor = editorForDocument(imported); state.view = "editor"; persist(); render(); showToast("文件已导入为本地副本", "success");
  });
  input.click();
}

function updateZoomLabel() {
  const label = document.querySelector("[data-action='reset-zoom']");
  if (label) label.textContent = `${state.editor.zoom}%`;
}

function formatRelativeTime(timestamp) {
  const diff = Math.max(0, Date.now() - timestamp);
  if (diff < 60 * 1000) return "刚刚";
  if (diff < 60 * 60 * 1000) return `${Math.floor(diff / 60000)} 分钟前`;
  if (diff < 24 * 60 * 60 * 1000) return `${Math.floor(diff / 3600000)} 小时前`;
  return `${Math.floor(diff / 86400000)} 天前`;
}

function downloadJson(value, filename) {
  const blob = new Blob([JSON.stringify(value, null, 2)], { type: "application/json" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a"); anchor.href = url; anchor.download = filename; anchor.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

document.addEventListener("keydown", (event) => {
  const modifier = event.metaKey || event.ctrlKey;
  if (modifier && event.key.toLowerCase() === "s" && state.view === "editor") { event.preventDefault(); handleAction("save"); }
  if (modifier && event.key.toLowerCase() === "z" && state.view === "editor") { event.preventDefault(); undo(); }
  if (event.key === "Escape" && state.editor?.sheet) { state.editor.sheet = null; render(); }
  if ((event.key === "+" || event.key === "=") && state.view === "editor") { handleAction("zoom-in"); }
  if (event.key === "-" && state.view === "editor") { handleAction("zoom-out"); }
});

render();
