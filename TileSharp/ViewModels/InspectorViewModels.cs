using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Base for the Properties tool window sections: every setter goes through undo.</summary>
public abstract class InspectorViewModel(MapTabViewModel tab) : ViewModelBase
{
	protected MapTabViewModel Tab => tab;

	public virtual void Refresh() => OnPropertyChanged(string.Empty);

	protected static IBrush SwatchOf(Rgba? c) =>
		c is { } v ? new SolidColorBrush(Color.FromArgb(v.A, v.R, v.G, v.B)) : Brushes.Transparent;

	protected static Rgba? TryColor(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return null;
		try
		{
			return Rgba.Parse(text.Trim());
		}
		catch (Exception)
		{
			return null;
		}
	}
}

public sealed partial class MapInspectorViewModel : InspectorViewModel
{
	public MapInspectorViewModel(MapTabViewModel tab) : base(tab)
	{
		Properties = new PropertyListViewModel(tab, "map", () => Map.Properties, v => Map.Properties = v);
	}

	MapDocument Map => Tab.Map;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private PropertyListViewModel _properties;

	/// <summary>A fresh property list (the project's types changed).</summary>
	internal void RebuildProperties()
	{
		Properties = new PropertyListViewModel(Tab, "map", () => Map.Properties, v => Map.Properties = v);
		Properties.Refresh();
	}

	public string Name
	{
		get => Map.Name;
		set => Tab.Set("Rename map", () => Map.Name, v => Map.Name = v, value.Trim().Length > 0 ? value.Trim() : Map.Name, affectsRendering: false);
	}

	public string Id
	{
		get => Map.Id;
		set => Tab.Set("Change map id", () => Map.Id, v => Map.Id = v, Project.MakeId(value, []), affectsRendering: false);
	}

	public int Width
	{
		get => Map.Width;
		set
		{
			if (value > 0 && value <= 4096 && value != Map.Width)
				Tab.Execute(new ResizeCommand(Map, value, Map.Height, 0, 0));
		}
	}

	public int Height
	{
		get => Map.Height;
		set
		{
			if (value > 0 && value <= 4096 && value != Map.Height)
				Tab.Execute(new ResizeCommand(Map, Map.Width, value, 0, 0));
		}
	}

	public int TileSize
	{
		get => Map.TileSize;
		set => Tab.Set("Change tile size", () => Map.TileSize, v => Map.TileSize = v, Math.Clamp(value, 4, 256));
	}

	public bool WrapX
	{
		get => Map.WrapX;
		set
		{
			if (value != Map.WrapX)
				Tab.Execute(new WrapCommand(Map, value, Map.WrapY));
		}
	}

	public bool WrapY
	{
		get => Map.WrapY;
		set
		{
			if (value != Map.WrapY)
				Tab.Execute(new WrapCommand(Map, Map.WrapX, value));
		}
	}

	public string Background
	{
		get => Map.Background?.ToHex() ?? "";
		set => Tab.Set("Change backdrop", () => Map.Background, v => Map.Background = v, TryColor(value), affectsRendering: false);
	}

	public IBrush BackgroundSwatch => SwatchOf(Map.Background);
	public string SizeText => $"{Map.PixelWidth} × {Map.PixelHeight} px";

	public override void Refresh()
	{
		base.Refresh();
		Properties.Refresh();
	}
}

public sealed partial class LayerInspectorViewModel : InspectorViewModel
{
	readonly Layer _layer;

	public LayerInspectorViewModel(MapTabViewModel tab, Layer layer) : base(tab)
	{
		_layer = layer;
		Properties = new PropertyListViewModel(tab, "layer", () => layer.Properties, v => layer.Properties = v);
	}

	public PropertyListViewModel Properties { get; }
	public string Header => Core.Plugins.Registry.For(_layer).DisplayName.TrimEnd('…');

	/// <summary>Settings a plugin layer type exposes; every change is one undo step.</summary>
	public IReadOnlyList<SettingViewModel> Settings => _settings ??= BuildSettings();
	IReadOnlyList<SettingViewModel>? _settings;

	IReadOnlyList<SettingViewModel> BuildSettings()
	{
		try
		{
			return Core.Plugins.Registry.For(_layer).Settings(_layer, Tab.Session.Project).Select(s => new SettingViewModel(s, change =>
			{
				// snapshot the value, apply, and record a command that can put it back
				var before = s.Get();
				change();
				var after = s.Get();
				if (!Equals(before, after))
					Tab.Editor.Record(new ActionCommand($"Change {s.Label}", () => s.Set(after), () => s.Set(before)));
				Tab.Editor.InvalidateAll();
			}, Tab.Main)).ToList();
		}
		catch (Exception ex)
		{
			Tab.Main.Status = $"Layer settings failed: {ex.Message}";
			return [];
		}
	}

	public bool IsUnknown => _layer is Core.Plugins.UnknownLayer;

	/// <summary>Object layers: sprites and tiles stack by Y (top-down) or in the layer's own order.</summary>
	public bool ManualOrder
	{
		get => _layer is ObjectLayer { DrawOrder: DrawOrder.Manual };
		set
		{
			if (_layer is ObjectLayer ol)
				Tab.Set(value ? "Draw in the layer's order" : "Draw by Y", () => ol.DrawOrder, v => ol.DrawOrder = v, value ? DrawOrder.Manual : DrawOrder.YSort);
		}
	}
	public string UnknownText => $"'{_layer.TypeName}' needs a plugin that isn't installed. The layer is kept as it is and saved back unchanged.";

	public bool IsTerrain => _layer is TerrainLayer;
	public bool IsTiles => _layer is TileLayer;
	public bool IsObjects => _layer is ObjectLayer;
	public bool IsImage => _layer is ImageLayer;

	public string Name
	{
		get => _layer.Name;
		set => Tab.Set("Rename layer", () => _layer.Name, v => _layer.Name = v, value.Trim().Length > 0 ? value.Trim() : _layer.Name, affectsRendering: false);
	}

	public double Opacity
	{
		get => Math.Round(_layer.Opacity * 100);
		set => Tab.Set("Change opacity", () => _layer.Opacity, v => _layer.Opacity = v, (float)Math.Clamp(value / 100, 0, 1));
	}

	public bool Visible
	{
		get => _layer.Visible;
		set => Tab.Set(value ? "Show layer" : "Hide layer", () => _layer.Visible, v => _layer.Visible = v, value);
	}

	public bool Locked
	{
		get => _layer.Locked;
		set => Tab.Set(value ? "Lock layer" : "Unlock layer", () => _layer.Locked, v => _layer.Locked = v, value, affectsRendering: false);
	}

	// offset, parallax and tint: every kind of layer, groups passing theirs on to what's in them

	/// <summary>Pixels the layer is drawn off its place (an image layer's picture moves inside the map).</summary>
	public int OffsetX
	{
		get => _layer.OffsetX;
		set => Tab.Set("Move layer", () => _layer.OffsetX, v => _layer.OffsetX = v, value);
	}

	public int OffsetY
	{
		get => _layer.OffsetY;
		set => Tab.Set("Move layer", () => _layer.OffsetY, v => _layer.OffsetY = v, value);
	}

	public double ParallaxX
	{
		get => Math.Round(_layer.ParallaxX, 3);
		set => Tab.Set("Change parallax", () => _layer.ParallaxX, v => _layer.ParallaxX = v, (float)Math.Clamp(value, -10, 10));
	}

	public double ParallaxY
	{
		get => Math.Round(_layer.ParallaxY, 3);
		set => Tab.Set("Change parallax", () => _layer.ParallaxY, v => _layer.ParallaxY = v, (float)Math.Clamp(value, -10, 10));
	}

	public bool HasTint
	{
		get => _layer.Tint != null;
		set => Tab.Set(value ? "Tint layer" : "Remove tint", () => _layer.Tint, v => _layer.Tint = v, value ? _layer.Tint ?? new Core.Imaging.Rgba(255, 220, 160) : null);
	}

	public Avalonia.Media.Color TintColor
	{
		get => _layer.Tint is { } t ? Avalonia.Media.Color.FromArgb(t.A, t.R, t.G, t.B) : Avalonia.Media.Colors.White;
		set => Tab.Set("Tint layer", () => _layer.Tint, v => _layer.Tint = v, new Core.Imaging.Rgba(value.R, value.G, value.B, value.A));
	}

	public bool IsGroup => _layer is GroupLayer;
	public string GroupText => _layer is GroupLayer g
		? Tab.Map.ChildrenOf(g).Count() is var n && n == 0 ? "Empty: move layers in with the arrows, or add one while the group is selected."
		: $"{n} {(n == 1 ? "layer" : "layers")}. Visibility, lock, opacity, offset, parallax and tint apply to everything in it."
		: "";

	// terrain
	public IReadOnlyList<TerrainSet> TerrainSets => Tab.Session.Project.TerrainSets;

	public TerrainSet? TerrainSet
	{
		get => _layer is TerrainLayer t ? Tab.Session.Project.TerrainSet(t.TerrainSetId) : null;
		set
		{
			if (_layer is TerrainLayer t && value != null)
				Tab.Set("Change terrain set", () => t.TerrainSetId, v => t.TerrainSetId = v, value.Id);
		}
	}

	// tiles
	public string TilesetsText => _layer is TileLayer tl && tl.Tilesets.Count > 0
		? string.Join(", ", tl.Tilesets.Select(id => Tab.Session.Project.Tileset(id)?.Name ?? $"{id} (missing)"))
		: "none yet: paint from the Tiles palette";

	// objects
	public string ObjectsText => _layer is ObjectLayer ol ? $"{ol.Objects.Count} objects" : "";

	// image
	public string Image
	{
		get => (_layer as ImageLayer)?.Image ?? "";
		set
		{
			if (_layer is ImageLayer il)
				Tab.Set("Change image", () => il.Image, v => il.Image = v, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
		}
	}

	public bool RepeatX
	{
		get => (_layer as ImageLayer)?.RepeatX ?? false;
		set
		{
			if (_layer is ImageLayer il)
				Tab.Set("Repeat image", () => il.RepeatX, v => il.RepeatX = v, value);
		}
	}

	public bool RepeatY
	{
		get => (_layer as ImageLayer)?.RepeatY ?? false;
		set
		{
			if (_layer is ImageLayer il)
				Tab.Set("Repeat image", () => il.RepeatY, v => il.RepeatY = v, value);
		}
	}

	[RelayCommand]
	void BrowseImage() => Tab.Main.PickAsset("Choose image", Image, path => Image = path);

	public override void Refresh()
	{
		base.Refresh();
		Properties.Refresh();
		if (_settings != null)
			foreach (var s in _settings)
				s.Refresh();
	}
}

public sealed partial class ObjectInspectorViewModel : InspectorViewModel
{
	readonly MapObject _obj;

	public ObjectInspectorViewModel(MapTabViewModel tab, MapObject obj) : base(tab)
	{
		_obj = obj;
		Properties = new PropertyListViewModel(tab, "object", () => obj.Properties, v => obj.Properties = v, obj,
			() => tab.Session.Project.ObjectClass(obj.Class)?.Properties);
	}

	public MapObject Object => _obj;
	public PropertyListViewModel Properties { get; }

	// ---- template

	ObjectTemplate? Template => Tab.Session.Project.Template(_obj.Template);
	public bool IsInstance => Template != null;
	public bool IsNotInstance => Template == null;
	public string TemplateName => Template?.Name ?? "";

	/// <summary>What this instance changed itself (kept when the template changes).</summary>
	public string OverridesText
	{
		get
		{
			if (Template is not { } t)
				return "";
			var diff = Core.Editing.ObjectTemplates.Differences(_obj, t.Object);
			return diff.Count == 0
				? "Like the template in everything."
				: "Changed here: " + string.Join(", ", diff.Order().Select(d => d.StartsWith("prop:") ? d[5..] : d)) + ". The rest follows the template.";
		}
	}

	[RelayCommand]
	Task SaveAsTemplate() => Tab.Main.SaveAsTemplateAsync(_obj);

	[RelayCommand]
	void UpdateTemplate() => Tab.Main.UpdateTemplate(_obj);

	[RelayCommand]
	void ResetToTemplate() => Tab.Main.ResetToTemplate(_obj);

	[RelayCommand]
	void DetachTemplate() => Tab.Main.DetachTemplate(_obj);
	public string Header => $"{(_obj.Kind == ObjectKind.Polyline ? "Path" : _obj.Kind.ToString())} #{_obj.Id}";
	public bool IsSprite => _obj.Kind == ObjectKind.Sprite;
	public bool IsTile => _obj.Kind == ObjectKind.Tile;
	public bool IsImage => _obj.IsImage;
	public bool IsCircle => _obj.Kind == ObjectKind.Circle;
	/// <summary>Has a width and height to edit (boxes, tile objects).</summary>
	public bool IsRect => _obj.IsBox || _obj.Kind == ObjectKind.Tile;
	public bool IsText => _obj.Kind == ObjectKind.Text;
	public bool CanRotate => _obj.CanRotate;
	public string TileText => Tab.Session.Project.Tileset(_obj.Tileset) is { } set
		? $"{set.Name}, tile {_obj.Tile}{(_obj.TilesWide * _obj.TilesHigh > 1 ? $" ({_obj.TilesWide} × {_obj.TilesHigh} tiles)" : "")}"
		: $"missing tileset '{_obj.Tileset}'";

	/// <summary>Classes used anywhere in the project's open map, for the picker (you can type a new one).</summary>
	public IReadOnlyList<string> Classes => Tab.Map.AllObjects.Select(o => o.Class).Where(c => c.Length > 0)
		.Concat(Tab.Session.Project.ObjectClasses.Select(c => c.Name)).Distinct().OrderBy(c => c).ToList();

	public string Class
	{
		get => _obj.Class;
		set => Tab.EditObject(_obj, "Change class", o => o.Class = value.Trim());
	}

	public double Rotation
	{
		get => Math.Round(_obj.Rotation, 2);
		set => Tab.EditObject(_obj, "Turn object", o => o.Rotation = (float)(((value % 360) + 360) % 360));
	}

	public string Text
	{
		get => _obj.Text;
		set => Tab.EditObject(_obj, "Edit text", o => o.Text = value);
	}

	public int FontSize
	{
		get => _obj.FontSize;
		set => Tab.EditObject(_obj, "Text size", o => o.FontSize = Math.Clamp(value, 4, 200));
	}

	public Avalonia.Media.Color TextColor
	{
		get => Avalonia.Media.Color.FromArgb(_obj.TextColor.A, _obj.TextColor.R, _obj.TextColor.G, _obj.TextColor.B);
		set => Tab.EditObject(_obj, "Text colour", o => o.TextColor = new Core.Imaging.Rgba(value.R, value.G, value.B, value.A));
	}

	public bool Bold
	{
		get => _obj.Bold;
		set => Tab.EditObject(_obj, "Bold text", o => o.Bold = value);
	}

	public static TextAlign[] Aligns { get; } = Enum.GetValues<TextAlign>();

	public TextAlign Align
	{
		get => _obj.Align;
		set => Tab.EditObject(_obj, "Align text", o => o.Align = value);
	}

	/// <summary>Back to the tiles' own size.</summary>
	[RelayCommand]
	void ResetSize()
	{
		if (_obj.Kind != ObjectKind.Tile || Tab.Session.Project.Tileset(_obj.Tileset) is not { } set)
			return;
		var source = Core.Rendering.MapRenderer.ImageSource(new MapObject { Kind = ObjectKind.Tile, Tileset = _obj.Tileset, Tile = _obj.Tile, TilesWide = _obj.TilesWide, TilesHigh = _obj.TilesHigh, Width = 1, Height = 1 },
			Tab.Session.Project, Tab.Session.Assets, 0);
		if (source is { } s)
			Tab.EditObject(_obj, "Original size", o =>
			{
				o.Width = s.src.w;
				o.Height = s.src.h;
			});
	}
	public bool HasPoints => _obj.HasPoints;
	public string PointsText => $"{_obj.Points.Count} points — drag them with Select (V) in the Shapes mode";

	static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

	public string Name
	{
		get => _obj.Name;
		set => Tab.EditObject(_obj, "Rename object", o => o.Name = value.Trim());
	}

	public double X
	{
		get => _obj.X;
		set => Tab.EditObject(_obj, "Move object", o => o.X = (float)value);
	}

	public double Y
	{
		get => _obj.Y;
		set => Tab.EditObject(_obj, "Move object", o => o.Y = (float)value);
	}

	public double Radius
	{
		get => _obj.Radius;
		set => Tab.EditObject(_obj, "Resize object", o => o.Radius = (float)Math.Max(1, value));
	}

	public double RectWidth
	{
		get => _obj.Width;
		set => Tab.EditObject(_obj, "Resize object", o => o.Width = (float)Math.Max(1, value));
	}

	public double RectHeight
	{
		get => _obj.Height;
		set => Tab.EditObject(_obj, "Resize object", o => o.Height = (float)Math.Max(1, value));
	}

	public string Sprite
	{
		get => _obj.Sprite ?? "";
		set => Tab.EditObject(_obj, "Change sprite", o => o.Sprite = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
	}

	public bool Flip
	{
		get => _obj.Flip;
		set => Tab.EditObject(_obj, "Flip object", o => o.Flip = value);
	}

	[RelayCommand]
	void BrowseSprite() => Tab.Main.PickAsset("Choose sprite", Sprite, path => Sprite = path);

	[RelayCommand]
	void Delete() => Tab.Main.DeleteSelectionCommand.Execute(null);

	public override void Refresh()
	{
		base.Refresh();
		Properties.Refresh();
	}
}

/// <summary>
/// The tile selected in the tiles palette: its class, how likely it is among random variations, and its properties.
/// Saved with the project (tilesets live there).
/// </summary>
public sealed partial class TileInspectorViewModel : ViewModelBase
{
	readonly MainViewModel _main;
	readonly Tileset _set;
	readonly int _tile;

	public TileInspectorViewModel(MainViewModel main, Tileset set, int tile)
	{
		_main = main;
		_set = set;
		_tile = tile;
		Properties = new PropertyListViewModel("tile", () => Info?.Properties ?? new PropertyBag(), (name, bag) => Edit(i => i.Properties = bag),
			new PropertyContext { Project = main.Session?.Project }, () => main.Session?.Project.ObjectClass(Info?.Class)?.Properties);
		Properties.Refresh();
	}

	public Tileset Tileset => _set;
	public int Tile => _tile;
	TileInfo? Info => _set.InfoOf(_tile);
	public string Header => _set.IsCollection && _set.Library!.TileImage(_tile) is { } path
		? $"Tile · {System.IO.Path.GetFileNameWithoutExtension(path)}" : $"Tile {_tile} · {_set.Name}";
	public PropertyListViewModel Properties { get; }

	void Edit(Action<TileInfo> change)
	{
		if (!_set.TileInfos.TryGetValue(_tile, out var info))
			_set.TileInfos[_tile] = info = new TileInfo();
		change(info);
		if (info.IsDefault)
			_set.TileInfos.Remove(_tile);
		_main.Session?.MarkChanged();
		_main.Palette.RefreshStampWeights();
		OnPropertyChanged(string.Empty);
	}

	public string Class
	{
		get => Info?.Class ?? "";
		set => Edit(i => i.Class = value.Trim());
	}

	public IReadOnlyList<string> Classes => (_main.Session?.Project.ObjectClasses.Select(c => c.Name) ?? [])
		.Concat(_main.Session?.Project.Tilesets.SelectMany(t => t.TileInfos.Values).Select(i => i.Class) ?? [])
		.Where(c => c.Length > 0).Distinct().OrderBy(c => c).ToList();

	/// <summary>Relative chance among random variations (1 is normal, 0.1 rare, 5 common).</summary>
	public double Probability
	{
		get => Math.Round(Info?.Probability ?? 1, 4);
		set => Edit(i => i.Probability = (float)Math.Clamp(value, 0, 1000));
	}
}

/// <summary>Several selected objects: what they have in common, and arranging them.</summary>
public sealed partial class SelectionInspectorViewModel(MapTabViewModel tab) : InspectorViewModel(tab)
{
	IReadOnlyList<MapObject> Objects => Tab.SelectedObjects;
	public string Header => $"{Objects.Count} objects";
	public string Summary => string.Join(", ", Objects.GroupBy(o => o.Kind).Select(g => $"{g.Count()} {(g.Key == ObjectKind.Polyline ? "path" : g.Key.ToString().ToLowerInvariant())}{(g.Count() == 1 ? "" : "s")}"));

	IEditCommand? Edit(string name, Action<MapObject> edit) =>
		ObjectArrange.EditAll(name, Objects.Where(o => Tab.Map.LayerOf(o) is { Locked: false }).ToList(), edit);

	void Apply(IEditCommand? cmd)
	{
		if (cmd == null)
			return;
		Tab.Editor.Record(cmd);
		Tab.Editor.NotifyChanged();
		Tab.RefreshInspectors();
	}

	/// <summary>The class they share, or empty; setting it gives them all that class.</summary>
	public string Class
	{
		get => Objects.Select(o => o.Class).Distinct().Count() == 1 ? Objects[0].Class : "";
		set => Apply(Edit("Change class", o => o.Class = value.Trim()));
	}

	public IReadOnlyList<string> Classes => Tab.Map.AllObjects.Select(o => o.Class).Where(c => c.Length > 0)
		.Concat(Tab.Session.Project.ObjectClasses.Select(c => c.Name)).Distinct().OrderBy(c => c).ToList();

	/// <summary>The rotation they share (blank when it differs); setting it turns them all.</summary>
	public string Rotation
	{
		get => Objects.Where(o => o.CanRotate).Select(o => o.Rotation).Distinct().Count() == 1
			? Objects.First(o => o.CanRotate).Rotation.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
		set
		{
			if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r))
				Apply(Edit("Turn objects", o =>
				{
					if (o.CanRotate)
						o.Rotation = ((r % 360) + 360) % 360;
				}));
		}
	}

	[RelayCommand]
	void Delete() => Tab.Main.DeleteSelectionCommand.Execute(null);
}
