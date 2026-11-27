using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PixelForge.Core.History;
using PixelForge.Core.Models;

namespace PixelForge.App.ViewModels;

/// <summary>
/// Undoable command that updates a property on a <see cref="Layer"/>.
/// </summary>
public sealed class LayerPropertyCommand<T> : IUndoableCommand
{
    private readonly Layer _layer;
    private readonly Action<Layer, T> _setter;
    private readonly T _oldValue;
    private readonly T _newValue;

    /// <inheritdoc />
    public string Description { get; }

    public LayerPropertyCommand(
        Layer layer,
        Action<Layer, T> setter,
        T oldValue,
        T newValue,
        string description)
    {
        _layer = layer ?? throw new ArgumentNullException(nameof(layer));
        _setter = setter ?? throw new ArgumentNullException(nameof(setter));
        _oldValue = oldValue;
        _newValue = newValue;
        Description = description ?? string.Empty;
    }

    /// <inheritdoc />
    public void Execute() => _setter(_layer, _newValue);

    /// <inheritdoc />
    public void Undo() => _setter(_layer, _oldValue);
}

/// <summary>
/// UI-layer wrapper around <see cref="Layer"/> holding transient presentation state such as inline renaming.
/// </summary>
public sealed partial class LayerItemViewModel : ObservableObject, IDisposable
{
    private bool _disposed;

    [ObservableProperty]
    private bool _isRenaming;

    /// <summary>
    /// Gets the underlying domain layer model.
    /// </summary>
    public Layer Model { get; }

    /// <summary>
    /// Gets the unique layer identifier.
    /// </summary>
    public Guid Id => Model.Id;

    /// <summary>
    /// Gets or sets the layer display name.
    /// </summary>
    public string Name
    {
        get => Model.Name;
        set
        {
            if (!string.Equals(Model.Name, value, StringComparison.Ordinal))
            {
                Model.Name = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the layer is visible.
    /// </summary>
    public bool IsVisible
    {
        get => Model.IsVisible;
        set
        {
            if (Model.IsVisible != value)
            {
                Model.IsVisible = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets the layer opacity in [0, 1].
    /// </summary>
    public float Opacity
    {
        get => Model.Opacity;
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            if (MathF.Abs(Model.Opacity - clamped) > 0.0001f)
            {
                Model.Opacity = clamped;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets whether alpha transparency locking is enabled on the layer.
    /// </summary>
    public bool IsAlphaLocked
    {
        get => Model.IsAlphaLocked;
        set
        {
            if (Model.IsAlphaLocked != value)
            {
                Model.IsAlphaLocked = value;
                OnPropertyChanged();
            }
        }
    }

    public LayerItemViewModel(Layer model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Model.PropertyChanged += OnModelPropertyChanged;
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName is nameof(Layer.Name) or nameof(Layer.IsVisible) or nameof(Layer.Opacity) or nameof(Layer.IsAlphaLocked))
        {
            OnPropertyChanged(e.PropertyName);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Model.PropertyChanged -= OnModelPropertyChanged;
    }
}

/// <summary>
/// ViewModel managing the canvas layers stack, active layer selection, and layer operations.
/// </summary>
public partial class LayerViewModel : ViewModelBase
{
    private readonly UndoRedoService _undoRedoService;
    private readonly Dictionary<Layer, LayerItemViewModel> _itemMap = new();
    private PixelCanvas _canvas;
    private Layer? _subscribedActiveLayer;
    private Layer? _opacityEditLayer;
    private float _opacityEditStartValue;
    private bool _isSyncingActiveItem;
    private bool _disposed;

    public PixelCanvas Canvas
    {
        get => _canvas;
        private set
        {
            if (SetProperty(ref _canvas, value))
            {
                OnPropertyChanged(nameof(Layers));
                OnPropertyChanged(nameof(ActiveLayer));
                UpdateCommandStates();
            }
        }
    }

    public ObservableCollection<Layer> Layers => _canvas.Layers;

    /// <summary>
    /// Gets the UI item wrappers synchronized with <see cref="Layers"/>.
    /// </summary>
    public ObservableCollection<LayerItemViewModel> LayerItems { get; } = new();

    /// <summary>
    /// Gets whether the canvas currently has no layers.
    /// </summary>
    public bool HasNoLayers => _canvas.Layers.Count == 0;

    public Layer? ActiveLayer
    {
        get => _canvas.ActiveLayer;
        set
        {
            if (_canvas.ActiveLayer != value)
            {
                _canvas.ActiveLayer = value;
                OnPropertyChanged();
                SyncActiveLayerItem();
                UpdateActiveLayerSubscription();
                UpdateCommandStates();
            }
        }
    }

    /// <summary>
    /// Gets or sets the selected <see cref="LayerItemViewModel"/> synchronized with <see cref="ActiveLayer"/>.
    /// </summary>
    public LayerItemViewModel? ActiveLayerItem
    {
        get => ActiveLayer != null && _itemMap.TryGetValue(ActiveLayer, out var item) ? item : null;
        set
        {
            if (_isSyncingActiveItem)
            {
                return;
            }

            var targetLayer = value?.Model;
            if (!ReferenceEquals(ActiveLayer, targetLayer))
            {
                ActiveLayer = targetLayer;
            }
        }
    }

    public bool IsActiveLayerAlphaLocked => ActiveLayer?.IsAlphaLocked == true;

    /// <summary>
    /// Gets or sets the active layer opacity in [0, 1], recording undoable commands for discrete edits.
    /// </summary>
    public float ActiveLayerOpacity
    {
        get => ActiveLayer?.Opacity ?? 1f;
        set => SetLayerOpacity(ActiveLayer, value);
    }

    /// <summary>
    /// Occurs when a layer operation requests a user feedback status message to be displayed.
    /// </summary>
    public event EventHandler<string>? StatusRequested;

    public bool CanRemoveLayer => _canvas.Layers.Count > 1;

    public bool CanMergeDown
    {
        get
        {
            if (ActiveLayer == null)
            {
                return false;
            }

            int index = _canvas.Layers.IndexOf(ActiveLayer);
            return index > 0;
        }
    }

    public bool CanMoveUp
    {
        get
        {
            if (ActiveLayer == null) return false;
            int index = _canvas.Layers.IndexOf(ActiveLayer);
            return index >= 0 && index < _canvas.Layers.Count - 1;
        }
    }

    public bool CanMoveDown
    {
        get
        {
            if (ActiveLayer == null) return false;
            int index = _canvas.Layers.IndexOf(ActiveLayer);
            return index > 0;
        }
    }

    public LayerViewModel(PixelCanvas canvas, UndoRedoService undoRedoService)
    {
        _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));
        _undoRedoService = undoRedoService ?? throw new ArgumentNullException(nameof(undoRedoService));

        _canvas.PropertyChanged += OnCanvasPropertyChanged;
        _canvas.Layers.CollectionChanged += OnCanvasLayersCollectionChanged;

        SyncLayerItems();
        UpdateActiveLayerSubscription();
    }

    public void SetCanvas(PixelCanvas newCanvas)
    {
        ArgumentNullException.ThrowIfNull(newCanvas);
        CommitOpacityEdit();

        if (_canvas != null)
        {
            _canvas.PropertyChanged -= OnCanvasPropertyChanged;
            _canvas.Layers.CollectionChanged -= OnCanvasLayersCollectionChanged;
        }

        _canvas = newCanvas;
        _canvas.PropertyChanged += OnCanvasPropertyChanged;
        _canvas.Layers.CollectionChanged += OnCanvasLayersCollectionChanged;

        SyncLayerItems();
        OnPropertyChanged(nameof(Canvas));
        OnPropertyChanged(nameof(Layers));
        OnPropertyChanged(nameof(ActiveLayer));
        UpdateActiveLayerSubscription();
        UpdateCommandStates();
    }

    private void OnCanvasLayersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncLayerItems();
        OnPropertyChanged(nameof(Layers));
        UpdateCommandStates();
    }

    private void SyncLayerItems()
    {
        var currentLayers = new HashSet<Layer>(_canvas.Layers);
        for (int i = LayerItems.Count - 1; i >= 0; i--)
        {
            var existing = LayerItems[i];
            if (!currentLayers.Contains(existing.Model))
            {
                LayerItems.RemoveAt(i);
                _itemMap.Remove(existing.Model);
                existing.Dispose();
            }
        }

        for (int i = 0; i < _canvas.Layers.Count; i++)
        {
            var layer = _canvas.Layers[i];
            if (!_itemMap.TryGetValue(layer, out var item))
            {
                item = new LayerItemViewModel(layer);
                _itemMap[layer] = item;
            }

            if (i < LayerItems.Count)
            {
                if (!ReferenceEquals(LayerItems[i], item))
                {
                    int existingIdx = LayerItems.IndexOf(item);
                    if (existingIdx >= 0)
                    {
                        LayerItems.Move(existingIdx, i);
                    }
                    else
                    {
                        LayerItems.Insert(i, item);
                    }
                }
            }
            else
            {
                LayerItems.Add(item);
            }
        }

        OnPropertyChanged(nameof(HasNoLayers));
        SyncActiveLayerItem();
    }

    private void SyncActiveLayerItem()
    {
        _isSyncingActiveItem = true;
        try
        {
            OnPropertyChanged(nameof(ActiveLayerItem));
        }
        finally
        {
            _isSyncingActiveItem = false;
        }
    }

    private void UpdateActiveLayerSubscription()
    {
        CommitOpacityEdit();

        if (_subscribedActiveLayer != null)
        {
            _subscribedActiveLayer.PropertyChanged -= OnActiveLayerPropertyChanged;
            _subscribedActiveLayer = null;
        }

        if (ActiveLayer != null)
        {
            _subscribedActiveLayer = ActiveLayer;
            _subscribedActiveLayer.PropertyChanged += OnActiveLayerPropertyChanged;
        }

        OnPropertyChanged(nameof(IsActiveLayerAlphaLocked));
        OnPropertyChanged(nameof(ActiveLayerOpacity));
    }

    private void OnActiveLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Layer.IsAlphaLocked))
        {
            OnPropertyChanged(nameof(IsActiveLayerAlphaLocked));
        }
        else if (e.PropertyName == nameof(Layer.Opacity))
        {
            OnPropertyChanged(nameof(ActiveLayerOpacity));
        }
    }

    private void OnCanvasPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PixelCanvas.ActiveLayer))
        {
            OnPropertyChanged(nameof(ActiveLayer));
            SyncActiveLayerItem();
            UpdateActiveLayerSubscription();
            UpdateCommandStates();
        }
    }

    /// <summary>
    /// Begins an interactive opacity edit session (e.g. slider drag) so intermediate updates coalesce into one undo step.
    /// </summary>
    public void BeginOpacityEdit(Layer? layer = null)
    {
        var target = layer ?? ActiveLayer;
        if (target == null)
        {
            return;
        }

        _opacityEditLayer = target;
        _opacityEditStartValue = target.Opacity;
    }

    /// <summary>
    /// Commits an active interactive opacity edit session to the undo history if the value changed.
    /// </summary>
    public void CommitOpacityEdit()
    {
        if (_opacityEditLayer == null)
        {
            return;
        }

        var target = _opacityEditLayer;
        float oldValue = _opacityEditStartValue;
        float newValue = target.Opacity;
        _opacityEditLayer = null;

        if (MathF.Abs(oldValue - newValue) > 0.0001f)
        {
            var command = new LayerPropertyCommand<float>(
                target,
                static (l, v) => l.Opacity = v,
                oldValue,
                newValue,
                $"{Loc["Layer_Opacity"]}: {target.Name}");
            _undoRedoService.ExecuteCommand(command);
        }
    }

    /// <summary>
    /// Updates the specified layer's opacity and records an undoable command unless an interactive edit session is active.
    /// </summary>
    public void SetLayerOpacity(Layer? layer, float newOpacity)
    {
        var target = layer ?? ActiveLayer;
        if (target == null)
        {
            return;
        }

        float clamped = Math.Clamp(newOpacity, 0f, 1f);
        if (MathF.Abs(target.Opacity - clamped) <= 0.0001f)
        {
            return;
        }

        if (ReferenceEquals(_opacityEditLayer, target))
        {
            target.Opacity = clamped;
            OnPropertyChanged(nameof(ActiveLayerOpacity));
            return;
        }

        float oldValue = target.Opacity;
        var command = new LayerPropertyCommand<float>(
            target,
            static (l, v) => l.Opacity = v,
            oldValue,
            clamped,
            $"{Loc["Layer_Opacity"]}: {target.Name}");
        _undoRedoService.ExecuteCommand(command);
        OnPropertyChanged(nameof(ActiveLayerOpacity));
    }

    [RelayCommand]
    public void AddLayer()
    {
        string name = $"Layer {_canvas.Layers.Count + 1}";
        var newLayer = new Layer(name, _canvas.Width, _canvas.Height);
        var command = new AddLayerCommand(_canvas, newLayer, _canvas.Layers.Count, Loc.Format("Msg_LayerAdded", name));
        _undoRedoService.ExecuteCommand(command);
        ActiveLayer = newLayer;
        StatusRequested?.Invoke(this, Loc.Format("Msg_LayerAdded", name));
    }

    [RelayCommand(CanExecute = nameof(CanRemoveLayer))]
    public void RemoveLayer(Layer? layer = null)
    {
        var target = layer ?? ActiveLayer;
        if (target == null || _canvas.Layers.Count <= 1)
        {
            return;
        }

        var command = new RemoveLayerCommand(_canvas, target, Loc.Format("Msg_LayerRemoved", target.Name));
        _undoRedoService.ExecuteCommand(command);
        StatusRequested?.Invoke(this, Loc.Format("Msg_LayerRemoved", target.Name));
    }

    [RelayCommand]
    public void ToggleVisibility(Layer? layer)
    {
        var target = layer ?? ActiveLayer;
        if (target == null)
        {
            return;
        }

        bool nextVisible = !target.IsVisible;
        string stateText = nextVisible ? Loc["Text_Visible"] : Loc["Text_Hidden"];
        string message = Loc.Format("Msg_LayerVisibility", target.Name, stateText);
        var command = new SetLayerVisibilityCommand(target, nextVisible, message);
        _undoRedoService.ExecuteCommand(command);
        StatusRequested?.Invoke(this, message);
    }

    /// <summary>
    /// Toggles the alpha lock state of the specified layer or active layer via an undoable command.
    /// </summary>
    /// <param name="layer">The target layer, or null for active layer.</param>
    [RelayCommand]
    public void ToggleAlphaLock(Layer? layer = null)
    {
        var target = layer ?? ActiveLayer;
        if (target == null)
        {
            return;
        }

        bool oldLocked = target.IsAlphaLocked;
        bool nextLocked = !oldLocked;
        string stateText = nextLocked ? Loc["Text_Enabled"] : Loc["Text_Disabled"];
        string message = Loc.Format("Msg_LayerAlphaLock", target.Name, stateText);

        var command = new LayerPropertyCommand<bool>(
            target,
            static (l, v) => l.IsAlphaLocked = v,
            oldLocked,
            nextLocked,
            message);
        _undoRedoService.ExecuteCommand(command);
        OnPropertyChanged(nameof(IsActiveLayerAlphaLocked));
        StatusRequested?.Invoke(this, message);
    }

    [RelayCommand(CanExecute = nameof(CanMergeDown))]
    public void MergeDown()
    {
        if (ActiveLayer == null)
        {
            return;
        }

        int index = _canvas.Layers.IndexOf(ActiveLayer);
        if (index <= 0)
        {
            return;
        }

        string layerName = ActiveLayer.Name;
        string message = Loc.Format("Msg_LayerMergedDown", layerName);
        var command = new MergeLayerDownCommand(_canvas, index, message);
        _undoRedoService.ExecuteCommand(command);
        StatusRequested?.Invoke(this, message);
    }

    [RelayCommand]
    public void DuplicateLayer(Layer? layer = null)
    {
        var target = layer ?? ActiveLayer;
        if (target == null)
        {
            return;
        }

        var clone = target.Clone(newId: true);
        clone.Name = $"{target.Name} (Copy)";
        int index = _canvas.Layers.IndexOf(target) + 1;
        string message = Loc.Format("Msg_LayerDuplicated", target.Name);
        var command = new AddLayerCommand(_canvas, clone, index, message);
        _undoRedoService.ExecuteCommand(command);
        ActiveLayer = clone;
        StatusRequested?.Invoke(this, message);
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    public void MoveUp()
    {
        if (ActiveLayer == null || !CanMoveUp) return;
        int index = _canvas.Layers.IndexOf(ActiveLayer);
        var command = new ReorderLayerCommand(_canvas, index, index + 1, $"{Loc["Layer_MoveUpTip"]}: {ActiveLayer.Name}");
        _undoRedoService.ExecuteCommand(command);
    }

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    public void MoveDown()
    {
        if (ActiveLayer == null || !CanMoveDown) return;
        int index = _canvas.Layers.IndexOf(ActiveLayer);
        var command = new ReorderLayerCommand(_canvas, index, index - 1, $"{Loc["Layer_MoveDownTip"]}: {ActiveLayer.Name}");
        _undoRedoService.ExecuteCommand(command);
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _opacityEditLayer = null;
            _canvas.PropertyChanged -= OnCanvasPropertyChanged;
            _canvas.Layers.CollectionChanged -= OnCanvasLayersCollectionChanged;
            if (_subscribedActiveLayer != null)
            {
                _subscribedActiveLayer.PropertyChanged -= OnActiveLayerPropertyChanged;
                _subscribedActiveLayer = null;
            }

            foreach (var item in LayerItems)
            {
                item.Dispose();
            }
            LayerItems.Clear();
            _itemMap.Clear();
            StatusRequested = null;
        }

        base.Dispose(disposing);
    }

    private void UpdateCommandStates()
    {
        OnPropertyChanged(nameof(CanRemoveLayer));
        OnPropertyChanged(nameof(CanMergeDown));
        RemoveLayerCommand.NotifyCanExecuteChanged();
        MergeDownCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}
