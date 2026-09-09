using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Views;

public partial class EditorLayout : UserControl
{
    private enum MouseGestureKind
    {
        None,
        MiddleSelect,
        RightErase,
    }

    private ViewModels.EditorViewModel? _editorViewModel;
    private MouseGestureKind _activeMouseGesture;
    private ContinuousPageSurface? _activeContinuousEraserSurface;
    private ContinuousPageSurface? _activeContinuousStylusEraserSurface;
    private EditorToolKind? _stylusButtonRestoreTool;
    private StylusDevice? _stylusButtonDevice;
    private Guid? _stylusButtonGuid;
    private StylusDevice? _activeStylusDevice;
    private bool _stylusButtonIsDown;
    private bool _stylusKeyboardEraserIsDown;
    private bool _stylusKeyboardSelectionIsDown;
    private bool _stylusTipIsDown;
    private bool _restoreStylusToolAfterTipUp;
    private EditorToolKind? _stylusTemporaryTool;

    public static readonly DependencyProperty IsCompactLayoutProperty =
        DependencyProperty.Register(
            nameof(IsCompactLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsDenseLayoutProperty =
        DependencyProperty.Register(
            nameof(IsDenseLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsChromeCollapsedProperty =
        DependencyProperty.Register(
            nameof(IsChromeCollapsed),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public EditorLayout()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, HandleUndoExecuted, HandleUndoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, HandleRedoExecuted, HandleRedoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, HandleDeleteExecuted, HandleDeleteCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.IncreaseZoom, HandleSelectionScaleUpExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.DecreaseZoom, HandleSelectionScaleDownExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, HandlePasteExecuted, HandlePasteCanExecute));
        Loaded += (_, _) => UpdateResponsiveState();
        SizeChanged += (_, _) => UpdateResponsiveState();
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        DataContextChanged += EditorLayout_DataContextChanged;
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusButtonDownEvent,
            new StylusButtonEventHandler(WorkspaceHost_PreviewStylusButtonDown),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusButtonUpEvent,
            new StylusButtonEventHandler(WorkspaceHost_PreviewStylusButtonUp),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusDownEvent,
            new StylusDownEventHandler(WorkspaceHost_PreviewStylusDown),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusMoveEvent,
            new StylusEventHandler(WorkspaceHost_PreviewStylusMove),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusUpEvent,
            new StylusEventHandler(WorkspaceHost_PreviewStylusUp),
            handledEventsToo: true);
    }

    public bool IsCompactLayout
    {
        get => (bool)GetValue(IsCompactLayoutProperty);
        private set => SetValue(IsCompactLayoutProperty, value);
    }

    public bool IsDenseLayout
    {
        get => (bool)GetValue(IsDenseLayoutProperty);
        private set => SetValue(IsDenseLayoutProperty, value);
    }

    public bool IsChromeCollapsed
    {
        get => (bool)GetValue(IsChromeCollapsedProperty);
        private set => SetValue(IsChromeCollapsedProperty, value);
    }

    private void UpdateResponsiveState()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        var isCompact = width > 0 && width < 1320;
        var isDense = !isCompact && width > 0 && (width < 1520 || (height > 0 && height < 940));

        if (IsCompactLayout != isCompact)
        {
            IsCompactLayout = isCompact;
        }

        if (IsDenseLayout != isDense)
        {
            IsDenseLayout = isDense;
        }
    }

    private void EditorLayout_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged -= EditorViewModel_PropertyChanged;
        }

        _editorViewModel = e.NewValue as ViewModels.EditorViewModel;

        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged += EditorViewModel_PropertyChanged;
            IsChromeCollapsed = _editorViewModel.IsChromeCollapsed;
        }
        else
        {
            IsChromeCollapsed = false;
        }
    }

    private void EditorViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(ViewModels.EditorViewModel.IsChromeCollapsed) and
            not nameof(ViewModels.EditorViewModel.IsFullscreenToolbarExpanded))
        {
            return;
        }

        if (_editorViewModel is not null)
        {
            IsChromeCollapsed = _editorViewModel.IsChromeCollapsed;
        }

        InvalidateVisual();
        InvalidateMeasure();
        InvalidateArrange();
        UpdateLayout();
    }

    private void HandleUndoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.IsWhiteboardDocument == true && WhiteboardWorkspace.CanUndo)
        {
            WhiteboardWorkspace.Undo();
        }
        else if (vm?.CanUndoImage == true)
        {
            vm.UndoImageOperation();
        }
        else if (Workspace.CanUndo)
        {
            Workspace.Undo();
        }

        e.Handled = true;
    }

    private void HandleRedoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.IsWhiteboardDocument == true && WhiteboardWorkspace.CanRedo)
        {
            WhiteboardWorkspace.Redo();
        }
        else if (vm?.CanRedoImage == true)
        {
            vm.RedoImageOperation();
        }
        else if (Workspace.CanRedo)
        {
            Workspace.Redo();
        }

        e.Handled = true;
    }

    private void HandleUndoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        e.CanExecute = vm?.IsWhiteboardDocument == true
            ? WhiteboardWorkspace.CanUndo
            : (vm?.CanUndoImage == true) || Workspace.CanUndo;
        e.Handled = true;
    }

    private void HandleRedoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        e.CanExecute = vm?.IsWhiteboardDocument == true
            ? WhiteboardWorkspace.CanRedo
            : (vm?.CanRedoImage == true) || Workspace.CanRedo;
        e.Handled = true;
    }

    private void HandleDeleteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            return;
        }

        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } &&
            WhiteboardWorkspace.CanDeleteSelection)
        {
            WhiteboardWorkspace.DeleteSelection();
        }
        else if (Workspace.CanDeleteSelection)
        {
            Workspace.DeleteSelection();
        }

        e.Handled = true;
    }

    private void HandleDeleteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        e.CanExecute = DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true }
            ? WhiteboardWorkspace.CanDeleteSelection
            : Workspace.CanDeleteSelection;
        e.Handled = true;
    }

    private void HandleSelectionScaleUpExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } whiteboard)
        {
            if (WhiteboardWorkspace.HasLassoSelection)
            {
                WhiteboardWorkspace.ScaleSelection(1.05);
            }
            else
            {
                whiteboard.ZoomIn();
            }
        }
        else
        {
            if (Workspace.HasLassoSelection)
            {
                Workspace.ScaleSelection(1.05);
            }
            else
            {
                (DataContext as ViewModels.EditorViewModel)?.ZoomIn();
            }
        }
        e.Handled = true;
    }

    private void HandleSelectionScaleDownExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } whiteboard)
        {
            if (WhiteboardWorkspace.HasLassoSelection)
            {
                WhiteboardWorkspace.ScaleSelection(0.95);
            }
            else
            {
                whiteboard.ZoomOut();
            }
        }
        else
        {
            if (Workspace.HasLassoSelection)
            {
                Workspace.ScaleSelection(0.95);
            }
            else
            {
                (DataContext as ViewModels.EditorViewModel)?.ZoomOut();
            }
        }
        e.Handled = true;
    }

    private void HandleSelectionScaleCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is ViewModels.EditorViewModel { HasDocument: true };
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TryBeginStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11 && DataContext is ViewModels.EditorViewModel fullscreenEditor)
        {
            fullscreenEditor.ToggleFullscreen();
            e.Handled = true;
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (e.Key == Key.Escape && vm is not null && (vm.IsAnyPopupOpen || vm.IsCommentEditorOpen))
        {
            vm.CloseAllPopups();
            e.Handled = true;
            return;
        }

        var isTextInputFocused = IsTextEditingFocus();

        // Do not steal text-editing shortcuts from comment editors.
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !isTextInputFocused)
        {
            if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument
                && ClipboardContainsImage())
            {
                editor.InsertImageFromClipboard();
                e.Handled = true;
                return;
            }
        }

        if (isTextInputFocused || ShouldPreserveControlNavigation(e.Key))
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && TrySelectToolShortcut(e.Key))
        {
            e.Handled = true;
            return;
        }

        var isWhiteboard = DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true };
        var hasLassoSelection = isWhiteboard
            ? WhiteboardWorkspace.HasLassoSelection
            : Workspace.HasLassoSelection;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.A)
        {
            if (isWhiteboard) WhiteboardWorkspace.SelectAllEditableContent(); else Workspace.SelectAllEditableContent();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && hasLassoSelection)
        {
            if (isWhiteboard) WhiteboardWorkspace.ClearEditableSelection(); else Workspace.ClearEditableSelection();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            switch (e.Key)
            {
                case Key.OemPlus:
                case Key.Add:
                    if (hasLassoSelection)
                    {
                        if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.05); else Workspace.ScaleSelection(1.05);
                    }
                    else
                    {
                        vm?.ZoomIn();
                    }
                    e.Handled = true;
                    return;
                case Key.OemMinus:
                case Key.Subtract:
                    if (hasLassoSelection)
                    {
                        if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(0.95); else Workspace.ScaleSelection(0.95);
                    }
                    else
                    {
                        vm?.ZoomOut();
                    }
                    e.Handled = true;
                    return;
                case Key.D0 when !hasLassoSelection:
                    vm?.ResetZoom();
                    e.Handled = true;
                    return;
            }
        }

        if (!hasLassoSelection)
        {
            return;
        }

        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10d : 2d;
        switch (e.Key)
        {
            case Key.Left:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(-step, 0); else Workspace.NudgeSelection(-step, 0);
                e.Handled = true;
                break;
            case Key.Right:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(step, 0); else Workspace.NudgeSelection(step, 0);
                e.Handled = true;
                break;
            case Key.Up:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(0, -step); else Workspace.NudgeSelection(0, -step);
                e.Handled = true;
                break;
            case Key.Down:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(0, step); else Workspace.NudgeSelection(0, step);
                e.Handled = true;
                break;
            case Key.R when vm?.HasSelectedImageAnnotations == true &&
                            !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
                            !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt):
                vm.PushImageUndoState("Transform");
                vm.RotateSelectedImageAnnotations(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -15 : 15);
                e.Handled = true;
                break;
            case Key.OemPlus:
            case Key.Add:
                if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.1); else Workspace.ScaleSelection(1.1);
                e.Handled = true;
                break;
            case Key.OemMinus:
            case Key.Subtract:
                if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.0 / 1.1); else Workspace.ScaleSelection(1.0 / 1.1);
                e.Handled = true;
                break;
            case Key.Delete:
            case Key.Back:
                if (isWhiteboard) WhiteboardWorkspace.DeleteSelection(); else Workspace.DeleteSelection();
                e.Handled = true;
                break;
        }
    }

    private void ScrimBorder_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AddPagePopup.IsOperationInProgress || WhiteMarginPopup.IsOperationInProgress)
        {
            return;
        }

        if (DataContext is ViewModels.EditorViewModel editor)
        {
            if (editor.IsCommentActionOpen
                || editor.IsDeleteConfirmationOpen
                || editor.IsLayerNameOpen
                || editor.IsLayerEditorOpen)
            {
                e.Handled = true;
                return;
            }

            editor.CloseAllPopups();
        }

        e.Handled = true;
    }

    private void CommentEditorLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor)
        {
            editor.CloseCommentEditor();
        }

        e.Handled = true;
    }

    private void CommentEditorOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (TryEndStylusKeyboardShortcut(e))
        {
            e.Handled = true;
        }
    }

    private bool TrySelectToolShortcut(Key key)
    {
        if (DataContext is not ViewModels.EditorViewModel editor || !editor.HasDocument)
        {
            return false;
        }

        var tool = key switch
        {
            Key.V => EditorToolKind.Select,
            Key.P => EditorToolKind.Pen,
            Key.H => EditorToolKind.Highlighter,
            Key.E => EditorToolKind.Eraser,
            Key.L => EditorToolKind.Lasso,
            Key.S => EditorToolKind.Shape,
            Key.C => EditorToolKind.Comment,
            _ => (EditorToolKind?)null,
        };
        if (tool is not EditorToolKind selectedTool)
        {
            return false;
        }

        editor.SelectTool(selectedTool);
        FocusActiveWorkspace();
        return true;
    }

    public bool TrySelectToolShortcutFromHost(Key key)
        => TrySelectToolShortcut(key);

    public bool TryHandleStylusShortcutFromHost(KeyEventArgs e)
    {
        if (TryBeginStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return true;
        }

        return false;
    }

    public bool TryHandleStylusShortcutKeyUpFromHost(KeyEventArgs e)
    {
        if (TryEndStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return true;
        }

        return false;
    }

    private bool HasEditableSelection()
        => _editorViewModel?.HasEditableSelection == true
            || (_editorViewModel?.IsWhiteboardDocument == true ? WhiteboardWorkspace.HasLassoSelection : Workspace.HasLassoSelection);

    public bool HasActiveEditableSelection => HasEditableSelection();

    public bool CanUndoActive => _editorViewModel?.IsWhiteboardDocument == true
        ? WhiteboardWorkspace.CanUndo
        : (_editorViewModel?.CanUndoImage == true) || Workspace.CanUndo;

    public bool CanRedoActive => _editorViewModel?.IsWhiteboardDocument == true
        ? WhiteboardWorkspace.CanRedo
        : (_editorViewModel?.CanRedoImage == true) || Workspace.CanRedo;

    public void UndoActive()
    {
        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.IsWhiteboardDocument == true && WhiteboardWorkspace.CanUndo)
        {
            WhiteboardWorkspace.Undo();
        }
        else if (vm?.CanUndoImage == true)
        {
            vm.UndoImageOperation();
        }
        else if (Workspace.CanUndo)
        {
            Workspace.Undo();
        }
    }

    public void RedoActive()
    {
        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.IsWhiteboardDocument == true && WhiteboardWorkspace.CanRedo)
        {
            WhiteboardWorkspace.Redo();
        }
        else if (vm?.CanRedoImage == true)
        {
            vm.RedoImageOperation();
        }
        else if (Workspace.CanRedo)
        {
            Workspace.Redo();
        }
    }

    public void DeleteActiveSelection() => DeleteSelectionFromUi();

    public void NudgeActiveSelection(double deltaX, double deltaY)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.NudgeSelection(deltaX, deltaY);
        }
        else
        {
            Workspace.NudgeSelection(deltaX, deltaY);
        }
    }

    public void ScaleActiveSelection(double scaleFactor)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ScaleSelection(scaleFactor);
        }
        else
        {
            Workspace.ScaleSelection(scaleFactor);
        }
    }

    public void SelectAllActiveContent()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.SelectAllEditableContent();
        }
        else
        {
            Workspace.SelectAllEditableContent();
        }
    }

    public void ClearActiveSelection()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ClearEditableSelection();
        }
        else
        {
            Workspace.ClearEditableSelection();
        }
    }

    private static bool IsTextEditingFocus()
        => Keyboard.FocusedElement is TextBoxBase or PasswordBox;

    private static bool ShouldPreserveControlNavigation(Key key)
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        var preservesNavigation = key is Key.Left or Key.Right or Key.Up or Key.Down or
            Key.Home or Key.End or Key.PageUp or Key.PageDown;
        if (!preservesNavigation)
        {
            return false;
        }

        return FindVisualAncestor<Slider>(focused) is not null
            || FindVisualAncestor<ScrollBar>(focused) is not null
            || FindVisualAncestor<ComboBox>(focused) is not null
            || FindVisualAncestor<Selector>(focused) is not null
            || FindVisualAncestor<ButtonBase>(focused) is not null;
    }

    private static T? FindVisualAncestor<T>(DependencyObject source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void FocusActiveWorkspace()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.FocusWorkspaceForKeyboard();
        }
        else
        {
            Workspace.FocusWorkspaceForKeyboard();
        }
    }

    private void ApplySelectionColor(Color color)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionColor(color);
        else Workspace.ApplySelectionColor(color);
        RestoreWorkspaceKeyboardFocus();
    }

    private void ApplySelectionThickness(double thickness)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionThickness(thickness);
        else Workspace.ApplySelectionThickness(thickness);
        RestoreWorkspaceKeyboardFocus();
    }

    private void ApplySelectionFill(Color color)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionFill(color);
        else Workspace.ApplySelectionFill(color);
        RestoreWorkspaceKeyboardFocus();
    }

    private void DeleteSelectionFromUi()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.DeleteSelection();
        else Workspace.DeleteSelection();
        RestoreWorkspaceKeyboardFocus();
    }

    private void RestoreWorkspaceKeyboardFocus()
    {
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(FocusActiveWorkspace));
    }

    private void WorkspaceHost_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            BeginRightButtonEraser(e);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle)
        {
            SelectAtMiddleButton(e);
            _activeMouseGesture = MouseGestureKind.MiddleSelect;
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusButtonDown(object sender, StylusButtonEventArgs e)
    {
        var temporaryTool = ResolveTemporaryStylusButtonTool(e);
        if (temporaryTool is null ||
            !IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject) ||
            _editorViewModel is not { HasDocument: true } editor)
        {
            return;
        }

        if (_stylusButtonRestoreTool is null)
        {
            _stylusButtonRestoreTool = editor.SelectedTool;
            _stylusButtonDevice = e.StylusDevice;
            _stylusButtonGuid = e.StylusButton?.Guid;
            _stylusButtonIsDown = true;
            _stylusTemporaryTool = temporaryTool;
            _restoreStylusToolAfterTipUp = false;
            if (temporaryTool == EditorToolKind.Eraser)
            {
                editor.BeginTemporaryEraser();
            }
            else
            {
                editor.BeginTemporarySelection();
            }
            FocusActiveWorkspace();

            if (_stylusTipIsDown && temporaryTool == EditorToolKind.Eraser)
            {
                BeginStylusButtonEraser(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));
            }
        }

        e.Handled = true;
    }

    private void WorkspaceHost_PreviewStylusButtonUp(object sender, StylusButtonEventArgs e)
    {
        if (_stylusButtonRestoreTool is null ||
            (_stylusButtonDevice is not null && !ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            return;
        }

        // Match release to the exact side button that started the gesture.
        // Some tablet drivers also report the pen tip as a stylus button, so a
        // tip button-up must not end a still-held barrel-button gesture.
        if (_stylusButtonGuid is not Guid buttonGuid ||
            e.StylusButton?.Guid != buttonGuid)
        {
            return;
        }

        _stylusButtonIsDown = false;
        if (_stylusTemporaryTool == EditorToolKind.Eraser)
        {
            EndStylusButtonEraser();
        }
        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
        }
        else
        {
            RestoreStylusButtonTool();
        }

        e.Handled = true;
    }

    private static EditorToolKind? ResolveTemporaryStylusButtonTool(StylusButtonEventArgs e)
    {
        // The shortcut is pressed while the pen is hovering. A number of
        // drivers report ordinary tip contact as PreviewStylusButtonDown too;
        // InAir is the reliable way to keep those packets out of this path.
        if (!e.InAir)
        {
            return null;
        }

        var name = e.StylusButton?.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        // Tablet drivers expose the pen tip as a stylus button as well. Only
        // side/barrel buttons may activate a temporary mode; otherwise a normal
        // tip-down packet can accidentally switch every stroke to erase/select.
        var isSecondSideButton = name.Contains("Barrel2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("BarrelButton2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Side2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Auxiliary2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("XButton2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Button2", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Middle", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Select", StringComparison.OrdinalIgnoreCase);
        if (isSecondSideButton)
        {
            return EditorToolKind.Select;
        }

        var isFirstSideButton = name.Contains("Barrel", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Side", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Secondary", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Auxiliary", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("XButton1", StringComparison.OrdinalIgnoreCase);
        return isFirstSideButton ? EditorToolKind.Eraser : null;
    }

    private void WorkspaceHost_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (!IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _activeStylusDevice = e.StylusDevice;
        _stylusTipIsDown = true;

        if (_stylusButtonRestoreTool is not null &&
            _stylusTemporaryTool == EditorToolKind.Eraser &&
            (_stylusButtonIsDown || _stylusKeyboardEraserIsDown) &&
            (_stylusButtonDevice is null || ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            BeginStylusButtonEraser(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_stylusKeyboardEraserIsDown && !Keyboard.IsKeyDown(Key.E))
        {
            _stylusKeyboardEraserIsDown = false;
            EndStylusButtonEraser();
            RestoreStylusButtonTool();
        }
        else if (_stylusKeyboardSelectionIsDown && !Keyboard.IsKeyDown(Key.V))
        {
            _stylusKeyboardSelectionIsDown = false;
            RestoreStylusButtonTool();
        }

        if (_stylusButtonRestoreTool is not null &&
            _stylusTemporaryTool == EditorToolKind.Eraser &&
            (_stylusButtonIsDown || _stylusKeyboardEraserIsDown) &&
            _stylusTipIsDown &&
            (_stylusButtonDevice is null || ReferenceEquals(_stylusButtonDevice, e.StylusDevice)) &&
            IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            ContinueStylusButtonEraser(e.GetPosition(WorkspaceHost));
            e.Handled = true;
            return;
        }

        // Some tablet drivers expose the pen barrel button as a promoted right
        // mouse button. Keep erasing on the stylus packet stream in that case,
        // because the driver may not promote subsequent moves to MouseMove.
        if (_activeMouseGesture == MouseGestureKind.RightErase &&
            IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            ContinueRightButtonEraser(e.GetPosition(WorkspaceHost));
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (_activeStylusDevice is not null && !ReferenceEquals(_activeStylusDevice, e.StylusDevice))
        {
            return;
        }

        _stylusTipIsDown = false;
        _activeStylusDevice = null;
        if (_stylusTemporaryTool == EditorToolKind.Eraser)
        {
            EndStylusButtonEraser();
        }
        if ((_stylusKeyboardEraserIsDown && !Keyboard.IsKeyDown(Key.E)) ||
            (_stylusKeyboardSelectionIsDown && !Keyboard.IsKeyDown(Key.V)))
        {
            if (_stylusTemporaryTool == EditorToolKind.Eraser)
            {
                EndStylusButtonEraser();
            }
            _stylusKeyboardEraserIsDown = false;
            _stylusKeyboardSelectionIsDown = false;
            RestoreStylusButtonTool();
            return;
        }

        if (_stylusButtonRestoreTool is null ||
            (_stylusButtonDevice is not null && !ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            return;
        }

        if (_restoreStylusToolAfterTipUp)
        {
            RestoreStylusButtonTool();
        }
    }

    private void RestoreStylusButtonTool()
    {
        var editor = _editorViewModel;
        _stylusButtonRestoreTool = null;
        _stylusButtonDevice = null;
        _stylusButtonGuid = null;
        _activeStylusDevice = null;
        _stylusButtonIsDown = false;
        _stylusKeyboardEraserIsDown = false;
        _stylusKeyboardSelectionIsDown = false;
        _stylusTemporaryTool = null;
        _stylusTipIsDown = false;
        _restoreStylusToolAfterTipUp = false;

        editor?.EndTemporaryEraser();
        editor?.EndTemporarySelection();
        FocusActiveWorkspace();
    }

    private void BeginStylusButtonEraser(DependencyObject? source, Point workspacePoint)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.BeginStylusEraser(workspacePoint);
        }
        else if (FindVisualParent<ContinuousPageSurface>(source) is { } continuousSurface)
        {
            _activeContinuousStylusEraserSurface = continuousSurface;
            continuousSurface.BeginStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, continuousSurface));
        }
        else
        {
            Workspace.BeginStylusEraser(WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void ContinueStylusButtonEraser(Point workspacePoint)
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, _activeContinuousStylusEraserSurface));
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else
        {
            Workspace.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void EndStylusButtonEraser()
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.EndStylusEraser();
            _activeContinuousStylusEraserSurface = null;
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.EndStylusEraser();
        }
        else
        {
            Workspace.EndStylusEraser();
        }
    }

    private bool TryBeginStylusKeyboardShortcut(KeyEventArgs e)
    {
        if (e.Key is not (Key.E or Key.V) || e.IsRepeat ||
            Keyboard.Modifiers != ModifierKeys.None ||
            IsTextEditingFocus() ||
            _stylusButtonRestoreTool is not null ||
            _editorViewModel is not { HasDocument: true } editor ||
            !IsStylusKeyboardShortcutContext())
        {
            return false;
        }

        var stylus = Stylus.CurrentStylusDevice;
        var temporaryTool = e.Key == Key.E ? EditorToolKind.Eraser : EditorToolKind.Select;
        _stylusKeyboardEraserIsDown = temporaryTool == EditorToolKind.Eraser;
        _stylusKeyboardSelectionIsDown = temporaryTool == EditorToolKind.Select;
        _stylusTemporaryTool = temporaryTool;
        _stylusButtonRestoreTool = editor.SelectedTool;
        _stylusButtonDevice = stylus;
        _stylusButtonGuid = null;
        _stylusButtonIsDown = false;
        _restoreStylusToolAfterTipUp = false;
        if (temporaryTool == EditorToolKind.Eraser)
        {
            editor.BeginTemporaryEraser();
        }
        else
        {
            editor.BeginTemporarySelection();
        }
        FocusActiveWorkspace();

        if (_stylusTipIsDown && temporaryTool == EditorToolKind.Eraser)
        {
            BeginStylusButtonEraser(stylus?.DirectlyOver as DependencyObject, stylus?.GetPosition(WorkspaceHost) ?? new Point());
        }

        return true;
    }

    private bool TryEndStylusKeyboardShortcut(KeyEventArgs e)
    {
        var isEraserKey = e.Key == Key.E && _stylusKeyboardEraserIsDown;
        var isSelectionKey = e.Key == Key.V && _stylusKeyboardSelectionIsDown;
        if (!isEraserKey && !isSelectionKey)
        {
            return false;
        }

        _stylusKeyboardEraserIsDown = false;
        _stylusKeyboardSelectionIsDown = false;
        if (isEraserKey)
        {
            EndStylusButtonEraser();
        }
        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
        }
        else
        {
            RestoreStylusButtonTool();
        }

        return true;
    }

    private bool IsStylusKeyboardShortcutContext()
    {
        var stylus = _activeStylusDevice ?? Stylus.CurrentStylusDevice;
        if (stylus is null || !stylus.InRange || (!stylus.InAir && !_stylusTipIsDown))
        {
            return false;
        }

        return IsWorkspaceCanvasInputSource(stylus.DirectlyOver as DependencyObject);
    }

    private bool IsWorkspaceInputSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, WorkspaceHost))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private bool IsWorkspaceCanvasInputSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, WorkspaceHost))
        {
            if (ReferenceEquals(current, Workspace) || ReferenceEquals(current, WhiteboardWorkspace))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void WorkspaceHost_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_activeMouseGesture != MouseGestureKind.RightErase)
        {
            return;
        }

        ContinueRightButtonEraser(e.GetPosition(WorkspaceHost));

        e.Handled = true;
    }

    private void WorkspaceHost_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right && _activeMouseGesture == MouseGestureKind.RightErase)
        {
            EndRightButtonEraser();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle && _activeMouseGesture == MouseGestureKind.MiddleSelect)
        {
            _activeMouseGesture = MouseGestureKind.None;
            e.Handled = true;
        }
    }

    private void WorkspaceHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_activeMouseGesture == MouseGestureKind.RightErase)
        {
            EndRightButtonEraser();
        }
        else
        {
            _activeMouseGesture = MouseGestureKind.None;
        }
    }

    private void SelectAtMiddleButton(MouseButtonEventArgs e)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.SelectContentAt(e.GetPosition(WhiteboardWorkspace));
        }
        else if (FindVisualParent<ContinuousPageSurface>(e.OriginalSource as DependencyObject) is { } continuousSurface)
        {
            continuousSurface.SelectContentAt(e.GetPosition(continuousSurface));
        }
        else
        {
            Workspace.SelectContentAt(e.GetPosition(Workspace));
        }

        FocusActiveWorkspace();
    }

    private void BeginRightButtonEraser(MouseButtonEventArgs e)
    {
        _activeMouseGesture = MouseGestureKind.RightErase;
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.BeginMouseEraser(e.GetPosition(WhiteboardWorkspace));
        }
        else if (FindVisualParent<ContinuousPageSurface>(e.OriginalSource as DependencyObject) is { } continuousSurface)
        {
            _activeContinuousEraserSurface = continuousSurface;
            continuousSurface.BeginMouseEraser(e.GetPosition(continuousSurface));
        }
        else
        {
            Workspace.BeginMouseEraser(e.GetPosition(Workspace));
        }

    }

    private void EndRightButtonEraser()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.EndMouseEraser();
        }
        else if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.EndMouseEraser();
            _activeContinuousEraserSurface = null;
        }
        else
        {
            Workspace.EndMouseEraser();
        }

        _activeMouseGesture = MouseGestureKind.None;
    }

    private void ContinueRightButtonEraser(Point workspacePoint)
    {
        if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, _activeContinuousEraserSurface));
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else
        {
            Workspace.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void WorkspaceHost_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Right mouse is reserved for the temporary eraser gesture. Do not let
        // WPF open a context menu after the right-button release.
        e.Handled = true;
    }

    private static bool TryParseColor(object? tag, out Color color)
    {
        try
        {
            color = (Color)ColorConverter.ConvertFromString(Convert.ToString(tag) ?? "#111827")!;
            return true;
        }
        catch
        {
            color = Colors.Black;
            return false;
        }
    }

    private void SelectionColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && TryParseColor(button.Tag, out var color)) ApplySelectionColor(color);
    }

    private void SelectionThicknessButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && double.TryParse(Convert.ToString(button.Tag), out var thickness)) ApplySelectionThickness(thickness);
    }

    private void SelectionFillButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && TryParseColor(button.Tag, out var color)) ApplySelectionFill(color);
    }

    private void SelectionDeleteButton_Click(object sender, RoutedEventArgs e) => DeleteSelectionFromUi();

    private void SelectionColorMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && TryParseColor(item.Tag, out var color)) ApplySelectionColor(color);
    }

    private void SelectionThicknessMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && double.TryParse(Convert.ToString(item.Tag), out var thickness)) ApplySelectionThickness(thickness);
    }

    private void SelectionFillMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && TryParseColor(item.Tag, out var color)) ApplySelectionFill(color);
    }

    private void SelectionDeleteMenuItem_Click(object sender, RoutedEventArgs e) => DeleteSelectionFromUi();

    private void ThumbnailScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer)
        {
            return;
        }

        scrollViewer.ScrollToVerticalOffset(Math.Max(0, scrollViewer.VerticalOffset - e.Delta));
        e.Handled = true;
    }

    private void HandlePasteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument && ClipboardContainsImage())
        {
            editor.InsertImageFromClipboard();
            e.Handled = true;
        }
    }

    private void HandlePasteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument && ClipboardContainsImage())
        {
            e.CanExecute = true;
        }
        else
        {
            e.CanExecute = false;
        }

        e.Handled = true;
    }

    private static bool ClipboardContainsImage()
    {
        try
        {
            return System.Windows.Clipboard.ContainsImage();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Clipboard image probe failed", exception);
            return false;
        }
    }
}
