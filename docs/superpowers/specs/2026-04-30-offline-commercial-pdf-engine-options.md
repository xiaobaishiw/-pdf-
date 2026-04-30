# 离线商业 PDF 引擎选型对比

> 目标：找到一条能在 Windows 桌面端离线运行、支持原生文字选择、批注、手写和高质量渲染的商业 PDF 引擎路线。

## 结论先说

可以离线，但要选“桌面 SDK / 本地库”，不要选云 API。

我的推荐顺序是：

1. `Apryse PDF SDK`
2. `Foxit PDF SDK`
3. `Adobe PDF Library SDK`

`Drawboard PDF` 更像成品应用，不是我目前能确认的可嵌入引擎路线。

## 为什么离线可行

离线的关键不是“是不是商业软件”，而是它是不是本地嵌入式 SDK。

你现在的工程本身已经是本地处理思路：

- `itext` 负责 PDF 操作。
- `PDFtoImage` 负责页面渲染。
- `Tesseract` 负责本地 OCR。

所以真正要换的不是“离线模式”，而是“底层 PDF 能力不够像商业编辑器”。

## 候选对比

| 方案 | 能否离线 | 原生文字选择 | 手写/批注 | Windows 桌面适配 | 迁移成本 | 备注 |
|---|---:|---:|---:|---:|---:|---|
| Apryse PDF SDK | 可以 | 强 | 强 | 强 | 中 | 官方强调可部署在自有基础设施、客户端本地处理、跨平台桌面/服务器都支持 |
| Foxit PDF SDK | 可以 | 强 | 强 | 强 | 中 | 官方提供 Windows 桌面 SDK，支持查看、编辑、批注、签名、表单等 |
| Adobe PDF Library SDK | 可以 | 强 | 强 | 强 | 高 | 更接近 Adobe 生态，但授权和接入通常更重 |
| Adobe PDF Services API | 不适合 | 取决于云端服务 | 取决于云端服务 | 弱 | 高 | 这是云 API，不是离线桌面引擎 |
| Drawboard PDF | 不确定 | 适合用作体验参考 | 适合用作体验参考 | 作为应用可用 | 很高 | 更像成品软件，不是我当前确认到的嵌入式开发 SDK |

## 推荐理由

### 1. Apryse PDF SDK

优点：

- 官方文档明确提到可用于桌面/服务器，并支持在自有基础设施上部署。
- 适合做“本地处理，不把文件送到外部服务”的桌面编辑器。
- 对渲染、编辑、注释、文本处理这类需求比较完整。

适合你现在的原因：

- 你要的是商业级 PDF 编辑器，不只是批注器。
- 你已经有手写、OCR、页面缩略图等独立模块，最适合接一个完整 SDK 再往上搭。

官方来源：

- [Apryse 产品页](https://apryse.com/en-gb/products/core-sdk/pdf)
- [Apryse 文档](https://docs.apryse.com/core/guides)

### 2. Foxit PDF SDK

优点：

- 官方有 Windows 桌面 SDK。
- 面向桌面和移动端的本地库思路很明确。
- 适合渲染、批注、签名、表单和文档操作。

适合你现在的原因：

- 如果你更看重 Windows 桌面端落地，Foxit 的桌面 SDK 路线很直接。

官方来源：

- [Foxit PDF SDK for Windows](https://developers.foxit.com/products/windows/)
- [Foxit PDF SDK](https://developers.foxit.com/products/pdf-sdk/)

### 3. Adobe PDF Library SDK

优点：

- 生态最接近 Acrobat。
- 适合做对 Adobe 行为兼容度要求高的产品。

缺点：

- 接入和授权通常更重。
- 适合“要 Adobe 级兼容性”的项目，不一定适合最省力的第一选择。

官方来源：

- [Adobe PDF Library SDK datasheet](https://opensource.adobe.com/dc-acrobat-sdk-docs/pdflsdk/pdfldatasheet.pdf)
- [Adobe PDF Library docs](https://opensource.adobe.com/dc-acrobat-sdk-docs/library/overview/index.html)

### 4. Adobe PDF Services API

不推荐作为离线引擎。

原因很简单：

- 它是云端服务路线。
- 适合在线文档处理，不适合你要的完全本地桌面编辑器。

官方来源：

- [Adobe PDF Services API 文档](https://developer.adobe.com/document-services/docs/overview/legacy-documentation/pdf-services-api/)

## Drawboard 的位置

Drawboard 更适合当“产品体验标杆”：

- 它展示了你想要的交互风格。
- 但从公开页面看，它主要是应用和云协作产品，不是我当前能确认的桌面嵌入式 SDK。

官方来源：

- [Drawboard 官网](https://www.drawboard.com/)
- [Drawboard PDF](https://www.drawboard.com/pdf/pdf)

## 我的建议

如果你现在的目标是“完全离线 + Windows 桌面 + 原生文字选择 + 手写压感 + 商业级体验”，我建议：

1. 先选 `Apryse PDF SDK` 做主线调研。
2. 同时保留 `Foxit PDF SDK` 作为备选。
3. 只有在你特别在意 Acrobat 兼容性时，才优先看 `Adobe PDF Library SDK`。

## 下一步

如果你同意，我下一步可以继续写一份更实用的文档：

- `离线商业引擎迁移实施方案`

里面会直接写清楚：

- 怎么替换当前 iText / PDFtoImage 方案
- 怎么保留现有手写层和 OCR
- 怎么把原生文字选择接到商业 SDK
- 怎么分阶段迁移，避免一次性重构

