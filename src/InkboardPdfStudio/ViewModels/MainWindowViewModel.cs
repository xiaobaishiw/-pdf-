using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services;
using WpfApplication = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace InkboardPdfStudio.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private const double DefaultWhiteboardWidth = 2200;
    private const double DefaultWhiteboardHeight = 1600;

    private readonly AppThemeService _appThemeService = AppThemeService.Instance;
    private readonly ObservableCollection<DocumentSession> _openDocuments = [];
    private DocumentSession _documentSession = new();
    private readonly LocalPdfPreviewRenderService _pdfPreviewRenderService = new();
    private readonly PdfDocumentInspectionService _pdfDocumentInspectionService = new();
    private readonly ObservableCollection<ContinuousPdfPageItem> _continuousPdfPages = [];
    private readonly Dictionary<EditorTool, ToolConfiguration> _toolConfigurations = new()
    {
        [EditorTool.Hand] = new ToolConfiguration { Color = Colors.Transparent, Thickness = 1.0, Opacity = 1.0 },
        [EditorTool.Pen] = new ToolConfiguration { Color = Color.FromRgb(30, 58, 52), Thickness = 2.6, Opacity = 1.0 },
        [EditorTool.Highlighter] = new ToolConfiguration { Color = Color.FromRgb(245, 208, 66), Thickness = 18, Opacity = 0.45 },
        [EditorTool.Eraser] = new ToolConfiguration { Color = Colors.Transparent, Thickness = 24, Opacity = 1.0 },
        [EditorTool.Lasso] = new ToolConfiguration { Color = Color.FromRgb(30, 58, 52), Thickness = 2.0, Opacity = 1.0 },
        [EditorTool.Text] = new ToolConfiguration { Color = Color.FromRgb(30, 58, 52), Thickness = 2.0, Opacity = 1.0 },
        [EditorTool.Signature] = new ToolConfiguration { Color = Color.FromRgb(28, 50, 44), Thickness = 3.4, Opacity = 1.0 }
    };

    private ShellMode _shellMode = ShellMode.Professional;
    private WorkspaceMode _workspaceMode = WorkspaceMode.PdfMarkup;
    private EditorTool _activeTool = EditorTool.Pen;
    private RibbonTab _ribbonTab = RibbonTab.Home;
    private bool _isChinese = true;
    private string _statusText = "请打开 PDF 或切换到白板开始书写。";
    private string _penTelemetry = "目标设备：Wacom\n压感：等待手写输入";
    private bool _canUndo;
    private bool _canRedo;
    private int _strokeCount;
    private double _zoomFactor = 1.0;
    private ImageSource? _renderedPagePreview;
    private double _pdfSurfaceWidth = 900;
    private double _pdfSurfaceHeight = 1270;
    private string? _currentSessionPath;
    private bool _hasUnsavedChanges;
    private bool _isRibbonExpanded;
    private bool _isContinuousPdfViewMode = true;
    private bool _isSaveToastVisible;
    private bool _isSaveToastInProgress;
    private string _saveToastMessage = string.Empty;
    private string _saveToastSymbol = "✓";

    public MainWindowViewModel()
    {
        _openDocuments.CollectionChanged += OpenDocuments_CollectionChanged;
        OpenPdfCommand = new RelayCommand(OpenPdf);
        ToggleShellModeCommand = new RelayCommand(ToggleShellMode);
        CommitInkToPdfCommand = new RelayCommand(() => { });
        UndoCommand = new RelayCommand(() => StatusText = L("请使用 Ctrl+Z。", "Use Ctrl+Z."), () => _canUndo);
        RedoCommand = new RelayCommand(() => StatusText = L("请使用 Ctrl+Y。", "Use Ctrl+Y."), () => _canRedo);
        ZoomInCommand = new RelayCommand(ZoomIn);
        ZoomOutCommand = new RelayCommand(ZoomOut);
        ResetZoomCommand = new RelayCommand(ResetZoom);
        SelectHandToolCommand = new RelayCommand(() => SetTool(EditorTool.Hand));
        SelectPenToolCommand = new RelayCommand(() => SetTool(EditorTool.Pen));
        SelectHighlighterToolCommand = new RelayCommand(() => SetTool(EditorTool.Highlighter));
        SelectEraserToolCommand = new RelayCommand(() => SetTool(EditorTool.Eraser));
        SelectLassoToolCommand = new RelayCommand(() => SetTool(EditorTool.Lasso));
        SelectTextToolCommand = new RelayCommand(() => SetTool(EditorTool.Text));
        SelectSignatureToolCommand = new RelayCommand(() => SetTool(EditorTool.Signature));
        ShowHomeTabCommand = new RelayCommand(() => ActivateRibbonTab(RibbonTab.Home));
        ShowDocumentTabCommand = new RelayCommand(() => ActivateRibbonTab(RibbonTab.Document));
        ShowViewTabCommand = new RelayCommand(() => ActivateRibbonTab(RibbonTab.View));
        ShowSettingsTabCommand = new RelayCommand(() => ActivateRibbonTab(RibbonTab.Settings));
        SwitchToChineseCommand = new RelayCommand(() => SetLanguage(true));
        SwitchToEnglishCommand = new RelayCommand(() => SetLanguage(false));
        PropertyChanged += OnPropertyChanged;
        _appThemeService.ThemeChanged += OnThemeChanged;
    }

    public RelayCommand OpenPdfCommand { get; }
    public RelayCommand ToggleShellModeCommand { get; }
    public RelayCommand CommitInkToPdfCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand ResetZoomCommand { get; }
    public RelayCommand SelectHandToolCommand { get; }
    public RelayCommand SelectPenToolCommand { get; }
    public RelayCommand SelectHighlighterToolCommand { get; }
    public RelayCommand SelectEraserToolCommand { get; }
    public RelayCommand SelectLassoToolCommand { get; }
    public RelayCommand SelectTextToolCommand { get; }
    public RelayCommand SelectSignatureToolCommand { get; }
    public RelayCommand ShowHomeTabCommand { get; }
    public RelayCommand ShowDocumentTabCommand { get; }
    public RelayCommand ShowViewTabCommand { get; }
    public RelayCommand ShowSettingsTabCommand { get; }
    public RelayCommand SwitchToChineseCommand { get; }
    public RelayCommand SwitchToEnglishCommand { get; }

    public ObservableCollection<DocumentSession> OpenDocuments => _openDocuments;

    public DocumentSession ActiveDocument => _documentSession;

    public EditorTool ActiveTool => _activeTool;
    public string? DocumentFilePath => _documentSession.FilePath;
    public string DocumentTitleForExport => _documentSession.Title;
    public int CurrentPageNumber => _documentSession.CurrentPage;
    public int TotalPageCount => _documentSession.PageCount;
    public bool IsPdfWorkspace => true;
    public bool IsFocusMode => _shellMode == ShellMode.Focus;
    public string? CurrentSessionPath => _currentSessionPath;
    public bool HasUnsavedChanges => _hasUnsavedChanges || _documentSession.HasPendingSourcePdfEdits;
    public bool HasPendingSourcePdfEdits => _documentSession.HasPendingSourcePdfEdits;
    public bool HasOpenDocuments => _openDocuments.Count > 0;

    private const string AppVersion = "beta-0.1";

    public string AppTitle => $"Inkboard PDF Studio {AppVersion}";
    public string HomeTabLabel => L("主页", "Home");
    public string DocumentTabLabel => L("文档", "Document");
    public string ViewTabLabel => L("视图", "View");
    public string SettingsTabLabel => L("设置", "Settings");
    public string QuickOpenPdfLabel => L("导入 PDF", "Import PDF");
    public string QuickMergeLabel => L("合并并固化", "Merge Flattened");
    public string ToolsGroupLabel => L("工具", "Tools");
    public string NavigationGroupLabel => L("导航", "Navigation");
    public string ToolsMenuLabel => L("选择工具", "Choose Tool");
    public string NavigationMenuLabel => L("页面与历史", "Pages And History");
    public string PenLabel => L("钢笔", "Pen");
    public string HighlighterLabel => L("荧光笔", "Highlighter");
    public string EraserLabel => L("橡皮擦", "Eraser");
    public string LassoLabel => L("套索", "Lasso");
    public string TextToolLabel => L("文本", "Text");
    public string SignatureLabel => L("签名", "Signature");
    public string PreviousPageLabel => L("上一页", "Prev Page");
    public string NextPageLabel => L("下一页", "Next Page");
    public string UndoLabel => L("撤回", "Undo");
    public string RedoLabel => L("前进", "Redo");
    public string FocusModeLabel => L("专注模式", "Focus Mode");
    public string ImportExportGroupLabel => L("导入与导出", "Import And Export");
    public string EditableGroupLabel => L("可编辑工程", "Editable Project");
    public string DocumentInfoGroupLabel => L("文档信息", "Document Info");
    public string ImportPdfLabel => QuickOpenPdfLabel;
    public string ExportPdfLabel => L("导出 PDF", "Export PDF");
    public string MergeFlattenedLabel => L("合并手写并固化", "Merge Handwriting And Flatten");
    public string SaveEditableLabel => L("保存可编辑工程", "Save Editable");
    public string OpenEditableLabel => L("打开可编辑工程", "Open Editable");
    public string ZoomGroupLabel => L("缩放", "Zoom");
    public string ViewGroupLabel => L("视图说明", "View Notes");
    public string ZoomInLabel => L("放大", "Zoom In");
    public string ZoomOutLabel => L("缩小", "Zoom Out");
    public string ResetZoomLabel => L("重置缩放", "Reset Zoom");
    public string LanguageGroupLabel => L("语言", "Language");
    public string ThemeGroupLabel => L("主题", "Theme");
    public string ThemeModeLabel => L("显示模式", "Display Mode");
    public string ThemeModeLightLabel => L("白日模式", "Light Mode");
    public string ThemeModeDarkLabel => L("暗黑模式", "Dark Mode");
    public string ThemeModeFollowSystemLabel => L("跟随系统", "Follow System");
    public string ThemeModeScheduledLabel => L("定时切换", "Scheduled");
    public string ThemeDarkStartLabel => L("暗黑开始", "Dark Starts");
    public string ThemeLightStartLabel => L("白日恢复", "Light Starts");
    public string SettingsGroupLabel => L("其他设置", "Other Settings");
    public string LanguageChineseLabel => "中文";
    public string LanguageEnglishLabel => "English";
    public string PropertiesLabel => L("属性", "Properties");
    public string PropertiesWindowTitle => L("文档属性", "Document Properties");
    public string ViewHintText => L("Ctrl + 滚轮可在 PDF 和白板中缩放。Ctrl+0 重置，Ctrl+Z/Ctrl+Y 撤回和前进。", "Ctrl+wheel zooms in both PDF and whiteboard. Ctrl+0 resets, Ctrl+Z/Ctrl+Y undo and redo.");
    public string SettingsHintText => L("当前已接入中英切换、主题切换、自动恢复、可编辑工程保存，以及真实 PDF 渲染与写回基础。", "Language switching, theme switching, auto recovery, editable project saving, and real PDF render/write-back are connected now.");
    public string SaveEditableDialogTitle => L("保存可编辑工程", "Save Editable Session");
    public string OpenEditableDialogTitle => L("打开可编辑工程", "Open Editable Session");
    public string ExportDialogTitle => L("导出带批注 PDF", "Export Annotated PDF");
    public string CommitDialogTitle => L("合并手写并固化 PDF", "Merge Handwriting And Flatten PDF");
    public string SaveCancelledText => L("已取消保存。", "Save was cancelled.");
    public string LoadCancelledText => L("已取消打开。", "Open was cancelled.");
    public string ExportCancelledText => L("已取消导出。", "Export was cancelled.");
    public string CommitCancelledText => L("已取消合并。", "Merge was cancelled.");
    public string ExportUnavailableText => L("请先导入 PDF。", "Please load a PDF first.");
    public string CommitUnavailableText => L("请先导入 PDF。", "Please load a PDF first.");
    public string SaveFinishedFormat => L("工程已保存到 {0}", "Session saved to {0}");
    public string ExportFinishedFormat => L("导出完成：{0}", "Export finished: {0}");
    public string ExportFailedFormat => L("导出失败：{0}", "Export failed: {0}");
    public string CommitFailedFormat => L("合并失败：{0}", "Commit failed: {0}");
    public string CommitFinishedFormat => L("合并完成：{0}。元数据已保存到 {1}", "Commit finished: {0}. Metadata saved to {1}");
    public string RecoveryRestoredText => L("已自动恢复上次未显式保存的工作状态。", "The previous unsaved workspace was restored automatically.");
    public string RecoveryUnavailableText => L("没有可恢复的临时工作状态。", "There is no recovery snapshot.");
    public string ClosePromptTitle => L("是否保存更改", "Save Changes");
    public string ClosePromptMessage => L("当前仍有未保存的手写内容。你可以先保存到原 PDF，也可以直接关闭并保留自动恢复缓存。", "There are unsaved edits. You can save back to the source PDF first, or close and keep the recovery cache.");
    public string ClosePromptSaveLabel => L("保存到原文件", "Save to source PDF");
    public string ClosePromptCancelLabel => L("取消", "Cancel");
    public string ClosePromptCloseOnlyLabel => L("仅关闭", "Close Only");
    public string ToolSettingsButtonLabel => "···";
    public string ToolSettingsTitle => L($"{ActiveToolLabel} 设置", $"{ActiveToolLabel} Settings");
    public string CommonColorsLabel => L("常用颜色", "Common Colors");
    public string StandardColorsLabel => L("标准颜色", "Standard Colors");
    public string ColorWheelLabel => L("色轮", "Color Wheel");
    public string ThicknessLabel => L("粗细", "Thickness");
    public string OpacityLabel => L("透明度", "Opacity");
    public string SessionLabel => string.IsNullOrWhiteSpace(_currentSessionPath) ? L("未绑定手动保存路径", "No manual save path") : Path.GetFileName(_currentSessionPath);

    public string HandLabel => L("Hand", "Hand");

    public Brush HomeTabBrush => TabBrush(RibbonTab.Home);
    public Brush DocumentTabBrush => TabBrush(RibbonTab.Document);
    public Brush ViewTabBrush => TabBrush(RibbonTab.View);
    public Brush SettingsTabBrush => TabBrush(RibbonTab.Settings);
    public Brush HomeTabForegroundBrush => _appThemeService.IsDarkThemeActive
        ? Brushes.White
        : TabForegroundBrush(RibbonTab.Home);
    public Brush DocumentTabForegroundBrush => TabForegroundBrush(RibbonTab.Document);
    public Brush ViewTabForegroundBrush => TabForegroundBrush(RibbonTab.View);
    public Brush SettingsTabForegroundBrush => TabForegroundBrush(RibbonTab.Settings);
    public bool IsRibbonExpanded => _isRibbonExpanded;
    public Visibility RibbonDetailsVisibility => _isRibbonExpanded ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StandardRibbonVisibility => IsFocusMode ? Visibility.Collapsed : Visibility.Visible;
    public Visibility StandardRibbonDetailsVisibility => IsFocusMode ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HomeTabVisibility => TabVisibility(RibbonTab.Home);
    public Visibility DocumentTabVisibility => TabVisibility(RibbonTab.Document);
    public Visibility ViewTabVisibility => TabVisibility(RibbonTab.View);
    public Visibility SettingsTabVisibility => TabVisibility(RibbonTab.Settings);

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public Visibility SaveToastVisibility => _isSaveToastVisible ? Visibility.Visible : Visibility.Collapsed;

    public bool IsSaveToastInProgress => _isSaveToastInProgress;

    public string SaveToastMessage => _saveToastMessage;

    public string SaveToastSymbol => _saveToastSymbol;

    public bool IsContinuousPdfViewMode => _isContinuousPdfViewMode;

    public Visibility PdfNavigationVisibility => IsPdfWorkspace ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ContinuousPdfViewVisibility => IsPdfWorkspace ? Visibility.Visible : Visibility.Collapsed;

    public Visibility PdfEditingOverlayVisibility => Visibility.Visible;
    public Visibility WorkspaceOverlayVisibility => Visibility.Visible;

    public string CompactPageLabel => IsPdfWorkspace ? $"{Math.Max(CurrentPageNumber, 1)}/{Math.Max(TotalPageCount, 1)}" : L("白板", "Board");

    public ObservableCollection<ContinuousPdfPageItem> ContinuousPdfPages => _continuousPdfPages;

    public double ZoomFactor
    {
        get => _zoomFactor;
        private set
        {
            if (SetProperty(ref _zoomFactor, value))
            {
                RaisePropertyChanged(nameof(ZoomLabel));
                RaisePropertyChanged(nameof(ZoomedSurfaceWidth));
                RaisePropertyChanged(nameof(ZoomedSurfaceHeight));
                RaisePropertyChanged(nameof(DocumentSummary));
            }
        }
    }

    public string ZoomLabel => $"{ZoomFactor:P0}";
    public double ZoomedSurfaceWidth => SurfaceWidth * ZoomFactor;
    public double ZoomedSurfaceHeight => SurfaceHeight * ZoomFactor;
    public bool CanGoToPreviousPage => IsPdfWorkspace && _documentSession.CurrentPage > 1;
    public bool CanGoToNextPage => IsPdfWorkspace && _documentSession.CurrentPage < _documentSession.PageCount;
    public string PageLabel => IsPdfWorkspace ? L($"第 {_documentSession.CurrentPage} / {Math.Max(_documentSession.PageCount, 1)} 页", $"Page {_documentSession.CurrentPage} / {Math.Max(_documentSession.PageCount, 1)}") : L("白板", "Whiteboard");

    public ImageSource? RenderedPagePreview
    {
        get => _renderedPagePreview;
        private set => SetProperty(ref _renderedPagePreview, value);
    }

    public Visibility PdfPreviewVisibility => IsPdfWorkspace && RenderedPagePreview is not null
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string PenTelemetry
    {
        get => _penTelemetry;
        private set => SetProperty(ref _penTelemetry, value);
    }

    public string DocumentSummary => L(
        $"文档：{_documentSession.Title}\n页数：{Math.Max(_documentSession.PageCount, 1)}\n当前页：{_documentSession.CurrentPage}\n当前页笔迹：{_strokeCount}\n缩放：{ZoomLabel}\n手动保存：{SessionLabel}\n未保存更改：{(HasUnsavedChanges ? "是" : "否")}",
        $"Document: {_documentSession.Title}\nPages: {Math.Max(_documentSession.PageCount, 1)}\nCurrent page: {_documentSession.CurrentPage}\nVisible strokes: {_strokeCount}\nZoom: {ZoomLabel}\nManual save: {SessionLabel}\nUnsaved edits: {(HasUnsavedChanges ? "Yes" : "No")}");

    public string PressureSupportStatus => L("数位板目标：Wacom 压感、悬停、橡皮端识别。", "Tablet target: Wacom pressure, hover, and eraser-end support.");
    public string ExportModeStatus => _documentSession.HasCommittedInk ? L("当前模式：已生成固化版 PDF", "Mode: flattened PDF generated") : L("当前模式：覆盖层仍可编辑", "Mode: editable overlay");
    public string DocumentBreadcrumb => string.IsNullOrWhiteSpace(_documentSession.FilePath) ? L("未打开文档", "No document loaded") : $"{_documentSession.Title}  /  {PageLabel}";
    public string CurrentShellModeLabel => _shellMode == ShellMode.Professional ? L("专业视图", "Professional") : L("专注视图", "Focus");
    public string ActiveWorkspaceLabel => IsPdfWorkspace ? L("PDF 批注工作区", "PDF Markup Workspace") : L("无限白板工作区", "Infinite Whiteboard Workspace");
    public string ActiveToolLabel => _activeTool switch
    {
        EditorTool.Hand => HandLabel,
        EditorTool.Pen => PenLabel,
        EditorTool.Highlighter => HighlighterLabel,
        EditorTool.Eraser => EraserLabel,
        EditorTool.Lasso => LassoLabel,
        EditorTool.Text => TextToolLabel,
        EditorTool.Signature => SignatureLabel,
        _ => L("未知工具", "Unknown Tool")
    };

    public IReadOnlyList<ThemeModeOption> ThemeModeOptions => new[]
    {
        new ThemeModeOption { Mode = AppThemeMode.Light, Label = ThemeModeLightLabel },
        new ThemeModeOption { Mode = AppThemeMode.Dark, Label = ThemeModeDarkLabel },
        new ThemeModeOption { Mode = AppThemeMode.FollowSystem, Label = ThemeModeFollowSystemLabel },
        new ThemeModeOption { Mode = AppThemeMode.Scheduled, Label = ThemeModeScheduledLabel }
    };

    public IReadOnlyList<ThemeTimeOption> ThemeTimeOptions { get; } = BuildThemeTimeOptions();

    public AppThemeMode SelectedThemeMode
    {
        get => _appThemeService.Mode;
        set
        {
            if (!_appThemeService.SetMode(value))
            {
                return;
            }

            StatusText = value switch
            {
                AppThemeMode.Light => L("主题已固定为白日模式。", "Theme locked to light mode."),
                AppThemeMode.Dark => L("主题已固定为暗黑模式。", "Theme locked to dark mode."),
                AppThemeMode.FollowSystem => L("主题现在会跟随系统设置。", "Theme now follows the system setting."),
                AppThemeMode.Scheduled => L("主题已切换为定时模式。", "Theme now follows the schedule."),
                _ => StatusText
            };
            RaiseAll();
        }
    }

    public int ScheduledDarkStartMinutes
    {
        get => _appThemeService.DarkStartMinutes;
        set
        {
            if (!_appThemeService.SetDarkStartMinutes(value))
            {
                return;
            }

            StatusText = L(
                $"暗黑主题开始时间已设为 {FormatThemeTime(value)}。",
                $"Dark theme start time set to {FormatThemeTime(value)}.");
            RaiseAll();
        }
    }

    public int ScheduledLightStartMinutes
    {
        get => _appThemeService.LightStartMinutes;
        set
        {
            if (!_appThemeService.SetLightStartMinutes(value))
            {
                return;
            }

            StatusText = L(
                $"白日主题恢复时间已设为 {FormatThemeTime(value)}。",
                $"Light theme resume time set to {FormatThemeTime(value)}.");
            RaiseAll();
        }
    }

    public Visibility ScheduledThemeVisibility => SelectedThemeMode == AppThemeMode.Scheduled ? Visibility.Visible : Visibility.Collapsed;

    public string ThemeStatusText
    {
        get
        {
            var effectiveTheme = _appThemeService.IsDarkThemeActive ? ThemeModeDarkLabel : ThemeModeLightLabel;
            return SelectedThemeMode switch
            {
                AppThemeMode.Light => L("当前固定为白日模式。", "Currently locked to light mode."),
                AppThemeMode.Dark => L("当前固定为暗黑模式。", "Currently locked to dark mode."),
                AppThemeMode.FollowSystem => L($"当前生效：{effectiveTheme}，并跟随系统。", $"Active theme: {effectiveTheme}, following the system."),
                AppThemeMode.Scheduled => L(
                    $"当前生效：{effectiveTheme}。暗黑 {FormatThemeTime(ScheduledDarkStartMinutes)}，白日 {FormatThemeTime(ScheduledLightStartMinutes)}。",
                    $"Active theme: {effectiveTheme}. Dark at {FormatThemeTime(ScheduledDarkStartMinutes)}, light at {FormatThemeTime(ScheduledLightStartMinutes)}."),
                _ => string.Empty
            };
        }
    }

    public Brush WorkspaceChromeBrush => IsPdfWorkspace
        ? FindBrush("WorkspaceChromePdfBrush", new SolidColorBrush(Color.FromRgb(231, 228, 220)))
        : FindBrush("WorkspaceChromeBoardBrush", new SolidColorBrush(Color.FromRgb(246, 242, 233)));
    public Brush EditingSurfaceBrush => IsPdfWorkspace
        ? FindBrush("EditingSurfacePdfBrush", Brushes.White)
        : FindBrush("EditingSurfaceBoardBrush", new SolidColorBrush(Color.FromRgb(255, 252, 244)));
    public Brush EditingSurfaceBorderBrush => IsPdfWorkspace
        ? FindBrush("EditingSurfacePdfBorderBrush", new SolidColorBrush(Color.FromRgb(200, 193, 181)))
        : FindBrush("EditingSurfaceBoardBorderBrush", new SolidColorBrush(Color.FromRgb(222, 214, 198)));
    public Thickness EditingSurfaceBorderThickness => IsPdfWorkspace ? new Thickness(1.25) : new Thickness(0);
    public CornerRadius EditingSurfaceCornerRadius => IsPdfWorkspace ? new CornerRadius(22) : new CornerRadius(32);
    // Keep the PDF workspace full-bleed; overlays are rendered in a higher popup layer.
    public Thickness SurfaceMargin => IsPdfWorkspace ? new Thickness(0) : new Thickness(36);
    public double SurfaceWidth => IsPdfWorkspace ? _pdfSurfaceWidth : DefaultWhiteboardWidth;
    public double SurfaceHeight => IsPdfWorkspace ? _pdfSurfaceHeight : DefaultWhiteboardHeight;
    public string OverlayModeLabel => _documentSession.HasCommittedInk ? L("当前页面已生成固化版输出", "This page has a flattened output copy") : L("当前页面仍为可编辑覆盖层", "This page is still editable as an overlay");
    public Brush SelectedToolColorBrush => new SolidColorBrush(CurrentToolConfiguration.Color);
    public double SelectedToolThickness => CurrentToolConfiguration.Thickness;
    public double SelectedToolOpacity => CurrentToolConfiguration.Opacity;

    private ToolConfiguration CurrentToolConfiguration => _toolConfigurations[_activeTool];

    public DrawingAttributes CreateDrawingAttributes()
    {
        var config = CurrentToolConfiguration;
        var alpha = (byte)Math.Clamp(config.Opacity * 255, 0, 255);
        var baseColor = config.Color;
        return new DrawingAttributes
        {
            FitToCurve = true,
            IgnorePressure = false,
            IsHighlighter = _activeTool == EditorTool.Highlighter,
            StylusTip = StylusTip.Ellipse,
            Width = config.Thickness,
            Height = config.Thickness,
            Color = Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)
        };
    }

    public void RegisterInkStroke(StylusPointCollection points)
    {
        _documentSession.HasPendingInk = true;
        _strokeCount++;
        MarkDirty(false);
        var pressures = points.Select(point => point.PressureFactor).ToArray();
        var min = pressures.Length > 0 ? pressures.Min() : 0;
        var max = pressures.Length > 0 ? pressures.Max() : 0;
        PenTelemetry = L(
            $"目标设备：Wacom\n采样点：{points.Count}\n压感范围：{min:F2} - {max:F2}\n当前笔刷：{ActiveToolLabel}",
            $"Target device: Wacom\nPoints: {points.Count}\nPressure range: {min:F2} - {max:F2}\nBrush: {ActiveToolLabel}");
        StatusText = L($"已记录第 {_strokeCount} 条笔迹。", $"Stroke {_strokeCount} captured.");
        RaiseDocUi();
    }

    public void UpdatePenTelemetry(StylusPointCollection points)
    {
        if (points.Count == 0)
        {
            return;
        }

        var point = points[^1];
        PenTelemetry = L(
            $"目标设备：Wacom\n坐标：{point.X:F0}, {point.Y:F0}\n压感：{point.PressureFactor:F2}\n当前笔刷：{ActiveToolLabel}",
            $"Target device: Wacom\nPoint: {point.X:F0}, {point.Y:F0}\nPressure: {point.PressureFactor:F2}\nBrush: {ActiveToolLabel}");
    }

    public void NotifyUndoPerformed(int strokeCount, int redoCount)
    {
        _strokeCount = strokeCount;
        _documentSession.HasPendingInk = strokeCount > 0;
        MarkDirty(false);
        StatusText = L(
            $"撤回完成。当前可见笔迹：{strokeCount}。可前进：{redoCount}。",
            $"Undo applied. Visible strokes: {strokeCount}. Redo available: {redoCount}.");
        RaiseDocUi();
    }

    public void NotifyRedoPerformed(int strokeCount, int redoCount)
    {
        _strokeCount = strokeCount;
        _documentSession.HasPendingInk = strokeCount > 0;
        MarkDirty(false);
        StatusText = L(
            $"前进完成。当前可见笔迹：{strokeCount}。剩余可前进：{redoCount}。",
            $"Redo applied. Visible strokes: {strokeCount}. Redo remaining: {redoCount}.");
        RaiseDocUi();
    }

    public void SyncUndoRedo(bool canUndo, bool canRedo)
    {
        _canUndo = canUndo;
        _canRedo = canRedo;
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
    }

    public EditorSessionData CreateSessionData(Dictionary<int, CanvasStateData> pageStates, CanvasStateData whiteboardState) => new()
    {
        DocumentPath = _documentSession.FilePath,
        DocumentTitle = _documentSession.Title,
        PageCount = _documentSession.PageCount,
        WorkspaceMode = _workspaceMode,
        ShellMode = _shellMode,
        HasCommittedInk = _documentSession.HasCommittedInk,
        HasUnsavedChanges = HasUnsavedChanges,
        HasPendingSourcePdfEdits = _documentSession.HasPendingSourcePdfEdits,
        ZoomFactor = ZoomFactor,
        CurrentPage = _documentSession.CurrentPage,
        CurrentSessionPath = _currentSessionPath,
        WhiteboardState = whiteboardState,
        PdfPageStates = pageStates
    };

    public void RestoreSession(EditorSessionData session, int strokeCount)
    {
        _documentSession.FilePath = session.DocumentPath;
        _documentSession.Title = string.IsNullOrWhiteSpace(session.DocumentTitle) ? L("恢复的工程", "Recovered session") : session.DocumentTitle;
        _workspaceMode = session.WorkspaceMode;
        _shellMode = session.ShellMode;
        _documentSession.HasCommittedInk = session.HasCommittedInk;
        _strokeCount = strokeCount;
        _documentSession.HasPendingInk = strokeCount > 0;
        _documentSession.PageCount = session.PageCount > 0
            ? session.PageCount
            : (string.IsNullOrWhiteSpace(_documentSession.FilePath) ? 0 : _pdfDocumentInspectionService.EstimatePageCount(_documentSession.FilePath));
        _documentSession.CurrentPage = Math.Clamp(session.CurrentPage <= 0 ? 1 : session.CurrentPage, 1, Math.Max(_documentSession.PageCount, 1));
        _currentSessionPath = session.CurrentSessionPath;
        _hasUnsavedChanges = session.HasUnsavedChanges;
        _documentSession.HasPendingSourcePdfEdits = session.HasPendingSourcePdfEdits;
        _documentSession.ZoomFactor = session.ZoomFactor <= 0 ? 1.0 : session.ZoomFactor;
        _documentSession.WorkspaceMode = session.WorkspaceMode;
        _documentSession.ShellMode = session.ShellMode;
        _documentSession.CurrentSessionPath = session.CurrentSessionPath;
        _documentSession.HasUnsavedChanges = session.HasUnsavedChanges;
        _documentSession.PdfPageStates = session.PdfPageStates.ToDictionary(
            pair => pair.Key,
            pair => new CanvasStateData
            {
                InkPayload = pair.Value.InkPayload,
                RedoPayload = pair.Value.RedoPayload,
                SurfaceWidth = pair.Value.SurfaceWidth,
                SurfaceHeight = pair.Value.SurfaceHeight
            });
        _documentSession.WhiteboardState = new CanvasStateData
        {
            InkPayload = session.WhiteboardState.InkPayload,
            RedoPayload = session.WhiteboardState.RedoPayload,
            SurfaceWidth = session.WhiteboardState.SurfaceWidth,
            SurfaceHeight = session.WhiteboardState.SurfaceHeight
        };
        _isContinuousPdfViewMode = true;
        ZoomFactor = session.ZoomFactor <= 0 ? 1.0 : session.ZoomFactor;
        RenderedPagePreview = null;
        StatusText = L($"工程已恢复。当前工作区恢复了 {_strokeCount} 条笔迹。", $"Session restored. Recovered {_strokeCount} stroke(s).");
        RaiseAll();
        SyncUndoRedo(_strokeCount > 0, false);
    }

    public bool TryMoveToPreviousPage()
    {
        if (!CanGoToPreviousPage || string.IsNullOrWhiteSpace(_documentSession.FilePath))
        {
            return false;
        }

        SetCurrentPdfPage(_documentSession.CurrentPage - 1, refreshPreview: true, updateStatusText: true);
        
        StatusText = L($"已切换到第 {_documentSession.CurrentPage} 页。", $"Moved to page {_documentSession.CurrentPage}.");
        RaiseDocUi();
        return true;
    }

    public bool TryMoveToNextPage()
    {
        if (!CanGoToNextPage || string.IsNullOrWhiteSpace(_documentSession.FilePath))
        {
            return false;
        }

        _documentSession.CurrentPage++;
        LoadPdfPreview(_documentSession.FilePath);
        StatusText = L($"已切换到第 {_documentSession.CurrentPage} 页。", $"Moved to page {_documentSession.CurrentPage}.");
        RaiseDocUi();
        return true;
    }

    public void SetCurrentPdfPage(int pageNumber, bool refreshPreview, bool updateStatusText)
    {
        if (string.IsNullOrWhiteSpace(_documentSession.FilePath))
        {
            return;
        }

        var safePage = Math.Clamp(pageNumber, 1, Math.Max(_documentSession.PageCount, 1));
        if (_documentSession.CurrentPage == safePage)
        {
            if (refreshPreview)
            {
                LoadPdfPreview(_documentSession.FilePath);
            }

            return;
        }

        _documentSession.CurrentPage = safePage;
        if (refreshPreview)
        {
            LoadPdfPreview(_documentSession.FilePath);
        }

        if (updateStatusText)
        {
            StatusText = L($"第 {_documentSession.CurrentPage} 页已打开。", $"Moved to page {_documentSession.CurrentPage}.");
        }

        RaiseDocUi();
    }

    public void ReloadCurrentPdfPreview()
    {
        if (string.IsNullOrWhiteSpace(_documentSession.FilePath))
        {
            return;
        }

        LoadPdfPreview(_documentSession.FilePath);
    }

    public void ClearRenderedPagePreview()
    {
        RenderedPagePreview = null;
        RaiseDocUi();
    }

    public void SetContinuousPdfPages(IEnumerable<ContinuousPdfPageItem> pages)
    {
        _continuousPdfPages.Clear();
        foreach (var page in pages)
        {
            _continuousPdfPages.Add(page);
        }

        RaisePropertyChanged(nameof(ContinuousPdfPages));
        RaisePropertyChanged(nameof(ContinuousPdfViewVisibility));
    }

    public void ClearContinuousPdfPages()
    {
        if (_continuousPdfPages.Count == 0)
        {
            return;
        }

        _continuousPdfPages.Clear();
        RaisePropertyChanged(nameof(ContinuousPdfPages));
    }

    public void NotifyVisibleStrokeCountChanged(int strokeCount)
    {
        _strokeCount = strokeCount;
        _documentSession.HasPendingInk = strokeCount > 0;
        RaiseDocUi();
    }

    public void NotifyCommittedPdfCreated()
    {
        _documentSession.HasCommittedInk = true;
        MarkSaved(false);
        RaiseDocUi();
    }

    public void ApplyRenderedPreview(PdfRenderResult result)
    {
        if (string.IsNullOrWhiteSpace(result.OutputImagePath) || !File.Exists(result.OutputImagePath))
        {
            return;
        }

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(result.OutputImagePath, UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        RenderedPagePreview = bitmap;

        StatusText = L($"已渲染第 {_documentSession.CurrentPage} 页真实内容。", $"Rendered the real content for page {_documentSession.CurrentPage}.");
        RaiseDocUi();
    }

    public void SetPdfSurfaceSize(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (Math.Abs(_pdfSurfaceWidth - width) < 0.01 && Math.Abs(_pdfSurfaceHeight - height) < 0.01)
        {
            return;
        }

        _pdfSurfaceWidth = width;
        _pdfSurfaceHeight = height;
        RaisePdfSurfaceUi();
    }

    public void SetZoomFactor(double zoomFactor, bool updateStatusText)
    {
        var clampedZoom = Math.Clamp(zoomFactor, 0.2, 4.0);
        ZoomFactor = clampedZoom;
        _documentSession.ZoomFactor = clampedZoom;
        if (updateStatusText)
        {
            StatusText = L($"缩放已调整到 {ZoomLabel}。", $"Zoom changed to {ZoomLabel}.");
        }

        RaiseDocUi();
    }

    public void SetSessionPath(string? path)
    {
        _currentSessionPath = path;
        _documentSession.CurrentSessionPath = path;
        RaisePropertyChanged(nameof(CurrentSessionPath));
        RaisePropertyChanged(nameof(SessionLabel));
        RaisePropertyChanged(nameof(DocumentSummary));
    }

    public void MarkDirty(bool updateStatusText)
    {
        _hasUnsavedChanges = true;
        _documentSession.HasUnsavedChanges = true;
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        RaisePropertyChanged(nameof(DocumentSummary));
        if (updateStatusText)
        {
            StatusText = L("当前工作区已有未保存更改。", "The current workspace has unsaved changes.");
        }
    }

    public void MarkSaved(bool clearStatusText)
    {
        _hasUnsavedChanges = false;
        _documentSession.HasUnsavedChanges = false;
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        RaisePropertyChanged(nameof(DocumentSummary));
        if (clearStatusText)
        {
            StatusText = L("当前内容已保存。", "The current content has been saved.");
        }
    }

    public void SetActiveToolColor(Color color)
    {
        CurrentToolConfiguration.Color = color;
        RaiseToolSettingsUi();
    }

    public void SetActiveToolThickness(double thickness)
    {
        CurrentToolConfiguration.Thickness = Math.Clamp(thickness, 1.0, 48.0);
        RaiseToolSettingsUi();
    }

    public void SetActiveToolOpacity(double opacity)
    {
        CurrentToolConfiguration.Opacity = Math.Clamp(opacity, 0.05, 1.0);
        RaiseToolSettingsUi();
    }

    public void ShowSavingToast()
    {
        _isSaveToastVisible = true;
        _isSaveToastInProgress = true;
        _saveToastSymbol = string.Empty;
        _saveToastMessage = L("保存中", "Saving");
        RaiseSaveToastUi();
    }

    public void ShowSavedToast(string? message = null)
    {
        _isSaveToastVisible = true;
        _isSaveToastInProgress = false;
        _saveToastSymbol = "✓";
        _saveToastMessage = message ?? L("已保存", "Saved");
        RaiseSaveToastUi();
    }

    public void ShowSaveFailedToast(string? message = null)
    {
        _isSaveToastVisible = true;
        _isSaveToastInProgress = false;
        _saveToastSymbol = "!";
        _saveToastMessage = message ?? L("保存失败", "Save failed");
        RaiseSaveToastUi();
    }

    public void HideSaveToast()
    {
        _isSaveToastVisible = false;
        _isSaveToastInProgress = false;
        RaiseSaveToastUi();
    }

    public Brush GetToolSelectionBrush(EditorTool tool) => tool == _activeTool
        ? FindBrush("AccentBrush", new SolidColorBrush(Color.FromRgb(30, 92, 78)))
        : FindBrush("ToolButtonBackgroundBrush", new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)));

    public Brush GetToolForegroundBrush(EditorTool tool) => tool == _activeTool
        ? FindBrush("ToolButtonSelectedForegroundBrush", Brushes.White)
        : FindBrush("ToolButtonForegroundBrush", new SolidColorBrush(Color.FromRgb(30, 36, 33)));

    private void OpenPdf()
    {
        var dialog = new OpenFileDialog
        {
            Title = L("导入 PDF", "Open PDF"),
            Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };

        if (dialog.ShowDialog() != true)
        {
            StatusText = L("已取消导入 PDF。", "Open PDF was cancelled.");
            return;
        }

        var selectedFiles = dialog.FileNames?.Length > 0 ? dialog.FileNames : [dialog.FileName];
        DocumentSession? targetDocument = null;
        var openedCount = 0;

        foreach (var fileName in selectedFiles)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                continue;
            }

            var existingDocument = _openDocuments.FirstOrDefault(document =>
                string.Equals(document.FilePath, fileName, StringComparison.OrdinalIgnoreCase));
            if (existingDocument is not null)
            {
                targetDocument = existingDocument;
                continue;
            }

            var document = new DocumentSession
            {
                Title = Path.GetFileName(fileName),
                FilePath = fileName,
                PageCount = _pdfDocumentInspectionService.EstimatePageCount(fileName),
                CurrentPage = 1,
                ZoomFactor = 1.0,
                WorkspaceMode = WorkspaceMode.PdfMarkup,
                ShellMode = _shellMode
            };

            _openDocuments.Add(document);
            targetDocument = document;
            openedCount++;
        }

        if (targetDocument is null)
        {
            StatusText = L("没有可打开的文档。", "No document was opened.");
            return;
        }

        ActivateDocument(targetDocument);
        SelectTab(RibbonTab.Home, false);
        if (!HasUnsavedChanges && !HasPendingSourcePdfEdits)
        {
            StatusText = openedCount > 1
                ? L($"已打开 {openedCount} 个文档。", $"Opened {openedCount} documents.")
                : L($"已切换到 {targetDocument.Title}。", $"Switched to {targetDocument.Title}.");
        }
    }

    public void ActivateDocument(DocumentSession? document)
    {
        var targetDocument = document ?? new DocumentSession();
        if (ReferenceEquals(_documentSession, targetDocument))
        {
            return;
        }

        _documentSession.IsActive = false;
        _documentSession.ZoomFactor = _zoomFactor;
        _documentSession.CurrentSessionPath = _currentSessionPath;
        _documentSession.HasUnsavedChanges = _hasUnsavedChanges;
        _documentSession.WorkspaceMode = _workspaceMode;

        _documentSession = targetDocument;
        _documentSession.IsActive = true;
        _workspaceMode = _documentSession.WorkspaceMode;
        _zoomFactor = _documentSession.ZoomFactor <= 0 ? 1.0 : _documentSession.ZoomFactor;
        _currentSessionPath = _documentSession.CurrentSessionPath;
        _hasUnsavedChanges = _documentSession.HasUnsavedChanges;
        RaisePropertyChanged(nameof(ActiveDocument));
        RaisePropertyChanged(nameof(HasOpenDocuments));
        RaiseDocUi();
    }

    public void RemoveDocument(DocumentSession document)
    {
        var index = _openDocuments.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        var wasActive = ReferenceEquals(_documentSession, document);
        document.IsActive = false;
        _openDocuments.RemoveAt(index);
        RaisePropertyChanged(nameof(HasOpenDocuments));

        if (!wasActive)
        {
            return;
        }

        if (_openDocuments.Count == 0)
        {
            ActivateDocument(null);
            return;
        }

        var nextIndex = Math.Min(index, _openDocuments.Count - 1);
        ActivateDocument(_openDocuments[nextIndex]);
    }

    public void LoadWorkspaceRecovery(WorkspaceRecoveryData recovery)
    {
        _openDocuments.Clear();
        _documentSession.IsActive = false;

        foreach (var session in recovery.OpenDocuments)
        {
            _openDocuments.Add(CreateDocumentSession(session));
        }

        RaisePropertyChanged(nameof(HasOpenDocuments));

        var activeDocument = _openDocuments.FirstOrDefault(document =>
            !string.IsNullOrWhiteSpace(recovery.ActiveDocumentPath) &&
            string.Equals(document.FilePath, recovery.ActiveDocumentPath, StringComparison.OrdinalIgnoreCase));

        if (activeDocument is null)
        {
            activeDocument = _openDocuments.FirstOrDefault();
        }

        _shellMode = recovery.ShellMode;
        ActivateDocument(activeDocument);
        _documentSession.ShellMode = _shellMode;
        RaiseAll();
    }

    private DocumentSession CreateDocumentSession(EditorSessionData session)
    {
        return new DocumentSession
        {
            Title = string.IsNullOrWhiteSpace(session.DocumentTitle)
                ? (string.IsNullOrWhiteSpace(session.DocumentPath) ? L("恢复的文档", "Recovered document") : Path.GetFileName(session.DocumentPath))
                : session.DocumentTitle,
            FilePath = session.DocumentPath,
            PageCount = session.PageCount > 0
                ? session.PageCount
                : (string.IsNullOrWhiteSpace(session.DocumentPath) ? 0 : _pdfDocumentInspectionService.EstimatePageCount(session.DocumentPath)),
            CurrentPage = Math.Max(1, session.CurrentPage),
            ZoomFactor = session.ZoomFactor <= 0 ? 1.0 : session.ZoomFactor,
            CurrentSessionPath = session.CurrentSessionPath,
            WorkspaceMode = session.WorkspaceMode,
            ShellMode = session.ShellMode,
            HasCommittedInk = session.HasCommittedInk,
            HasUnsavedChanges = session.HasUnsavedChanges,
            HasPendingSourcePdfEdits = session.HasPendingSourcePdfEdits,
            PdfPageStates = session.PdfPageStates.ToDictionary(
                pair => pair.Key,
                pair => new CanvasStateData
                {
                    InkPayload = pair.Value.InkPayload,
                    RedoPayload = pair.Value.RedoPayload,
                    SurfaceWidth = pair.Value.SurfaceWidth,
                    SurfaceHeight = pair.Value.SurfaceHeight
                }),
            WhiteboardState = new CanvasStateData
            {
                InkPayload = session.WhiteboardState.InkPayload,
                RedoPayload = session.WhiteboardState.RedoPayload,
                SurfaceWidth = session.WhiteboardState.SurfaceWidth,
                SurfaceHeight = session.WhiteboardState.SurfaceHeight
            }
        };
    }

    private void ToggleShellMode()
    {
        _shellMode = IsFocusMode ? ShellMode.Professional : ShellMode.Focus;
        _documentSession.ShellMode = _shellMode;
        _isRibbonExpanded = false;
        RaiseAll();
        StatusText = IsFocusMode
            ? L("已切换到专注视图。", "Switched to the focus shell.")
            : L("已切换到专业视图。", "Switched to the professional shell.");
    }

    private void LoadPdfPreview(string filePath)
    {
        var result = _pdfPreviewRenderService.RenderPagePreview(filePath, _documentSession.CurrentPage);
        if (!result.Success)
        {
            RenderedPagePreview = null;
            StatusText = L($"已导入 {_documentSession.Title}，但本地 PDF 引擎暂未成功渲染。{result.Message}", $"Loaded {_documentSession.Title}, but the local PDF engine did not render the page. {result.Message}");
            RaiseDocUi();
            return;
        }

        ApplyRenderedPreview(result);
    }

    private void ZoomIn()
    {
        SetZoomFactor(ZoomFactor + 0.1, updateStatusText: true);
    }

    private void ZoomOut()
    {
        SetZoomFactor(ZoomFactor - 0.1, updateStatusText: true);
    }

    private void ResetZoom()
    {
        SetZoomFactor(1.0, updateStatusText: false);
        StatusText = L("缩放已重置为 100%。", "Zoom reset to 100%.");
    }

    private void SetTool(EditorTool tool)
    {
        _activeTool = tool;
        RaisePropertyChanged(nameof(ActiveTool));
        RaisePropertyChanged(nameof(ActiveToolLabel));
        RaisePropertyChanged(nameof(PdfPreviewVisibility));
        RaisePropertyChanged(nameof(PdfEditingOverlayVisibility));
        RaisePropertyChanged(nameof(WorkspaceOverlayVisibility));
        RaiseToolSettingsUi();
        StatusText = L($"当前工具已切换为 {ActiveToolLabel}。", $"Active tool changed to {ActiveToolLabel}.");
    }

    private void SelectTab(RibbonTab tab, bool expand = true)
    {
        _ribbonTab = tab;
        _isRibbonExpanded = expand;
        RaiseRibbonUi();
    }

    private void ActivateRibbonTab(RibbonTab tab)
    {
        if (IsFocusMode)
        {
            ToggleRibbonTab(tab);
            return;
        }

        SelectTab(tab, false);
    }

    private void ToggleRibbonTab(RibbonTab tab)
    {
        if (_ribbonTab == tab)
        {
            _isRibbonExpanded = !_isRibbonExpanded;
        }
        else
        {
            _ribbonTab = tab;
            _isRibbonExpanded = true;
        }

        RaiseRibbonUi();
    }

    private void RaiseRibbonUi()
    {
        RaisePropertyChanged(nameof(HomeTabBrush));
        RaisePropertyChanged(nameof(DocumentTabBrush));
        RaisePropertyChanged(nameof(ViewTabBrush));
        RaisePropertyChanged(nameof(SettingsTabBrush));
        RaisePropertyChanged(nameof(HomeTabForegroundBrush));
        RaisePropertyChanged(nameof(DocumentTabForegroundBrush));
        RaisePropertyChanged(nameof(ViewTabForegroundBrush));
        RaisePropertyChanged(nameof(SettingsTabForegroundBrush));
        RaisePropertyChanged(nameof(IsRibbonExpanded));
        RaisePropertyChanged(nameof(RibbonDetailsVisibility));
        RaisePropertyChanged(nameof(StandardRibbonVisibility));
        RaisePropertyChanged(nameof(StandardRibbonDetailsVisibility));
        RaisePropertyChanged(nameof(HomeTabVisibility));
        RaisePropertyChanged(nameof(DocumentTabVisibility));
        RaisePropertyChanged(nameof(ViewTabVisibility));
        RaisePropertyChanged(nameof(SettingsTabVisibility));
    }

    private void SetLanguage(bool chinese)
    {
        _isChinese = chinese;
        RaiseAll();
        StatusText = L("界面语言已切换为中文。", "The interface language has been switched to English.");
    }

    private void RaiseToolSettingsUi()
    {
        RaisePropertyChanged(nameof(SelectedToolColorBrush));
        RaisePropertyChanged(nameof(SelectedToolThickness));
        RaisePropertyChanged(nameof(SelectedToolOpacity));
        RaisePropertyChanged(nameof(ToolSettingsTitle));
        RaisePropertyChanged(nameof(PressureSupportStatus));
        RaisePropertyChanged(nameof(PenTelemetry));
    }

    private void RaiseSaveToastUi()
    {
        RaisePropertyChanged(nameof(SaveToastVisibility));
        RaisePropertyChanged(nameof(IsSaveToastInProgress));
        RaisePropertyChanged(nameof(SaveToastMessage));
        RaisePropertyChanged(nameof(SaveToastSymbol));
    }

    private Brush TabBrush(RibbonTab tab) => _ribbonTab == tab
        ? FindBrush("AccentBrush", new SolidColorBrush(Color.FromRgb(30, 92, 78)))
        : FindBrush("PanelAltBackgroundBrush", new SolidColorBrush(Color.FromRgb(234, 228, 213)));

    private Brush TabForegroundBrush(RibbonTab tab) => _ribbonTab == tab
        ? Brushes.White
        : FindBrush("TextPrimaryBrush", new SolidColorBrush(Color.FromRgb(30, 36, 33)));

    private Visibility TabVisibility(RibbonTab tab) => _ribbonTab == tab ? Visibility.Visible : Visibility.Collapsed;

    private string L(string chinese, string english) => _isChinese ? chinese : english;

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        RaiseAll();
    }

    private void OpenDocuments_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RaisePropertyChanged(nameof(HasOpenDocuments));
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActiveToolLabel))
        {
            RaisePropertyChanged(nameof(PenTelemetry));
        }
    }

    private void RaiseDocUi()
    {
        RaisePropertyChanged(nameof(DocumentBreadcrumb));
        RaisePropertyChanged(nameof(DocumentSummary));
        RaisePropertyChanged(nameof(ExportModeStatus));
        RaisePropertyChanged(nameof(OverlayModeLabel));
        RaisePropertyChanged(nameof(PageLabel));
        RaisePropertyChanged(nameof(CompactPageLabel));
        RaisePropertyChanged(nameof(PdfNavigationVisibility));
        RaisePropertyChanged(nameof(ContinuousPdfViewVisibility));
        RaisePropertyChanged(nameof(CanGoToPreviousPage));
        RaisePropertyChanged(nameof(CanGoToNextPage));
        RaisePropertyChanged(nameof(PdfPreviewVisibility));
        RaisePropertyChanged(nameof(CurrentPageNumber));
        RaisePropertyChanged(nameof(TotalPageCount));
        RaisePropertyChanged(nameof(ActiveWorkspaceLabel));
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        RaisePropertyChanged(nameof(HasPendingSourcePdfEdits));
    }

    private void RaisePdfSurfaceUi()
    {
        RaisePropertyChanged(nameof(SurfaceWidth));
        RaisePropertyChanged(nameof(SurfaceHeight));
        RaisePropertyChanged(nameof(ZoomedSurfaceWidth));
        RaisePropertyChanged(nameof(ZoomedSurfaceHeight));
    }

    private void RaiseAll()
    {
        var properties = new[]
        {
            nameof(AppTitle), nameof(HomeTabLabel), nameof(DocumentTabLabel), nameof(ViewTabLabel), nameof(SettingsTabLabel),
            nameof(QuickOpenPdfLabel), nameof(QuickMergeLabel), nameof(ToolsGroupLabel), nameof(NavigationGroupLabel),
            nameof(ToolsMenuLabel), nameof(NavigationMenuLabel), nameof(HandLabel), nameof(PenLabel), nameof(HighlighterLabel), nameof(EraserLabel), nameof(LassoLabel), nameof(TextToolLabel),
            nameof(SignatureLabel), nameof(PreviousPageLabel), nameof(NextPageLabel), nameof(UndoLabel), nameof(RedoLabel),
            nameof(FocusModeLabel), nameof(ImportExportGroupLabel), nameof(EditableGroupLabel),
            nameof(DocumentInfoGroupLabel), nameof(ImportPdfLabel), nameof(ExportPdfLabel), nameof(MergeFlattenedLabel),
            nameof(SaveEditableLabel), nameof(OpenEditableLabel), nameof(ZoomGroupLabel), nameof(ViewGroupLabel),
            nameof(ZoomInLabel), nameof(ZoomOutLabel), nameof(ResetZoomLabel), nameof(LanguageGroupLabel),
            nameof(ThemeGroupLabel), nameof(ThemeModeLabel), nameof(ThemeModeLightLabel), nameof(ThemeModeDarkLabel),
            nameof(ThemeModeFollowSystemLabel), nameof(ThemeModeScheduledLabel), nameof(ThemeDarkStartLabel), nameof(ThemeLightStartLabel),
            nameof(SettingsGroupLabel), nameof(LanguageChineseLabel), nameof(LanguageEnglishLabel), nameof(ViewHintText),
            nameof(SettingsHintText), nameof(HomeTabBrush), nameof(DocumentTabBrush), nameof(ViewTabBrush), nameof(SettingsTabBrush),
            nameof(HomeTabForegroundBrush), nameof(DocumentTabForegroundBrush), nameof(ViewTabForegroundBrush), nameof(SettingsTabForegroundBrush),
            nameof(IsRibbonExpanded), nameof(RibbonDetailsVisibility), nameof(StandardRibbonVisibility), nameof(StandardRibbonDetailsVisibility),
            nameof(HomeTabVisibility), nameof(DocumentTabVisibility), nameof(ViewTabVisibility), nameof(SettingsTabVisibility),
            nameof(CurrentShellModeLabel), nameof(ActiveWorkspaceLabel), nameof(ActiveToolLabel), nameof(PressureSupportStatus),
            nameof(WorkspaceChromeBrush), nameof(EditingSurfaceBrush), nameof(EditingSurfaceBorderBrush), nameof(EditingSurfaceBorderThickness),
            nameof(EditingSurfaceCornerRadius), nameof(SurfaceMargin), nameof(SurfaceWidth), nameof(SurfaceHeight), nameof(ZoomedSurfaceWidth), nameof(ZoomedSurfaceHeight),
            nameof(PdfEditingOverlayVisibility), nameof(WorkspaceOverlayVisibility),
            nameof(DocumentFilePath), nameof(DocumentTitleForExport), nameof(SessionLabel), nameof(CurrentSessionPath),
            nameof(HasUnsavedChanges), nameof(HasPendingSourcePdfEdits), nameof(HasOpenDocuments), nameof(ToolSettingsTitle), nameof(CommonColorsLabel), nameof(StandardColorsLabel),
            nameof(ColorWheelLabel), nameof(ThicknessLabel), nameof(OpacityLabel), nameof(SelectedToolColorBrush),
            nameof(SelectedToolThickness), nameof(SelectedToolOpacity), nameof(ClosePromptTitle), nameof(ClosePromptMessage),
            nameof(ClosePromptSaveLabel), nameof(ClosePromptCancelLabel), nameof(ClosePromptCloseOnlyLabel),
            nameof(PropertiesLabel), nameof(PropertiesWindowTitle), nameof(SaveToastVisibility), nameof(IsSaveToastInProgress),
            nameof(SaveToastMessage), nameof(SaveToastSymbol), nameof(IsContinuousPdfViewMode), nameof(PdfNavigationVisibility),
            nameof(CompactPageLabel), nameof(ContinuousPdfViewVisibility), nameof(ContinuousPdfPages),
            nameof(ThemeModeOptions), nameof(ThemeTimeOptions), nameof(SelectedThemeMode), nameof(ScheduledDarkStartMinutes),
            nameof(ScheduledLightStartMinutes), nameof(ScheduledThemeVisibility), nameof(ThemeStatusText)
        };

        foreach (var property in properties)
        {
            RaisePropertyChanged(property);
        }

        RaiseDocUi();
    }

    private static IReadOnlyList<ThemeTimeOption> BuildThemeTimeOptions()
    {
        var items = new List<ThemeTimeOption>();
        for (var hour = 0; hour < 24; hour++)
        {
            for (var minute = 0; minute < 60; minute += 30)
            {
                var totalMinutes = (hour * 60) + minute;
                items.Add(new ThemeTimeOption
                {
                    Minutes = totalMinutes,
                    Label = $"{hour:00}:{minute:00}"
                });
            }
        }

        return items;
    }

    private static string FormatThemeTime(int minutes)
    {
        var normalized = ((minutes % (24 * 60)) + (24 * 60)) % (24 * 60);
        return $"{normalized / 60:00}:{normalized % 60:00}";
    }

    private static Brush FindBrush(string resourceKey, Brush fallback)
    {
        if (WpfApplication.Current?.Resources[resourceKey] is Brush brush)
        {
            return brush;
        }

        return fallback;
    }
}

