using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>One row of the Layers panel.</summary>
public sealed partial class LayerItemViewModel(MapTabViewModel tab, Layer layer) : ViewModelBase
{
	public Layer Layer => layer;
	public string Name => layer.Name;
	public string TypeLabel => layer is GroupLayer g ? GroupLabel(g) : Core.Plugins.Registry.For(layer).Describe(layer, tab.Session.Project);

	string GroupLabel(GroupLayer g)
	{
		int n = tab.Map.ChildrenOf(g).Count();
		return n == 0 ? "Empty group" : n == 1 ? "Group · 1 layer" : $"Group · {n} layers";
	}

	public bool IsGroup => layer is GroupLayer;
	public bool IsCollapsed => layer is GroupLayer { Collapsed: true };
	/// <summary>How deep in groups it was when the row was made (the panel is rebuilt when that changes).</summary>
	public int Depth { get; } = layer.Depth;
	public Thickness Indent => new(Depth * 14, 0, 0, 0);
	public Geometry? ChevronIcon => Resource(IsCollapsed ? "I.ChevronRight" : "I.ChevronDown");
	/// <summary>Drawn off its place, scrolling at its own speed, or tinted: a hint under the name (" · …", or nothing).</summary>
	public string LookHint => string.Concat(new[]
	{
		layer.OffsetX != 0 || layer.OffsetY != 0 ? $" · offset {layer.OffsetX}, {layer.OffsetY}" : null,
		layer.ParallaxX != 1 || layer.ParallaxY != 1 ? $" · parallax {layer.ParallaxX:0.##} × {layer.ParallaxY:0.##}" : null,
		layer.Tint != null ? " · tinted" : null,
	});
	public Geometry? Icon => Plugins.Icons.Resolve(Core.Plugins.Registry.For(layer).Icon);
	public Geometry? VisibleIcon => Resource(layer.Visible ? "I.Eye" : "I.EyeOff");
	public Geometry? LockIcon => Resource(layer.Locked ? "I.Lock" : "I.Unlock");
	public bool Visible => layer.Visible;
	public bool Locked => layer.Locked;
	/// <summary>Hidden layers, and layers in hidden groups, are greyed out.</summary>
	public double RowOpacity => layer.IsShown ? 1 : 0.5;

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	public void ToggleCollapsed()
	{
		if (layer is not GroupLayer g)
			return;
		g.Collapsed = !g.Collapsed;
		// a folded group's selected layer: select the group instead
		var selected = tab.ActiveLayer;
		tab.RebuildLayers();
		if (selected != null && selected != g && selected.IsIn(g))
			tab.SelectLayer(g);
	}

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	public void ToggleVisible() => tab.Set(layer.Visible ? $"Hide {layer.Name}" : $"Show {layer.Name}", () => layer.Visible, v => layer.Visible = v, !layer.Visible);
	[CommunityToolkit.Mvvm.Input.RelayCommand]
	public void ToggleLocked() => tab.Set(layer.Locked ? $"Unlock {layer.Name}" : $"Lock {layer.Name}", () => layer.Locked, v => layer.Locked = v, !layer.Locked);

	public void Refresh() => OnPropertyChanged(string.Empty);

	internal static Geometry? Resource(string key) =>
		Application.Current?.TryGetResource(key, null, out var g) == true ? g as Geometry : null;
}

/// <summary>An open map (an editor tab): layers, selection, inspectors and per-tab view settings.</summary>
public sealed partial class MapTabViewModel : DocumentViewModel
{
	public MainViewModel Main { get; }
	public MapEditor Editor { get; }
	public ProjectSession Session => Editor.Session;
	public MapDocument Map => Editor.Map;

	public ObservableCollection<LayerItemViewModel> Layers { get; } = new();

	[ObservableProperty] private LayerItemViewModel? _selectedLayer;
	[ObservableProperty] private MapObject? _selectedObject;

	/// <summary>Every selected object (the primary <see cref="SelectedObject"/> among them), in selection order.</summary>
	public IReadOnlyList<MapObject> SelectedObjects => _selection;
	List<MapObject> _selection = new();
	bool _settingSelection;

	/// <summary>Selects these objects (the last one becomes the primary).</summary>
	public void SelectObjects(IEnumerable<MapObject> objects)
	{
		_selection = objects.Distinct().ToList();
		_settingSelection = true;
		try
		{
			SelectedObject = _selection.LastOrDefault();
		}
		finally
		{
			_settingSelection = false;
		}
		SelectionChanged();
	}

	/// <summary>Adds an object to the selection, or takes it out when it's in already (Ctrl/Shift+click).</summary>
	public void ToggleObject(MapObject o) =>
		SelectObjects(_selection.Contains(o) ? _selection.Where(x => x != o) : _selection.Append(o));

	public bool IsSelected(MapObject o) => _selection.Contains(o);

	void SelectionChanged()
	{
		ObjectInspector = _selection.Count == 1 ? new ObjectInspectorViewModel(this, _selection[0]) : null;
		SelectionInspector = _selection.Count > 1 ? new SelectionInspectorViewModel(this) : null;
		OnPropertyChanged(nameof(SelectedObjects));
		OnPropertyChanged(nameof(HasMultipleSelected));
		Editor.NotifyChanged();
	}

	public bool HasMultipleSelected => _selection.Count > 1;
	[ObservableProperty] private SelectionInspectorViewModel? _selectionInspector;
	[ObservableProperty] private bool _seamless = true;
	[ObservableProperty] private bool _showGrid;

	/// <summary>Camera, kept per tab so switching tabs keeps your place.</summary>
	public Point Center { get; set; }
	public double Zoom { get; set; } = 2;
	public bool CameraInitialised { get; set; }

	public MapInspectorViewModel MapInspector { get; }
	[ObservableProperty] private LayerInspectorViewModel? _layerInspector;
	[ObservableProperty] private ObjectInspectorViewModel? _objectInspector;

	public MapTabViewModel(MainViewModel main, MapEditor editor)
	{
		Main = main;
		Editor = editor;
		MapInspector = new MapInspectorViewModel(this);
		editor.ParallaxPreview = main.PreviewParallax;
		RebuildLayers();
		SelectedLayer = Layers.FirstOrDefault(l => l.Layer is TerrainLayer or TileLayer) ?? Layers.FirstOrDefault();
		editor.Undo.Changed += OnHistoryChanged;
	}

	public override string Path => Editor.Path;
	public override string Title => Map.Name;
	public override bool IsDirty => Editor.IsDirty;
	public override Core.Editing.UndoStack Undo => Editor.Undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.Map");
	public override Task SaveAsync() => Editor.SaveAsync();
	public Layer? ActiveLayer => SelectedLayer?.Layer;

	public override string Breadcrumb => SelectedLayer is { } l ? $"{Editor.Path}  ›  {l.Name}" : Editor.Path;

	// ---------------- undoable edits ----------------

	public void Execute(IEditCommand command) => Editor.Execute(command);

	/// <summary>Sets a value through the undo stack (no-op when unchanged).</summary>
	public void Set<T>(string name, Func<T> get, Action<T> set, T value, bool affectsRendering = true)
	{
		if (EqualityComparer<T>.Default.Equals(get(), value))
			return;
		Execute(new SetValueCommand<T>(name, get, set, value, affectsRendering));
	}

	/// <summary>Edits an object through the undo stack (snapshot before/after).</summary>
	public void EditObject(MapObject obj, string name, Action<MapObject> edit)
	{
		var before = obj.Clone();
		edit(obj);
		var cmd = new ObjectEditCommand(name, obj, before);
		if (cmd.ChangesAnything)
			Editor.Record(cmd);
		Editor.NotifyChanged();
	}

	void OnHistoryChanged()
	{
		// layers may have been added, removed or reordered by undo/redo
		if (!PanelOrder().Select(l => (l, l.Depth)).SequenceEqual(Layers.Select(l => (l.Layer, l.Depth))))
			RebuildLayers();
		else
			foreach (var l in Layers)
				l.Refresh();
		if (_selection.Any(o => !Map.AllObjects.Contains(o)))
			SelectObjects(_selection.Where(o => Map.AllObjects.Contains(o)));
		RefreshInspectors();
		OnPropertyChanged(nameof(HasParallax));
		OnPropertyChanged(nameof(IsDirty));
		OnPropertyChanged(nameof(Title));
		OnPropertyChanged(nameof(CanSeamless));
		OnPropertyChanged(nameof(SeamlessTip));
		OnPropertyChanged(nameof(Breadcrumb));
		Main.OnTabChanged(this);
	}

	/// <summary>Makes the inspectors afresh (the project's classes or enums changed, so their type lists did).</summary>
	public void RebuildInspectors()
	{
		LayerInspector = SelectedLayer != null ? new LayerInspectorViewModel(this, SelectedLayer.Layer) : null;
		SelectionChanged();
		MapInspector.RebuildProperties();
	}

	public void RefreshInspectors()
	{
		MapInspector.Refresh();
		LayerInspector?.Refresh();
		ObjectInspector?.Refresh();
		SelectionInspector?.Refresh();
	}

	/// <summary>Rebuilds the Layers panel rows (top layer first), keeping the selection.</summary>
	public void RebuildLayers()
	{
		var selected = SelectedLayer?.Layer;
		Layers.Clear();
		foreach (var layer in PanelOrder())
			Layers.Add(new LayerItemViewModel(this, layer));
		SelectedLayer = Layers.FirstOrDefault(l => l.Layer == selected) ?? Layers.FirstOrDefault();
		OnPropertyChanged(nameof(HasParallax));
	}

	/// <summary>The layers as the panel lists them: top first, each group above its layers, folded groups' layers left out.</summary>
	IEnumerable<Layer> PanelOrder() =>
		Map.Layers.AsEnumerable().Reverse().Where(l => l.Parent == null || !Folded(l.Parent));

	static bool Folded(GroupLayer g) => g.Collapsed || (g.Parent != null && Folded(g.Parent));

	/// <summary>Selects a layer, unfolding the groups it's in.</summary>
	public void SelectLayer(Layer layer)
	{
		if (layer.Parent != null && Folded(layer.Parent))
		{
			for (var g = layer.Parent; g != null; g = g.Parent)
				g.Collapsed = false;
			RebuildLayers();
		}
		SelectedLayer = Layers.FirstOrDefault(l => l.Layer == layer) ?? SelectedLayer;
	}

	/// <summary>Some layer scrolls at its own speed (the parallax preview button shows).</summary>
	public bool HasParallax => Map.Layers.Any(l => l is not GroupLayer && l.HasParallax);

	partial void OnSelectedLayerChanged(LayerItemViewModel? value)
	{
		LayerInspector = value != null ? new LayerInspectorViewModel(this, value.Layer) : null;
		Editor.Highlight = Main.HighlightLayer ? value?.Layer : null;
		OnPropertyChanged(nameof(Breadcrumb));
		Main.OnActiveLayerChanged();
	}

	partial void OnSelectedObjectChanged(MapObject? value)
	{
		if (!_settingSelection)
		{
			// set on its own: that object alone
			_selection = value != null ? [value] : [];
			SelectionChanged();
		}
		if (value != null && Map.LayerOf(value) is { } layer && layer != ActiveLayer)
			SelectLayer(layer);
	}

	partial void OnSeamlessChanged(bool value) => Editor.NotifyChanged();

	/// <summary>Seamless view only repeats axes that wrap.</summary>
	public bool CanSeamless => Map.WrapX || Map.WrapY;
	public string SeamlessTip => CanSeamless
		? "Seamless view: repeat the map along its wrapping edges (W)"
		: "This map doesn't wrap, so there is nothing to repeat. Turn on Wrap X or Wrap Y in Properties › Map.";
	partial void OnShowGridChanged(bool value) => Editor.NotifyChanged();

	public override void Close()
	{
		Editor.Undo.Changed -= OnHistoryChanged;
		Editor.Detach();
	}
}
