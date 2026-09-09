# Inkboard PDF Studio · iPadOS 调试版

这是从 Windows/WPF 版本隔离出来的 iPadOS 交互原型工程。它不依赖原 Windows 工程的代码、依赖或构建产物，使用浏览器模拟 iPad 横屏工作区，方便在 Windows 和 Codex 中调试。运行时不请求网络字体或在线服务。

## 运行

在本目录执行：

```powershell
npm start
```

然后打开 `http://localhost:4173`。如果只需要验证核心算法：

```powershell
npm test
```

## 当前实现范围

- 文档库：文件夹、PDF/白板卡片、搜索、卡片/列表视图、最近文档
- 编辑器：多文档标签、Professional/Focus、缩略图、单页/连续模式、缩放
- Apple Pencil/鼠标绘制：钢笔、荧光笔、橡皮擦、撤销/重做
- 工具设置：颜色、线宽、透明度、平滑线条
- 白板：点阵/网格/空白背景、便签和笔迹
- 页面管理：跳页、复制、删除、移动、添加页面
- 本地调试状态：localStorage 保存、恢复提示、导出 JSON

真实 PDFKit 渲染、Vision OCR、Files 安全范围和 App Store 打包需在 macOS + Xcode 中接入。本工程刻意保留了统一坐标、文档状态和恢复语义，作为原生实现前的可视化验收基线。
