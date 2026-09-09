# 交付记录

## 已验证

- `node --test tests/core.test.mjs`：4/4 通过。
- `node --check src/app.js`：通过。
- `node --check src/core.js`：通过。
- Codex 浏览器：文档库、PDF 编辑器、工具设置、页面管理、白板工作区均可打开。
- Codex 浏览器：钢笔绘制可见，刷新后编辑器和未保存状态可恢复。
- 浏览器控制台：无 error/warn。

## 第二轮新增

- 形状：矩形、椭圆、直线，可配置颜色、粗细和透明度。
- 套索：笔迹按至少 80% 点命中，形状按中心点命中。
- 选择：点选、Shift 多选、拖动移动、删除选择对象。
- 历史：笔迹、形状、页面、便签、橡皮擦均进入撤销/重做快照栈。
- 连续页面：当前页前后各一页缓冲，保持页号元数据。
- 导入：本地 `.pdf`/`.inkboard` 文件选择器，生成独立库内副本卡片。
- 兼容：旧版 localStorage 缺少新字段时自动迁移。

## 项目隔离

- 代码、脚本、测试和运行状态全部位于 `ipadOS-inkboard/`。
- 不修改 Windows WPF 项目的 `src/`、`tests/`、`.csproj` 或构建输出。
- 调试状态使用独立的 `inkboard-ipados-debug-v1` 存储键。

## 与原生 iPadOS 的边界

当前环境是 Windows，不能运行 Xcode、PDFKit、Vision 或 iPadOS Simulator。因此本交付是可在电脑/Codex 运行的 iPadOS 交互调试版，使用 Canvas 模拟 PDF 页面与 Apple Pencil 输入语义。

在 macOS 上继续实现时，将 `src/core.js` 的状态模型映射为 SwiftUI MVVM，将 `PDFPageSurface` 替换为 PDFKit，并把 Canvas 输入适配为 PencilKit；文档中规定的 Files、Vision OCR、原子保存和 TestFlight 验收仍需在原生阶段完成。
