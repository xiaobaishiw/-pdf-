<div align="center">

# Inkboard PDF Studio

**在讲义上写，在白板上推演，把思路留在原文旁边。**

Windows 手写 PDF 编辑器 · 自由白板 · 中英文离线 OCR

[**下载 Windows x64 安装包**](https://github.com/xiaobaishiw/-pdf-/releases/download/v0.2.1/InkboardPdfStudio-0.2.1-win-x64.msi)　·　[**免安装 ZIP**](https://github.com/xiaobaishiw/-pdf-/releases/download/v0.2.1/InkboardPdfStudio-0.2.1-win-x64-portable.zip)　·　[版本说明与校验文件](https://github.com/xiaobaishiw/-pdf-/releases/tag/v0.2.1)　·　[反馈问题](https://github.com/xiaobaishiw/-pdf-/issues)

</div>

## 纯 AI Vibe Coding，从第一笔开始

这是一个用 **纯 AI Vibe Coding** 开发的个人项目。我用自然语言描述想要的操作，拿起数位笔试用，再把不顺手的地方反馈给 AI。AI 负责写代码、调整界面、排查问题和补充测试。

比如，写公式时经常要临时擦掉一笔。如果每次都要去工具栏选橡皮，再切回原来的笔，思路就容易被打断。于是有了“按住侧键临时擦除，松手继续写”。从停笔时怎样拉直一条线，到放大页面后笔尖该落在哪里，很多细节都是这样一轮一轮试出来的。

**阅读、手写和 OCR 都可以在本机完成，无需 AI 账号或 API Key。**

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/inkboard-editor-dark.png">
  <img src="docs/inkboard-editor.png" alt="Inkboard PDF Studio 0.2.1 的注释工具栏和波形讲义。黄色高亮标出波长定义，红色箭头连接两个相邻波峰。">
</picture>

*用一页波动课讲义演示。左侧缩略图用来翻页，右侧浮动工具栏用来换笔。黄色高亮和红色标记都是可以继续编辑的笔迹。*

## v0.2.1 有哪些变化？

- 打开长讲义时优先加载当前页和邻页。连续滚动、跳页、缩放时减少重复渲染，混合尺寸与旋转页面也能更稳定地保持阅读位置。
- 减少落笔时的重复计算，改善白板向左、向上扩展时的书写响应。
- 八个功能标签采用一致的分组、图标、间距和选中样式。切换标签时工具区保持同一高度，浅色和深色主题下都能看到当前选择。

## 它把哪些体验放到了一起？

Inkboard 把类似 **Drawboard PDF** 的直接批注、类似 **OneNote** 的自由画布，以及浏览器式的多标签阅读放进同一个 Windows 应用。讲义有固定的页码，草稿需要自由的空间，两者可以在同一个窗口里来回切换。

| 正在做的事 | 在 Inkboard 里怎么做 |
| --- | --- |
| 上课跟着老师推公式 | 在 PDF 上圈重点，给页面右侧加白边，写下省略的推导步骤。还不够写，就在这一页后面插入横线纸。 |
| 读论文、查资料 | 多个标签分别打开论文和参考文献。能选中的文字直接复制，扫描页上的段落可以框选后在本机识别。 |
| 讲题或画示意图 | 打开白板，插入题图，用笔画出箭头和几何图形。需要展开解释时，从批注进入独立的图层页。 |
| 复习和分享 | 保留一份能继续修改的 PDF，在副本上合并笔迹，再交给使用其他阅读器的人。 |

## 最值得试的几个细节

### 01　让笔留在纸面上

- **停顿成形**。开启后，用数位笔一笔画完，在末端稍停。识别成功后，继续移动笔尖就能调整图形。支持直线、箭头、旋转矩形、椭圆、三角形和圆弧，停顿时间可以自己设定。
- **侧键临时换工具**。可把识别到的按键绑定为临时橡皮、套索或选择工具，也可以绑定撤销、重做等操作。临时工具在松开按键后恢复。
- **看清笔尖、调好笔触**。支持压感书写、线条平滑、颜色与粗细设置。笔尖提示可选空心定位环或贴近笔画粗细的圆点。常用颜色可以放进自定义色槽。
- **写完还能整理**。用套索圈选笔迹，移动、缩放或改色。图片可以插入、调整尺寸和旋转，方便把题图与解题过程排在一起。

### 02　把长笔记收在一个批注里

短想法可以写成文字批注，调整文字、底色、边框、字号和标记样式，把常用组合存成预设。打开悬停预览，指向标记就能快速回顾内容。

一行批注装不下整段推导时，可以新建**图层页**，单独命名，选择背景颜色和底纹，在里面继续写画。回到正文后，原来的阅读位置仍然留给原文。

### 03　按内容选择纸张

**PDF** 支持单页和连续阅读、缩放、缩略图导航，以及页面的复制、移动、删除。可以插入空白页、横线页或图片页，也能为当前页或整份文档按方向增加白边。

**白板** 使用独立的 `.inkboard` 文件。它支持平移、缩放、背景颜色和底纹设置，画布能沿允许的方向自动扩展。适合画概念关系、做草稿或把多张图片放在一起讲解。

### 04　从资料库回到上次的工作

文档库支持文件夹、搜索、卡片和详细视图。最近打开的文件、多个文档标签和会话恢复，方便在课件、论文与白板之间切换。可切换明暗主题，进入全屏后也能用浮动工具栏继续写。

在资源管理器中打开支持的文件，或把它拖进窗口，可以直接编辑原路径的文档。处理重要文件前，建议先复制一份。

## 第一次使用

Windows x64 提供两种下载方式。升级前先保存工作并退出旧版。若选择 [免安装 ZIP](https://github.com/xiaobaishiw/-pdf-/releases/download/v0.2.1/InkboardPdfStudio-0.2.1-win-x64-portable.zip)（约 88 MiB），请完整解压到新文件夹，双击 `InkboardPdfStudio.exe`，然后从第 3 步开始。免安装版仍使用当前 Windows 账户的文档库和偏好设置。

1. 下载 [v0.2.1 安装包](https://github.com/xiaobaishiw/-pdf-/releases/download/v0.2.1/InkboardPdfStudio-0.2.1-win-x64.msi)（约 75 MiB）。适用于 Windows 10 2004（内部版本 19041）及以上的 x64 系统，包含 Windows 11 x64。已内置 .NET 10 运行时及简体中文、英文 OCR 语言数据。
2. 运行 MSI，按提示授予安装权限。安装程序会注册 `.inkboard`，并把 Inkboard 加入 PDF 的“打开方式”，保留现有默认 PDF 阅读器。
3. 按 **Ctrl + O** 打开讲义。在“注释”中选笔，试着画一个三角形。使用数位笔时，可在工具设置里开启“停顿成形”。
4. 按 **Ctrl + S** 保存。重新打开后，试着用套索移动刚才画的图形。

> [!IMPORTANT]
> **保存与合并的区别**<br>
> **Ctrl + S** 会把可编辑的笔迹数据保存在 PDF 中。**Ctrl + Shift + M** 会将笔迹写入当前 PDF 的页面内容，并移除 Inkboard 可编辑数据。需要分享时，请先复制文件，打开副本再合并。白板请保留原始 `.inkboard` 文件。

> [!NOTE]
> 安装包和免安装版均未做数字签名。请从本仓库 Releases 下载，并对照同名 `.sha256` 文件核验。数位笔压感、笔尾和侧键的可用性取决于设备与驱动。可选的 WinTab 辅助通道默认关闭。扫描件识别效果受清晰度和排版影响。

## 开发环境与构建

| 模块 | 使用的技术 |
| --- | --- |
| 桌面客户端 | Windows x64 · C# · .NET 10 · WPF / XAML · MVVM |
| 手写与输入 | WPF Ink / Stylus、Windows 指针与 Raw HID 输入、可选 WinTab 辅助进程 |
| PDF | PDFtoImage、PDFium 和 SkiaSharp 负责页面渲染，iText 负责文档读写和批注持久化 |
| 离线文字识别 | Tesseract，随包提供 `chi_sim` 与 `eng` |
| 打包与测试 | PowerShell、WiX Toolset 4、独立的 .NET 回归测试程序 |

在安装了 .NET 10 SDK 的 Windows x64 电脑上，从仓库根目录运行以下命令。

```powershell
dotnet build InkboardPdfStudio.sln -c Release
dotnet run --project tests/InkboardPdfStudio.Tests -c Release
dotnet run --project src/InkboardPdfStudio -c Release
```

生成自包含 MSI 和免安装 ZIP 时，运行 `powershell -NoProfile -File .\installer\publish.ps1`。两种软件包及各自的 SHA-256 校验文件会输出到 `artifacts\release-0.2.1\`。

## 许可与范围

Copyright © 2026 xiaobaishiw。本次发布的 Windows 版 Inkboard PDF Studio 及其对应源代码（含构建和安装脚本）采用 [GNU AGPL v3](LICENSE)，不提供担保。[查看 v0.2.1 对应源码](https://github.com/xiaobaishiw/-pdf-/tree/v0.2.1)。

第三方组件保留各自的许可证，安装目录中附有 `NOTICE.txt` 和 `licenses` 文件夹。仓库内的 [iPadOS 原型](ipadOS-inkboard/) 独立于本次 Windows 发布。
