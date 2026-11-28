using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PixelForge.App.Services;
using PixelForge.App.Utils;
using PixelForge.App.ViewModels;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;
using PixelForge.Core.Services;

namespace PixelForge.App.Views;

public partial class MainWindow : Window
{
    private readonly Dictionary<Button, CanvasToolType> _toolButtons;
    private readonly List<MenuItem> _dynamicRecentItems = new();
    private MenuItem? _clearRecentItem;
    private MainViewModel? _subscribedMainVm;
    private bool _isSettingsDialogOpen;
    private bool _isClosingPromptActive;
    private bool _allowCloseImmediately;

    private MainViewModel ViewModel => (DataContext as MainViewModel)!;

    public MainWindow()
    {
        InitializeComponent();

        _toolButtons = new Dictionary<Button, CanvasToolType>
        {
            [ToolPencilButton] = CanvasToolType.Pencil,
            [ToolEraserButton] = CanvasToolType.Eraser,
            [ToolDitherButton] = CanvasToolType.DitherBrush,
            [ToolPatternBrushButton] = CanvasToolType.PatternBrush,
            [ToolShadeBrushButton] = CanvasToolType.ShadeBrush,
            [ToolSprayBrushButton] = CanvasToolType.SprayBrush,
            [ToolFillButton] = CanvasToolType.Fill,
            [ToolMagicWandButton] = CanvasToolType.MagicWand,
            [ToolGradientButton] = CanvasToolType.Gradient,
            [ToolEyedropperButton] = CanvasToolType.Eyedropper,
            [ToolLineButton] = CanvasToolType.Line,
            [ToolRectangleButton] = CanvasToolType.Rectangle,
            [ToolEllipseButton] = CanvasToolType.Ellipse,
            [ToolSelectionButton] = CanvasToolType.Selection,
            [ToolTransformButton] = CanvasToolType.Transform
        };

        Loaded += OnWindowLoaded;
        SizeChanged += OnMainWindowSizeChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        AddHandler(InputElement.KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);

        MenuNew.Click += OnNewProjectClick;
        QuickNewButton.Click += OnNewProjectClick;
        MenuResizeCanvas.Click += OnResizeCanvasClick;
        QuickResizeButton.Click += OnResizeCanvasClick;
        StatusDimensionsButton.Click += OnResizeCanvasClick;
        MenuExit.Click += OnExitClick;
        MenuAbout.Click += OnAboutClick;
        MenuHotkeys.Click += OnHotkeysClick;
        MenuSettingsFile.Click += OnSettingsClick;
        MenuSettingsEdit.Click += OnSettingsClick;

        MenuToggleTheme.Click += OnToggleThemeClick;
        QuickThemeButton.Click += OnToggleThemeClick;

        MenuLangRu.Click += OnLangRuClick;
        MenuLangEn.Click += OnLangEnClick;
        MenuRecentFiles.SubmenuOpened += OnRecentFilesSubmenuOpened;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnWindowDragOver);
        AddHandler(DragDrop.DropEvent, OnWindowDrop);

        foreach (var btn in _toolButtons.Keys)
        {
            btn.Click += OnToolButtonClick;
        }
    }

    private void SubscribeToViewModel(MainViewModel? vm)
    {
        if (_subscribedMainVm != null)
        {
            _subscribedMainVm.ToolViewModel.PropertyChanged -= OnToolViewModelPropertyChanged;
            _subscribedMainVm.ShowHotkeysRequested -= OnShowHotkeysRequested;
            _subscribedMainVm.ShowColorRampRequested -= OnShowColorRampRequested;
            _subscribedMainVm.ShowSettingsRequested -= OnShowSettingsRequested;
            if (_subscribedMainVm.FileCoordinator.ConfirmUnsavedChangesAsync == ShowUnsavedChangesDialogAsync)
            {
                _subscribedMainVm.FileCoordinator.ConfirmUnsavedChangesAsync = null;
            }
            if (_subscribedMainVm.FileCoordinator.ConfigureImageImportAsync == ShowImageImportDialogAsync)
            {
                _subscribedMainVm.FileCoordinator.ConfigureImageImportAsync = null;
            }
            if (_subscribedMainVm.FileCoordinator.ResolveOversizedLayerImportAsync == ShowOversizedLayerDialogAsync)
            {
                _subscribedMainVm.FileCoordinator.ResolveOversizedLayerImportAsync = null;
            }
            if (_subscribedMainVm.FileCoordinator.ConfirmRasterSaveAsync == ShowRasterSaveDialogAsync)
            {
                _subscribedMainVm.FileCoordinator.ConfirmRasterSaveAsync = null;
            }
            _subscribedMainVm = null;
        }

        if (vm != null)
        {
            _subscribedMainVm = vm;
            _subscribedMainVm.ToolViewModel.PropertyChanged += OnToolViewModelPropertyChanged;
            _subscribedMainVm.ShowHotkeysRequested += OnShowHotkeysRequested;
            _subscribedMainVm.ShowColorRampRequested += OnShowColorRampRequested;
            _subscribedMainVm.ShowSettingsRequested += OnShowSettingsRequested;
            _subscribedMainVm.FileCoordinator.ConfirmUnsavedChangesAsync = ShowUnsavedChangesDialogAsync;
            _subscribedMainVm.FileCoordinator.ConfigureImageImportAsync = ShowImageImportDialogAsync;
            _subscribedMainVm.FileCoordinator.ResolveOversizedLayerImportAsync = ShowOversizedLayerDialogAsync;
            _subscribedMainVm.FileCoordinator.ConfirmRasterSaveAsync = ShowRasterSaveDialogAsync;
            UpdateActiveToolHighlight();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowCloseImmediately && ViewModel?.IsDirty == true)
        {
            e.Cancel = true;
            if (!_isClosingPromptActive)
            {
                _ = HandleUnsavedCloseAsync();
            }
            return;
        }

        base.OnClosing(e);
    }

    private async Task HandleUnsavedCloseAsync()
    {
        _isClosingPromptActive = true;
        try
        {
            if (ViewModel == null || await ViewModel.ConfirmDiscardOrSaveAsync())
            {
                _allowCloseImmediately = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Closing prompt failed", ex);
        }
        finally
        {
            _isClosingPromptActive = false;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnWindowLoaded;
        SizeChanged -= OnMainWindowSizeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        RemoveHandler(InputElement.KeyDownEvent, OnWindowKeyDown);
        RemoveHandler(DragDrop.DragOverEvent, OnWindowDragOver);
        RemoveHandler(DragDrop.DropEvent, OnWindowDrop);

        MenuNew.Click -= OnNewProjectClick;
        QuickNewButton.Click -= OnNewProjectClick;
        MenuResizeCanvas.Click -= OnResizeCanvasClick;
        QuickResizeButton.Click -= OnResizeCanvasClick;
        StatusDimensionsButton.Click -= OnResizeCanvasClick;
        MenuExit.Click -= OnExitClick;
        MenuAbout.Click -= OnAboutClick;
        MenuHotkeys.Click -= OnHotkeysClick;
        MenuSettingsFile.Click -= OnSettingsClick;
        MenuSettingsEdit.Click -= OnSettingsClick;

        MenuToggleTheme.Click -= OnToggleThemeClick;
        QuickThemeButton.Click -= OnToggleThemeClick;

        MenuLangRu.Click -= OnLangRuClick;
        MenuLangEn.Click -= OnLangEnClick;
        MenuRecentFiles.SubmenuOpened -= OnRecentFilesSubmenuOpened;

        foreach (var btn in _toolButtons.Keys)
        {
            btn.Click -= OnToolButtonClick;
        }

        ClearDynamicRecentMenuItems();
        SubscribeToViewModel(null);

        base.OnClosed(e);
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();
    private void OnLangRuClick(object? sender, RoutedEventArgs e) => ViewModel?.SetLanguage(AppLanguage.Russian);
    private void OnLangEnClick(object? sender, RoutedEventArgs e) => ViewModel?.SetLanguage(AppLanguage.English);
    private void OnRecentFilesSubmenuOpened(object? sender, RoutedEventArgs e) => RebuildRecentMenu();
    private void OnShowHotkeysRequested(object? sender, EventArgs e) => OnHotkeysClick(this, new RoutedEventArgs());
    private void OnShowColorRampRequested(object? sender, EventArgs e) => OnColorRampClick(this, new RoutedEventArgs());
    private void OnShowSettingsRequested(object? sender, EventArgs e) => OnSettingsClick(this, new RoutedEventArgs());

    private void OnToolButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && _toolButtons.TryGetValue(btn, out var tool))
        {
            SelectTool(tool);
        }
    }

    private void OnWindowLoaded(object? sender, RoutedEventArgs e)
    {
        SubscribeToViewModel(ViewModel);
        MainCanvasControl.Focus();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        SubscribeToViewModel(ViewModel);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        UpdateActiveToolHighlight();
    }

    private void OnToolViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolViewModel.ActiveTool))
        {
            UpdateActiveToolHighlight();
        }
    }

    private void SelectTool(CanvasToolType tool)
    {
        ViewModel?.ToolViewModel.SelectTool(tool);
    }

    private void UpdateActiveToolHighlight()
    {
        if (ViewModel == null)
        {
            return;
        }

        var activeTool = ViewModel.ToolViewModel.ActiveTool;
        var accentBrush = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue);
        var mutedTextBrush = ResourceBrushHelper.GetBrush(this, "TextSecondaryBrush", Brushes.SlateGray);
        var activeBackground = ResourceBrushHelper.GetBrush(
            this,
            "AccentGlowBrush",
            new SolidColorBrush(Color.FromArgb(40, 0, 210, 255)));

        foreach (var (button, toolType) in _toolButtons)
        {
            SetToolButtonVisuals(button, activeTool == toolType, accentBrush, activeBackground, mutedTextBrush);
        }

        if (ActiveToolIcon != null)
        {
            string iconKey = ToolToIconGeometryConverter.GetIconResourceKey(activeTool);
            if (this.TryFindResource(iconKey, out var res) && res is Geometry geom)
            {
                ActiveToolIcon.Data = geom;
            }
            else if (Application.Current != null && Application.Current.TryFindResource(iconKey, out var appRes) && appRes is Geometry appGeom)
            {
                ActiveToolIcon.Data = appGeom;
            }
        }
    }

    private static void SetToolButtonVisuals(Button btn, bool isActive, IBrush accentBrush, IBrush activeBackground, IBrush mutedBrush)
    {
        btn.Classes.Set("active", isActive);

        if (btn.Content is PathIcon icon)
        {
            icon.Foreground = isActive ? accentBrush : mutedBrush;
        }

        if (isActive)
        {
            btn.BorderBrush = accentBrush;
            btn.BorderThickness = new Thickness(1.5);
            btn.Background = activeBackground;
        }
        else
        {
            btn.BorderBrush = Brushes.Transparent;
            btn.BorderThickness = new Thickness(1.5);
            btn.Background = Brushes.Transparent;
        }
    }

    private async Task<UnsavedChangesChoice> ShowUnsavedChangesDialogAsync()
    {
        var loc = ViewModel?.Loc ?? LocalizationService.Instance;
        var result = UnsavedChangesChoice.Cancel;

        var dialog = new Window
        {
            Title = loc["Dialog_UnsavedTitle"],
            Width = 430,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceBaseBrush", new SolidColorBrush(Color.Parse("#1A1D27")))
        };

        var saveBtn = new Button
        {
            Content = loc["Dialog_Save"],
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextOnAccentBrush", Brushes.White),
            FontWeight = FontWeight.SemiBold,
            IsDefault = true
        };
        AutomationProperties.SetName(saveBtn, loc["Dialog_Save"]);

        var dontSaveBtn = new Button
        {
            Content = loc["Dialog_DontSave"],
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceCardBrush", Brushes.DarkSlateGray),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1)
        };
        AutomationProperties.SetName(dontSaveBtn, loc["Dialog_DontSave"]);

        var cancelBtn = new Button
        {
            Content = loc["Dialog_Cancel"],
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Foreground = ResourceBrushHelper.GetBrush(this, "TextSecondaryBrush", Brushes.LightGray),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            IsCancel = true
        };
        AutomationProperties.SetName(cancelBtn, loc["Dialog_Cancel"]);

        saveBtn.Click += (_, _) => { result = UnsavedChangesChoice.Save; dialog.Close(); };
        dontSaveBtn.Click += (_, _) => { result = UnsavedChangesChoice.DontSave; dialog.Close(); };
        cancelBtn.Click += (_, _) => { result = UnsavedChangesChoice.Cancel; dialog.Close(); };

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = loc["Dialog_UnsavedMessage"],
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White)
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, dontSaveBtn, saveBtn }
                    }
                }
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private Task<ImageImportOptions?> ShowImageImportDialogAsync(ImageMetadata meta)
    {
        var dialog = new ImageImportDialog(meta);
        return dialog.ShowDialog<ImageImportOptions?>(this);
    }

    private async Task<LayerOversizeAction?> ShowOversizedLayerDialogAsync(int canvasW, int canvasH, int imgW, int imgH)
    {
        var loc = ViewModel?.Loc ?? LocalizationService.Instance;
        LayerOversizeAction? result = null;

        var dialog = new Window
        {
            Title = loc["Dlg_LayerOversizeTitle"],
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceBaseBrush", new SolidColorBrush(Color.Parse("#1A1D27")))
        };

        var expandBtn = new Button
        {
            Content = loc["Dlg_LayerOversizeExpand"],
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextOnAccentBrush", Brushes.White),
            FontWeight = FontWeight.SemiBold,
            IsDefault = true
        };
        AutomationProperties.SetName(expandBtn, loc["Dlg_LayerOversizeExpand"]);

        var fitBtn = new Button
        {
            Content = loc["Dlg_LayerOversizeFit"],
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceCardBrush", Brushes.DarkSlateGray),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1)
        };
        AutomationProperties.SetName(fitBtn, loc["Dlg_LayerOversizeFit"]);

        var keepBtn = new Button
        {
            Content = loc["Dlg_LayerOversizeKeep"],
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceCardBrush", Brushes.DarkSlateGray),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1)
        };
        AutomationProperties.SetName(keepBtn, loc["Dlg_LayerOversizeKeep"]);

        var cancelBtn = new Button
        {
            Content = loc["Dialog_Cancel"],
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Foreground = ResourceBrushHelper.GetBrush(this, "TextSecondaryBrush", Brushes.LightGray),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            IsCancel = true
        };
        AutomationProperties.SetName(cancelBtn, loc["Dialog_Cancel"]);

        expandBtn.Click += (_, _) => { result = LayerOversizeAction.ExpandCanvas; dialog.Close(); };
        fitBtn.Click += (_, _) => { result = LayerOversizeAction.FitToCanvas; dialog.Close(); };
        keepBtn.Click += (_, _) => { result = LayerOversizeAction.KeepOriginalBounds; dialog.Close(); };
        cancelBtn.Click += (_, _) => { result = null; dialog.Close(); };

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = loc.Format("Dlg_LayerOversizeMessage", imgW, imgH, canvasW, canvasH),
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White)
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, keepBtn, fitBtn, expandBtn }
                    }
                }
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private async Task<RasterSaveChoice> ShowRasterSaveDialogAsync(RasterSaveWarningReason reason, string fileName)
    {
        var loc = ViewModel?.Loc ?? LocalizationService.Instance;
        var result = RasterSaveChoice.Cancel;

        string messageKey = reason == RasterSaveWarningReason.MultiLayerOrAnimated
            ? "Dlg_RasterSaveMultiLayerMsg"
            : "Dlg_RasterSaveLossyMsg";

        var dialog = new Window
        {
            Title = loc["Dlg_RasterSaveTitle"],
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceBaseBrush", new SolidColorBrush(Color.Parse("#1A1D27")))
        };

        var savePxProjBtn = new Button
        {
            Content = loc["Dlg_RasterSaveAsPxProj"],
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextOnAccentBrush", Brushes.White),
            FontWeight = FontWeight.SemiBold,
            IsDefault = true
        };
        AutomationProperties.SetName(savePxProjBtn, loc["Dlg_RasterSaveAsPxProj"]);

        var flattenBtn = new Button
        {
            Content = loc["Dlg_RasterSaveFlatten"],
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6),
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceCardBrush", Brushes.DarkSlateGray),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1)
        };
        AutomationProperties.SetName(flattenBtn, loc["Dlg_RasterSaveFlatten"]);

        var cancelBtn = new Button
        {
            Content = loc["Dialog_Cancel"],
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Foreground = ResourceBrushHelper.GetBrush(this, "TextSecondaryBrush", Brushes.LightGray),
            BorderBrush = ResourceBrushHelper.GetBrush(this, "BorderSubtleBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
            IsCancel = true
        };
        AutomationProperties.SetName(cancelBtn, loc["Dialog_Cancel"]);

        savePxProjBtn.Click += (_, _) => { result = RasterSaveChoice.SaveAsPxProj; dialog.Close(); };
        flattenBtn.Click += (_, _) => { result = RasterSaveChoice.FlattenAndOverwrite; dialog.Close(); };
        cancelBtn.Click += (_, _) => { result = RasterSaveChoice.Cancel; dialog.Close(); };

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = loc.Format(messageKey, fileName),
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White)
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, flattenBtn, savePxProjBtn }
                    }
                }
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private async void OnNewProjectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel == null || ViewModel.IsBusy)
            {
                return;
            }

            if (!await ViewModel.ConfirmDiscardOrSaveAsync())
            {
                return;
            }

            var dialog = new NewCanvasDialog();
            var result = await dialog.ShowDialog<NewCanvasResult?>(this);
            if (result != null)
            {
                ViewModel.NewProject(result.Width, result.Height);
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to create new project", ex);
        }
    }

    private async void OnResizeCanvasClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel == null || ViewModel.IsBusy)
            {
                return;
            }

            var currentW = ViewModel.CanvasViewModel.CanvasWidth;
            var currentH = ViewModel.CanvasViewModel.CanvasHeight;
            var dialog = new ResizeCanvasDialog(currentW, currentH);
            var result = await dialog.ShowDialog<ResizeCanvasResult?>(this);
            if (result != null)
            {
                ViewModel.ResizeCanvas(result.Width, result.Height, result.Anchor, result.Mode);
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to resize canvas", ex);
        }
    }

    private void OnToggleThemeClick(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ThemeService.ToggleTheme();
        UpdateActiveToolHighlight();
    }

    private void ClearDynamicRecentMenuItems()
    {
        foreach (var item in _dynamicRecentItems)
        {
            item.Click -= OnRecentProjectItemClick;
        }
        _dynamicRecentItems.Clear();

        if (_clearRecentItem != null)
        {
            _clearRecentItem.Click -= OnClearRecentProjectsClick;
            _clearRecentItem = null;
        }

        MenuRecentFiles.Items.Clear();
    }

    private void RebuildRecentMenu()
    {
        if (ViewModel == null)
        {
            return;
        }

        ClearDynamicRecentMenuItems();

        if (ViewModel.RecentProjects.Count == 0)
        {
            var emptyItem = new MenuItem
            {
                Header = ViewModel.Loc["Menu_NoRecentFiles"],
                IsEnabled = false
            };
            MenuRecentFiles.Items.Add(emptyItem);
            return;
        }

        foreach (var path in ViewModel.RecentProjects)
        {
            var item = new MenuItem
            {
                Header = Path.GetFileName(path),
                Tag = path
            };
            ToolTip.SetTip(item, path);
            item.Click += OnRecentProjectItemClick;
            _dynamicRecentItems.Add(item);
            MenuRecentFiles.Items.Add(item);
        }

        MenuRecentFiles.Items.Add(new Separator());
        _clearRecentItem = new MenuItem
        {
            Header = ViewModel.Loc["Menu_ClearRecentFiles"]
        };
        _clearRecentItem.Click += OnClearRecentProjectsClick;
        MenuRecentFiles.Items.Add(_clearRecentItem);
    }

    private async void OnRecentProjectItemClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is MenuItem item && item.Tag is string path && ViewModel != null)
            {
                await ViewModel.OpenRecentProjectAsync(path);
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to open recent project", ex);
        }
    }

    private void OnClearRecentProjectsClick(object? sender, RoutedEventArgs e)
    {
        ViewModel?.ClearRecentProjects();
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnWindowDrop(object? sender, DragEventArgs e)
    {
        try
        {
            if (!e.Data.Contains(DataFormats.Files) || ViewModel == null || ViewModel.IsBusy)
            {
                return;
            }

            var files = e.Data.GetFiles();
            if (files == null)
            {
                return;
            }

            foreach (var file in files)
            {
                var path = file.Path?.LocalPath ?? file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".pxproj")
                {
                    await ViewModel.OpenProjectFromFileAsync(path);
                    break;
                }
                else if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
                {
                    ViewModel.CanvasViewModel.ReferenceOverlay.LoadFromFile(path);
                    ViewModel.StatusMessage = ViewModel.Loc.Format("Msg_ReferenceLoaded", Path.GetFileName(path));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Drag and drop failed", ex);
        }
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await ShowAboutDialogAsync();
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to open About dialog", ex);
        }
    }

    private Task ShowAboutDialogAsync()
    {
        var version = PixelForge.Core.AppVersionInfo.CurrentVersion;
        var loc = ViewModel?.Loc ?? LocalizationService.Instance;

        Window? aboutWindow = null;
        var closeButton = new Button
        {
            Content = loc["Dlg_HotkeysClose"],
            Padding = new Thickness(18, 7),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue),
            Foreground = ResourceBrushHelper.GetBrush(this, "TextOnAccentBrush", Brushes.White),
            FontWeight = FontWeight.SemiBold,
            IsDefault = true,
            IsCancel = true
        };
        AutomationProperties.SetName(closeButton, loc["Dlg_HotkeysClose"]);
        closeButton.Click += (_, _) => aboutWindow?.Close();

        aboutWindow = new Window
        {
            Title = string.Format(loc["Dlg_AboutTitle"], version),
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = ResourceBrushHelper.GetBrush(this, "SurfaceBaseBrush", new SolidColorBrush(Color.Parse("#1A1D27"))),
            Content = new Border
            {
                Padding = new Thickness(24),
                Child = new StackPanel
                {
                    Spacing = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "PixelForge",
                            FontSize = 26,
                            FontWeight = FontWeight.Bold,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Foreground = ResourceBrushHelper.GetBrush(this, "TextPrimaryBrush", Brushes.White)
                        },
                        new TextBlock
                        {
                            Text = $"v{version}",
                            FontSize = 14,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = ResourceBrushHelper.GetBrush(this, "AccentPrimaryBrush", Brushes.DodgerBlue),
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = loc["Dlg_AboutDescription"],
                            FontSize = 12,
                            Foreground = ResourceBrushHelper.GetBrush(this, "TextSecondaryBrush", Brushes.LightGray),
                            TextWrapping = TextWrapping.Wrap,
                            TextAlignment = TextAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = loc["Dlg_AboutCopyright"],
                            FontSize = 11,
                            Foreground = ResourceBrushHelper.GetBrush(this, "TextMutedBrush", Brushes.Gray),
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        closeButton
                    }
                }
            }
        };

        return aboutWindow.ShowDialog(this);
    }

    private async void OnHotkeysClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new HotkeysDialog();
            await dialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to open Hotkeys dialog", ex);
        }
    }

    private async void OnColorRampClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel == null)
            {
                return;
            }

            var dialog = new ColorRampDialog(ViewModel.PaletteViewModel, ViewModel.ToolViewModel);
            await dialog.ShowDialog(this);
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to open Color Ramp dialog", ex);
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await OpenSettingsDialogAsync();
        }
        catch (Exception ex)
        {
            HandleUiException("Failed to open Settings dialog", ex);
        }
    }

    private async Task OpenSettingsDialogAsync()
    {
        if (ViewModel == null || _isSettingsDialogOpen)
        {
            return;
        }

        _isSettingsDialogOpen = true;
        try
        {
            var vm = new SettingsViewModel(ViewModel.AppSettingsService);
            var dialog = new SettingsWindow
            {
                DataContext = vm
            };

            EventHandler? appliedHandler = null;
            appliedHandler = (_, _) => ViewModel.ApplySettings(vm.CreateSnapshot());
            vm.SettingsApplied += appliedHandler;

            try
            {
                await dialog.ShowDialog(this);
            }
            finally
            {
                vm.SettingsApplied -= appliedHandler;
            }
        }
        finally
        {
            _isSettingsDialogOpen = false;
        }
    }

    private static bool MatchesKey(KeyEventArgs e, Key key, PhysicalKey physicalKey, char? ruChar = null)
    {
        if (e.Key == key || e.PhysicalKey == physicalKey)
        {
            return true;
        }

        if (ruChar.HasValue && !string.IsNullOrEmpty(e.KeySymbol))
        {
            if (char.ToLowerInvariant(e.KeySymbol[0]) == ruChar.Value)
            {
                return true;
            }
        }

        return false;
    }

    private void OnMainWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (MouseHintsBadge != null)
        {
            MouseHintsBadge.IsVisible = e.NewSize.Width >= 1200;
        }
    }

    private void OnLayerNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control c && c.DataContext is LayerItemViewModel layerItem)
        {
            layerItem.IsRenaming = true;
            e.Handled = true;

            if (c.Parent is Panel panel)
            {
                foreach (var child in panel.Children)
                {
                    if (child is TextBox tb)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            tb.Focus();
                            tb.SelectAll();
                        }, DispatcherPriority.Input);
                        break;
                    }
                }
            }
        }
    }

    private void OnLayerNameTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb && tb.DataContext is LayerItemViewModel layerItem)
        {
            layerItem.IsRenaming = false;
        }
    }

    private void OnLayerNameTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            if (sender is TextBox tb && tb.DataContext is LayerItemViewModel layerItem)
            {
                layerItem.IsRenaming = false;
                e.Handled = true;
            }
        }
    }

    private void HandleUiException(string context, Exception ex)
    {
        AppLogger.LogError("MainWindow", context, ex);
        if (ViewModel != null)
        {
            ViewModel.StatusMessage = ViewModel.Loc.Format("Error_OperationFailed", ex.Message);
        }
    }

    private static bool IsTextInputFocused(IInputElement? focused)
    {
        if (focused is not Visual v)
        {
            return false;
        }

        var current = v;
        while (current != null)
        {
            if (current is TextBox or AutoCompleteBox or NumericUpDown)
            {
                return true;
            }
            current = current.GetVisualParent();
        }

        return false;
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        try
        {
            if (IsTextInputFocused(FocusManager?.GetFocusedElement()))
            {
                return;
            }

            if (ViewModel == null || ViewModel.IsBusy)
            {
                return;
            }

            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

            // Escape: Cancel active transform session, or deselect active selection
            if (!ctrl && !alt && !shift && (e.Key == Key.Escape || e.PhysicalKey == PhysicalKey.Escape))
            {
                if (ViewModel.ToolViewModel.ActiveTool == CanvasToolType.Transform &&
                    ViewModel.ToolViewModel.TransformTool.ActiveSession != null &&
                    ViewModel.ToolViewModel.ToolContext != null)
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.TransformTool.Cancel(ViewModel.ToolViewModel.ToolContext);
                    MainCanvasControl?.InvalidateVisual();
                    return;
                }

                if (ViewModel.CanvasViewModel.HasActiveSelection)
                {
                    e.Handled = true;
                    ViewModel.Deselect();
                    return;
                }
            }

            // Enter: Commit active transform session
            if (!ctrl && !alt && !shift && (e.Key == Key.Enter || e.PhysicalKey == PhysicalKey.Enter))
            {
                if (ViewModel.ToolViewModel.ActiveTool == CanvasToolType.Transform &&
                    ViewModel.ToolViewModel.TransformTool.ActiveSession != null &&
                    ViewModel.ToolViewModel.ToolContext != null)
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.TransformTool.Commit(ViewModel.ToolViewModel.ToolContext);
                    MainCanvasControl?.InvalidateVisual();
                    return;
                }
            }

            // F1: Hotkeys cheat sheet dialog
            if (!ctrl && !alt && !shift && (e.Key == Key.F1 || e.PhysicalKey == PhysicalKey.F1))
            {
                e.Handled = true;
                OnHotkeysClick(this, new RoutedEventArgs());
                return;
            }

            // F4: Toggle Timeline collapse (replaces Tab to preserve focus navigation)
            if (!ctrl && !alt && !shift && (e.Key == Key.F4 || e.PhysicalKey == PhysicalKey.F4))
            {
                e.Handled = true;
                ViewModel.TimelineViewModel.ToggleCollapseCommand.Execute(null);
                return;
            }

            // F10: Seamless Tiled Mode toggle
            if (!ctrl && !alt && !shift && (e.Key == Key.F10 || e.PhysicalKey == PhysicalKey.F10))
            {
                e.Handled = true;
                ViewModel.ToggleTiledMode();
                return;
            }

            // Shift + P: Toggle Pixel Perfect
            if (!ctrl && !alt && shift && MatchesKey(e, Key.P, PhysicalKey.P, 'з'))
            {
                e.Handled = true;
                ViewModel.ToolViewModel.TogglePixelPerfect();
                return;
            }

            // Shift + X: Toggle Symmetry X
            if (!ctrl && !alt && shift && MatchesKey(e, Key.X, PhysicalKey.X, 'ч'))
            {
                e.Handled = true;
                ViewModel.CanvasViewModel.ToggleSymmetryX();
                return;
            }

            // Shift + Y: Toggle Symmetry Y
            if (!ctrl && !alt && shift && MatchesKey(e, Key.Y, PhysicalKey.Y, 'н'))
            {
                e.Handled = true;
                ViewModel.CanvasViewModel.ToggleSymmetryY();
                return;
            }

            // Shift + L: Toggle Active Layer Visibility
            if (!ctrl && !alt && shift && MatchesKey(e, Key.L, PhysicalKey.L, 'д'))
            {
                e.Handled = true;
                ViewModel.LayerViewModel.ToggleVisibility(null);
                return;
            }

            // Alt + G: Cycle Tile Grid size
            if (alt && !ctrl && !shift && MatchesKey(e, Key.G, PhysicalKey.G, 'п'))
            {
                e.Handled = true;
                ViewModel.CanvasViewModel.CycleTileGridSize();
                return;
            }

            // Alt + , / Alt + . : Timeline frame step without colliding with ,/. palette cycling
            if (alt && !ctrl && !shift)
            {
                if (MatchesKey(e, Key.OemComma, PhysicalKey.Comma, 'б') || e.KeySymbol == ",")
                {
                    e.Handled = true;
                    ViewModel.TimelineViewModel.StepBackward();
                    return;
                }

                if (MatchesKey(e, Key.OemPeriod, PhysicalKey.Period, 'ю') || e.KeySymbol == ".")
                {
                    e.Handled = true;
                    ViewModel.TimelineViewModel.StepForward();
                    return;
                }
            }

            // Do not intercept Space key so canvas panning can handle it cleanly
            if (!ctrl && !alt && !shift && (e.Key == Key.Space || e.PhysicalKey == PhysicalKey.Space))
            {
                return;
            }

            // Ctrl + Alt combinations (Canvas Resize, Import Image as Layer)
            if (ctrl && alt)
            {
                if (MatchesKey(e, Key.C, PhysicalKey.C, 'с') || MatchesKey(e, Key.R, PhysicalKey.R, 'к'))
                {
                    e.Handled = true;
                    OnResizeCanvasClick(this, new RoutedEventArgs());
                    return;
                }

                if (MatchesKey(e, Key.O, PhysicalKey.O, 'щ'))
                {
                    e.Handled = true;
                    await ViewModel.ImportImageAsLayerAsync();
                    return;
                }
            }

            // Ctrl + Shift + N: New Layer
            if (ctrl && shift && MatchesKey(e, Key.N, PhysicalKey.N, 'т'))
            {
                e.Handled = true;
                ViewModel.LayerViewModel.AddLayer();
                return;
            }

            if (ctrl)
            {
                if (MatchesKey(e, Key.N, PhysicalKey.N, 'т'))
                {
                    e.Handled = true;
                    OnNewProjectClick(this, new RoutedEventArgs());
                }
                else if (MatchesKey(e, Key.O, PhysicalKey.O, 'щ'))
                {
                    e.Handled = true;
                    if (shift)
                    {
                        await ViewModel.OpenImageAsync();
                    }
                    else
                    {
                        await ViewModel.OpenProjectAsync();
                    }
                }
                else if (MatchesKey(e, Key.S, PhysicalKey.S, 'ы'))
                {
                    e.Handled = true;
                    if (shift)
                    {
                        await ViewModel.SaveProjectAsAsync();
                    }
                    else
                    {
                        await ViewModel.SaveProjectAsync();
                    }
                }
                else if (MatchesKey(e, Key.Z, PhysicalKey.Z, 'я'))
                {
                    e.Handled = true;
                    if (shift)
                    {
                        ViewModel.HistoryViewModel.Redo();
                    }
                    else
                    {
                        ViewModel.HistoryViewModel.Undo();
                    }
                    MainCanvasControl?.MarkCompositeDirty();
                }
                else if (MatchesKey(e, Key.Y, PhysicalKey.Y, 'н'))
                {
                    e.Handled = true;
                    ViewModel.HistoryViewModel.Redo();
                    MainCanvasControl?.MarkCompositeDirty();
                }
                else if (MatchesKey(e, Key.C, PhysicalKey.C, 'с'))
                {
                    e.Handled = true;
                    await ViewModel.CopyAsync();
                }
                else if (MatchesKey(e, Key.X, PhysicalKey.X, 'ч'))
                {
                    e.Handled = true;
                    await ViewModel.CutAsync();
                }
                else if (MatchesKey(e, Key.V, PhysicalKey.V, 'м'))
                {
                    e.Handled = true;
                    await ViewModel.PasteAsync();
                }
                else if (MatchesKey(e, Key.E, PhysicalKey.E, 'у'))
                {
                    e.Handled = true;
                    if (ViewModel.LayerViewModel.CanMergeDown)
                    {
                        ViewModel.LayerViewModel.MergeDown();
                    }
                }
                else if (MatchesKey(e, Key.J, PhysicalKey.J, 'о'))
                {
                    e.Handled = true;
                    ViewModel.LayerViewModel.DuplicateLayer();
                }
                else if (MatchesKey(e, Key.A, PhysicalKey.A, 'ф'))
                {
                    e.Handled = true;
                    ViewModel.SelectAll();
                }
                else if (MatchesKey(e, Key.D, PhysicalKey.D, 'в'))
                {
                    e.Handled = true;
                    ViewModel.Deselect();
                }
                else if (MatchesKey(e, Key.T, PhysicalKey.T, 'е'))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SelectTool(CanvasToolType.Transform);
                    if (ViewModel.ToolViewModel.ToolContext != null)
                    {
                        ViewModel.ToolViewModel.TransformTool.InitializeSession(ViewModel.ToolViewModel.ToolContext);
                        MainCanvasControl?.InvalidateVisual();
                    }
                }
                else if (MatchesKey(e, Key.OemComma, PhysicalKey.Comma, 'б') || e.Key == Key.OemComma || e.KeySymbol == ",")
                {
                    e.Handled = true;
                    await OpenSettingsDialogAsync();
                }
                else if (MatchesKey(e, Key.G, PhysicalKey.G, 'п'))
                {
                    e.Handled = true;
                    if (shift)
                    {
                        ViewModel.CanvasViewModel.ToggleTileGrid();
                    }
                    else
                    {
                        ViewModel.CanvasViewModel.ToggleGrid();
                    }
                }
                else if (MatchesKey(e, Key.D1, PhysicalKey.Digit1, '1') || e.Key == Key.NumPad1 || e.PhysicalKey == PhysicalKey.NumPad1)
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.Zoom = 1.0f;
                    ViewModel.StatusMessage = ViewModel.Loc.Format("Msg_ZoomSet", 100);
                }
                else if (MatchesKey(e, Key.D2, PhysicalKey.Digit2, '2') || e.Key == Key.NumPad2 || e.PhysicalKey == PhysicalKey.NumPad2)
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.Zoom = 2.0f;
                    ViewModel.StatusMessage = ViewModel.Loc.Format("Msg_ZoomSet", 200);
                }
                else if (MatchesKey(e, Key.D3, PhysicalKey.Digit3, '3') || e.Key == Key.NumPad3 || e.PhysicalKey == PhysicalKey.NumPad3)
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.Zoom = 4.0f;
                    ViewModel.StatusMessage = ViewModel.Loc.Format("Msg_ZoomSet", 400);
                }
                else if (MatchesKey(e, Key.D4, PhysicalKey.Digit4, '4') || e.Key == Key.NumPad4 || e.PhysicalKey == PhysicalKey.NumPad4)
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.Zoom = 8.0f;
                    ViewModel.StatusMessage = ViewModel.Loc.Format("Msg_ZoomSet", 800);
                }
                else if (MatchesKey(e, Key.OemPlus, PhysicalKey.Equal) || e.Key == Key.Add || e.PhysicalKey == PhysicalKey.NumPadAdd || e.KeySymbol == "+")
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.ZoomIn();
                }
                else if (MatchesKey(e, Key.OemMinus, PhysicalKey.Minus) || e.Key == Key.Subtract || e.PhysicalKey == PhysicalKey.NumPadSubtract || e.KeySymbol == "-")
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.ZoomOut();
                }
                else if (MatchesKey(e, Key.D0, PhysicalKey.Digit0) || e.Key == Key.NumPad0 || e.PhysicalKey == PhysicalKey.NumPad0)
                {
                    e.Handled = true;
                    ViewModel.CanvasViewModel.ResetZoom();
                }
            }
            else if (!alt)
            {
                if (MatchesKey(e, Key.B, PhysicalKey.B, 'и'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Pencil);
                }
                else if (MatchesKey(e, Key.E, PhysicalKey.E, 'у'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Eraser);
                }
                else if (MatchesKey(e, Key.D, PhysicalKey.D, 'в'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.DitherBrush);
                }
                else if (MatchesKey(e, Key.P, PhysicalKey.P, 'з'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.PatternBrush);
                }
                else if (MatchesKey(e, Key.F, PhysicalKey.F, 'а') || MatchesKey(e, Key.G, PhysicalKey.G, 'п'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Fill);
                }
                else if (MatchesKey(e, Key.W, PhysicalKey.W, 'ц'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.MagicWand);
                }
                else if (MatchesKey(e, Key.T, PhysicalKey.T, 'е'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Gradient);
                }
                else if (MatchesKey(e, Key.I, PhysicalKey.I, 'ш'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Eyedropper);
                }
                else if (MatchesKey(e, Key.L, PhysicalKey.L, 'д'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Line);
                }
                else if (MatchesKey(e, Key.R, PhysicalKey.R, 'к') || MatchesKey(e, Key.U, PhysicalKey.U, 'г'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Rectangle);
                }
                else if (MatchesKey(e, Key.C, PhysicalKey.C, 'с'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Ellipse);
                }
                else if (MatchesKey(e, Key.S, PhysicalKey.S, 'ы') || MatchesKey(e, Key.M, PhysicalKey.M, 'ь'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.Selection);
                }
                else if (MatchesKey(e, Key.X, PhysicalKey.X, 'ч'))
                {
                    e.Handled = true;
                    ViewModel.PaletteViewModel.SwapColors();
                }
                else if (MatchesKey(e, Key.H, PhysicalKey.H, 'р'))
                {
                    e.Handled = true;
                    if (shift)
                    {
                        if (ViewModel.ToolViewModel.TransformTool.ActiveSession == null && !ViewModel.TimelineViewModel.IsPlaying)
                        {
                            ViewModel.FlipActiveLayerHorizontal();
                        }
                    }
                    else
                    {
                        SelectTool(CanvasToolType.ShadeBrush);
                    }
                }
                else if (MatchesKey(e, Key.A, PhysicalKey.A, 'ф'))
                {
                    e.Handled = true;
                    SelectTool(CanvasToolType.SprayBrush);
                }
                else if (MatchesKey(e, Key.V, PhysicalKey.V, 'м'))
                {
                    // Guard vertical flip against active transform sessions or playback
                    if (ViewModel.ToolViewModel.TransformTool.ActiveSession == null && !ViewModel.TimelineViewModel.IsPlaying)
                    {
                        e.Handled = true;
                        ViewModel.FlipActiveLayerVertical();
                    }
                }
                else if (MatchesKey(e, Key.OemOpenBrackets, PhysicalKey.BracketLeft, 'х'))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.DecreaseBrushSize();
                }
                else if (MatchesKey(e, Key.OemCloseBrackets, PhysicalKey.BracketRight, 'ъ'))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.IncreaseBrushSize();
                }
                else if (!shift && (MatchesKey(e, Key.OemComma, PhysicalKey.Comma, 'б') || e.KeySymbol == ","))
                {
                    e.Handled = true;
                    ViewModel.PaletteViewModel.SelectPreviousColor();
                }
                else if (!shift && (MatchesKey(e, Key.OemPeriod, PhysicalKey.Period, 'ю') || e.KeySymbol == "."))
                {
                    e.Handled = true;
                    ViewModel.PaletteViewModel.SelectNextColor();
                }
                else if (!shift && (MatchesKey(e, Key.D1, PhysicalKey.Digit1, '1') || e.Key == Key.NumPad1))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(1);
                }
                else if (!shift && (MatchesKey(e, Key.D2, PhysicalKey.Digit2, '2') || e.Key == Key.NumPad2))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(2);
                }
                else if (!shift && (MatchesKey(e, Key.D3, PhysicalKey.Digit3, '3') || e.Key == Key.NumPad3))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(3);
                }
                else if (!shift && (MatchesKey(e, Key.D4, PhysicalKey.Digit4, '4') || e.Key == Key.NumPad4))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(4);
                }
                else if (!shift && (MatchesKey(e, Key.D5, PhysicalKey.Digit5, '5') || e.Key == Key.NumPad5))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(5);
                }
                else if (!shift && (MatchesKey(e, Key.D8, PhysicalKey.Digit8, '8') || e.Key == Key.NumPad8))
                {
                    e.Handled = true;
                    ViewModel.ToolViewModel.SetBrushSize(8);
                }
                else if (e.Key == Key.Delete || e.PhysicalKey == PhysicalKey.Delete || e.Key == Key.Back || e.PhysicalKey == PhysicalKey.Backspace)
                {
                    e.Handled = true;
                    ViewModel.DeleteSelectionOrClearLayer();
                }
            }
        }
        catch (Exception ex)
        {
            HandleUiException("Keyboard shortcut failed", ex);
        }
    }
}

/// <summary>
/// Value converter mapping <see cref="CanvasToolType"/> to the corresponding vector icon geometry.
/// </summary>
public class ToolToIconGeometryConverter : Avalonia.Data.Converters.IValueConverter
{
    /// <summary>
    /// Gets the singleton instance of <see cref="ToolToIconGeometryConverter"/>.
    /// </summary>
    public static readonly ToolToIconGeometryConverter Instance = new();

    /// <summary>
    /// Converts a <see cref="CanvasToolType"/> into a Skia / Avalonia <see cref="Geometry"/>.
    /// </summary>
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        if (value is CanvasToolType toolType)
        {
            string key = GetIconResourceKey(toolType);
            if (Application.Current != null && Application.Current.TryFindResource(key, out var res) && res is Geometry geom)
            {
                return geom;
            }
        }
        return null;
    }

    /// <summary>
    /// Gets the resource key of the vector icon for the specified tool type.
    /// </summary>
    public static string GetIconResourceKey(CanvasToolType tool) => tool switch
    {
        CanvasToolType.Pencil => "IconPencil",
        CanvasToolType.Eraser => "IconEraser",
        CanvasToolType.DitherBrush => "IconDither",
        CanvasToolType.PatternBrush => "IconPatternBrush",
        CanvasToolType.ShadeBrush => "IconShadeBrush",
        CanvasToolType.SprayBrush => "IconSprayBrush",
        CanvasToolType.Fill => "IconFill",
        CanvasToolType.MagicWand => "IconMagicWand",
        CanvasToolType.Gradient => "IconGradient",
        CanvasToolType.Eyedropper => "IconEyedropper",
        CanvasToolType.Line => "IconLine",
        CanvasToolType.Rectangle => "IconRectangle",
        CanvasToolType.Ellipse => "IconEllipse",
        CanvasToolType.Selection => "IconSelection",
        CanvasToolType.Transform => "IconTransform",
        _ => "IconPencil"
    };

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
