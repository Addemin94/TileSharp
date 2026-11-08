using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Groups, and how the map shows its layers: the current one highlighted, parallax previewed.</summary>
public sealed partial class MainViewModel
{
	/// <summary>Fades every layer but the current one (and, for a group, what's in it).</summary>
	[ObservableProperty] private bool _highlightLayer;

	/// <summary>Parallax layers scroll at their own speed in the editor.</summary>
	[ObservableProperty] private bool _previewParallax = true;

	partial void OnHighlightLayerChanged(bool value)
	{
		foreach (var tab in Documents.OfType<MapTabViewModel>())
			tab.Editor.Highlight = value ? tab.ActiveLayer : null;
		Status = value ? "Highlighting the current layer: the others are faded (Ctrl+H)." : "";
		Redraw?.Invoke();
	}

	partial void OnPreviewParallaxChanged(bool value)
	{
		foreach (var tab in Documents.OfType<MapTabViewModel>())
			tab.Editor.ParallaxPreview = value;
		Status = value
			? "Parallax: layers scroll at their own speed, as in the game. The map's centre is where they sit unmoved."
			: "Parallax off: every layer scrolls with the map.";
		Redraw?.Invoke();
	}

	// view preferences: each window starts from what was used last and remembers changes for the next run

	bool? _showMinimap;
	int? _gridEvery, _gridMajor;
	double? _gridOpacity;

	/// <summary>The whole map small in a corner of the view, to see where you are and jump about (remembered).</summary>
	public bool ShowMinimap
	{
		get => _showMinimap ??= Controls.PanelSizes.Get("view.minimap") is > 0;
		set
		{
			_showMinimap = value;
			Controls.PanelSizes.Remember("view.minimap", value ? 1 : 0);
			OnPropertyChanged();
			Redraw?.Invoke();
		}
	}

	[RelayCommand]
	void ToggleMinimap() => ShowMinimap = !ShowMinimap;

	/// <summary>Grid lines every this many cells (remembered between runs).</summary>
	public int GridEvery
	{
		get => _gridEvery ??= (int)(Controls.PanelSizes.Get("grid.every") ?? 1);
		set
		{
			_gridEvery = Math.Clamp(value, 1, 64);
			Controls.PanelSizes.Remember("grid.every", _gridEvery.Value);
			OnPropertyChanged();
			Redraw?.Invoke();
		}
	}

	/// <summary>A stronger line every this many cells (0: none): screens, rooms, chunks.</summary>
	public int GridMajor
	{
		get => _gridMajor ??= (int)(Controls.PanelSizes.Get("grid.major") ?? 0);
		set
		{
			_gridMajor = Math.Clamp(value, 0, 256);
			Controls.PanelSizes.Remember("grid.major", _gridMajor.Value);
			OnPropertyChanged();
			Redraw?.Invoke();
		}
	}

	/// <summary>How strong the grid shows (0.05 to 1).</summary>
	public double GridOpacity
	{
		get => _gridOpacity ??= Controls.PanelSizes.Get("grid.opacity") ?? 1;
		set
		{
			_gridOpacity = Math.Clamp(value, 0.05, 1);
			Controls.PanelSizes.Remember("grid.opacity", _gridOpacity.Value);
			OnPropertyChanged();
			OnPropertyChanged(nameof(GridPercent));
			Redraw?.Invoke();
		}
	}

	public double GridPercent
	{
		get => Math.Round(GridOpacity * 100);
		set => GridOpacity = value / 100;
	}

	[RelayCommand]
	void ToggleHighlightLayer() => HighlightLayer = !HighlightLayer;

	[RelayCommand]
	void TogglePreviewParallax() => PreviewParallax = !PreviewParallax;

	/// <summary>Puts the current layer into a new group in its place (Ctrl+G in the Layers panel's menu).</summary>
	[RelayCommand]
	void GroupLayer()
	{
		if (CurrentMap is not { ActiveLayer: { } layer } tab)
			return;
		var group = new GroupLayer { Name = UniqueLayerName(tab.Map, "Group") };
		if (ChangeLayers(tab, $"Group {layer.Name}", map => LayerTree.Wrap(map, layer, group)))
			tab.SelectLayer(group);
	}

	/// <summary>Takes the current group away; its layers stay where they are.</summary>
	[RelayCommand]
	void Ungroup()
	{
		if (CurrentMap is not { ActiveLayer: GroupLayer group } tab)
			return;
		var first = tab.Map.ChildrenOf(group).LastOrDefault();
		if (ChangeLayers(tab, $"Ungroup {group.Name}", map => LayerTree.Ungroup(map, group)) && first != null)
			tab.SelectLayer(first);
	}

	public bool CanUngroup => CurrentMap?.ActiveLayer is GroupLayer;
}
