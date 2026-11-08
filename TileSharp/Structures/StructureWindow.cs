using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TileSharp.Controls;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Structures;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;

namespace TileSharp.Structures;

/// <summary>
/// The Structures tool window: the project's structure library, an editor for the selected structure with a
/// Tiles mode (paint with tiles from a tileset) and a Terrain mode (paint terrain corners, e.g. a lake).
/// </summary>
public sealed class StructureWindow : DockPanel
{
	readonly EditorContext _ctx;
	readonly ListBox _list = new() { MaxHeight = 220 };
	readonly StackPanel _editor = new() { Spacing = 6 };
	readonly TextBox _name = new();
	readonly TextBox _width = new() { Width = 56 };
	readonly TextBox _height = new() { Width = 56 };
	readonly StructureEditor _grid = new();
	readonly ToggleButton _tilesMode = new() { Content = "Tiles", IsChecked = true };
	readonly ToggleButton _terrainMode = new() { Content = "Terrain" };
	readonly TextBlock _gridHint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.6 };
	readonly TextBlock _empty = new() { TextWrapping = TextWrapping.Wrap };

	// tiles mode
	readonly StackPanel _tilesPanel = new() { Spacing = 6 };
	readonly ComboBox _tilesets = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
	readonly TilesetView _tilesetView = new() { Scale = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

	// terrain mode
	readonly StackPanel _terrainPanel = new() { Spacing = 6, IsVisible = false };
	readonly ComboBox _terrainSets = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
	readonly ListBox _terrains = new();
	readonly Slider _brush = new() { Minimum = 0, Maximum = 3, Value = 1, IsSnapToTickEnabled = true, TickFrequency = 1, Width = 120 };

	ProjectSession? _session;
	bool _rebuilding;
	Structure? _pending;

	public StructureWindow(EditorContext ctx)
	{
		_ctx = ctx;
		Margin = new Thickness(12, 8);
		_empty.Classes.Add("dim");

		// ---- library
		var top = new StackPanel { Spacing = 6 };
		top.Children.Add(Row(Caption("LIBRARY"),
			GhostButton("I.Plus", "New empty structure", () => NewEmpty()),
			GhostButton("I.Duplicate", "Duplicate", () => Duplicate()),
			GhostButton("I.Trash", "Delete structure", () => Delete())));
		top.Children.Add(_empty);
		_list.ItemTemplate = new FuncDataTemplate<Structure>((s, _) => s == null ? new TextBlock() : ListRow(s));
		_list.SelectionChanged += (_, _) =>
		{
			if (!_rebuilding && _list.SelectedItem is Structure s)
				StructureSelection.Id = s.Id;
		};
		top.Children.Add(new Border { Background = Resource("Bg"), CornerRadius = new CornerRadius(6), Child = _list });

		// ---- selected structure
		_editor.Children.Add(Caption("EDIT"));
		_editor.Children.Add(Field("Name", _name));
		var size = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
		size.Children.Add(_width);
		size.Children.Add(new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center });
		size.Children.Add(_height);
		size.Children.Add(new TextBlock { Text = "cells", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });
		_editor.Children.Add(Field("Size", size));
		var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
		foreach (var m in new[] { _tilesMode, _terrainMode })
		{
			m.Classes.Add("ghost");
			m.Padding = new Thickness(10, 4);
			modes.Children.Add(m);
		}
		_tilesMode.Click += (_, _) => SetMode(terrain: false);
		_terrainMode.Click += (_, _) => SetMode(terrain: true);
		_editor.Children.Add(Field("Paint", modes));
		_editor.Children.Add(new Border { Background = Resource("Bg"), CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Child = _grid });
		_editor.Children.Add(_gridHint);
		var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
		var place = new Button { Content = "Place on map" };
		place.Classes.Add("primary");
		place.Click += (_, _) => StructureCommands.StartPlacing(_ctx);
		actions.Children.Add(place);
		var clear = new Button { Content = "Clear" };
		ToolTip.SetTip(clear, "Clear the tiles or the terrain, whichever you are painting");
		clear.Click += (_, _) => Edit(_grid.TerrainMode ? "Clear structure terrain" : "Clear structure tiles", s =>
		{
			if (_grid.TerrainMode)
				Array.Clear(s.Corners);
			else
				Array.Clear(s.Cells);
		});
		actions.Children.Add(clear);
		_editor.Children.Add(actions);
		_name.LostFocus += (_, _) => Rename(_name.Text ?? "");
		_name.KeyDown += (_, e) =>
		{
			if (e.Key == Key.Enter)
				Rename(_name.Text ?? "");
		};
		foreach (var box in new[] { _width, _height })
		{
			box.LostFocus += (_, _) => ResizeFromFields();
			box.KeyDown += (_, e) =>
			{
				if (e.Key == Key.Enter)
					ResizeFromFields();
			};
		}
		_grid.CellPainted += OnCellPainted;
		_grid.CornerPainted += OnCornerPainted;
		_grid.StrokeFinished += OnStrokeFinished;
		_brush.PropertyChanged += (_, e) =>
		{
			if (e.Property == RangeBase.ValueProperty)
				_grid.BrushSize = (int)_brush.Value;
		};

		// ---- tiles mode: a tileset to paint with
		_tilesPanel.Children.Add(Caption("TILES"));
		_tilesets.ItemTemplate = new FuncDataTemplate<Tileset>((t, _) => new TextBlock { Text = t?.Name });
		_tilesets.SelectionChanged += (_, _) => ShowTileset();
		_tilesPanel.Children.Add(_tilesets);
		_tilesPanel.Children.Add(new ScrollViewer { Content = _tilesetView, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 260 });
		var fromTiles = new Button { Content = "New structure from selection", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
		fromTiles.Click += (_, _) => NewFromTiles();
		_tilesPanel.Children.Add(fromTiles);

		// ---- terrain mode: a terrain set and a terrain to paint with
		_terrainPanel.Children.Add(Caption("TERRAIN"));
		_terrainSets.ItemTemplate = new FuncDataTemplate<TerrainSet>((t, _) => new TextBlock { Text = t?.Name });
		_terrainSets.SelectionChanged += (_, _) =>
		{
			if (_rebuilding || _terrainSets.SelectedItem is not TerrainSet set)
				return;
			if (Selected is { } s && s.TerrainSetId != set.Id)
				Edit("Change structure terrain set", x => x.TerrainSetId = set.Id);
			ShowTerrains();
		};
		_terrainPanel.Children.Add(_terrainSets);
		_terrains.ItemTemplate = new FuncDataTemplate<TerrainItem>((t, _) => t == null ? new TextBlock() : TerrainRow(t));
		_terrainPanel.Children.Add(new Border { Background = Resource("Bg"), CornerRadius = new CornerRadius(6), Child = _terrains });
		var brushRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
		brushRow.Children.Add(_brush);
		_terrainPanel.Children.Add(Field("Brush", brushRow));
		_terrainPanel.Children.Add(new TextBlock
		{
			Text = "Tip: a lake is water in the middle and nothing at the edge: it blends into whatever lies underneath. Or capture one you painted on the map with the Capture structure tool.",
			TextWrapping = TextWrapping.Wrap,
			FontSize = 12,
			Opacity = 0.6,
		});

		var content = new StackPanel { Spacing = 14 };
		content.Children.Add(top);
		content.Children.Add(_editor);
		content.Children.Add(_tilesPanel);
		content.Children.Add(_terrainPanel);
		Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

		StructureSelection.Changed += Rebuild;
		ctx.Main.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(MainViewModel.Session))
				Rebuild();
		};
		SetMode(terrain: false);
		Rebuild();
	}

	StructureLibrary? Library => _ctx.Project is { } p ? StructureLibrary.For(p) : null;
	Structure? Selected => StructureSelection.Current(_ctx.Project);

	/// <summary>Paint tiles or terrain in the grid.</summary>
	public void SetMode(bool terrain)
	{
		_grid.TerrainMode = terrain;
		_tilesMode.IsChecked = !terrain;
		_terrainMode.IsChecked = terrain;
		_tilesPanel.IsVisible = !terrain;
		_terrainPanel.IsVisible = terrain;
		_gridHint.Text = terrain
			? "Left: paint the terrain picked below on cell corners. Right: erase. Every placement updates."
			: "Left: paint with the tiles selected below. Right: erase. Every placement updates.";
		_grid.InvalidateVisual();
	}

	// ---------------------------------------------------------------- building blocks

	static IBrush? Resource(string key) => Application.Current?.FindResource(key) as IBrush;

	static TextBlock Caption(string text)
	{
		var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
		t.Classes.Add("caption");
		return t;
	}

	static Button GhostButton(string icon, string tip, Action click)
	{
		var b = new Button { Content = new Icon { Data = Icons.Resolve(icon) } };
		b.Classes.Add("ghost");
		ToolTip.SetTip(b, tip);
		b.Click += (_, _) => click();
		return b;
	}

	static DockPanel Row(Control label, params Control[] right)
	{
		var row = new DockPanel();
		var buttons = new StackPanel { Orientation = Orientation.Horizontal };
		foreach (var r in right)
			buttons.Children.Add(r);
		DockPanel.SetDock(buttons, Dock.Right);
		row.Children.Add(buttons);
		row.Children.Add(label);
		return row;
	}

	static Grid Field(string label, Control editor)
	{
		var g = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*") };
		g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });
		Grid.SetColumn(editor, 1);
		g.Children.Add(editor);
		return g;
	}

	Control ListRow(Structure s)
	{
		var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2) };
		var image = new Image { Source = _session != null && _ctx.Project != null ? Thumbnail(s, _ctx.Project, _session) : null, Stretch = Stretch.Uniform };
		RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
		row.Children.Add(new Border { Width = 36, Height = 36, Child = image });
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		text.Children.Add(new TextBlock { Text = s.Name });
		var caption = new TextBlock { Text = $"{s.Width} × {s.Height}" + (s.HasTerrain ? " · terrain" : "") };
		caption.Classes.Add("caption");
		text.Children.Add(caption);
		row.Children.Add(text);
		return row;
	}

	static Control TerrainRow(TerrainItem t)
	{
		var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 2) };
		var swatch = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = t.Swatch };
		swatch.Classes.Add("swatch");
		row.Children.Add(swatch);
		row.Children.Add(new TextBlock { Text = t.Name, VerticalAlignment = VerticalAlignment.Center });
		return row;
	}

	// ---------------------------------------------------------------- thumbnails

	static readonly Dictionary<Structure, (int version, Bitmap bitmap)> ThumbnailCache = new();
	static int _version;
	static readonly HashSet<ProjectSession> Watched = new();

	/// <summary>A cached picture of a structure (rebuilt when structures or images change).</summary>
	public static Bitmap? Thumbnail(Structure s, Project project, ProjectSession session)
	{
		if (Watched.Add(session))
		{
			session.Assets.Loaded += () => _version++;
			session.ProjectChanged += () => _version++;
		}
		if (ThumbnailCache.TryGetValue(s, out var cached) && cached.version == _version)
			return cached.bitmap;
		var bmp = AssetStore.ToBitmap(StructureDrawing.Picture(s, project, session.Assets));
		ThumbnailCache[s] = (_version, bmp);
		return bmp;
	}

	// ---------------------------------------------------------------- refresh

	void Rebuild()
	{
		_rebuilding = true;
		try
		{
			if (_ctx.Session != _session)
			{
				_session = _ctx.Session;
				if (Library is { } lib)
					lib.Changed += Rebuild;
			}
			var structures = Library?.Structures.ToList() ?? [];
			_list.ItemsSource = structures;
			_list.SelectedItem = structures.FirstOrDefault(s => s.Id == StructureSelection.Id);
			_list.IsVisible = structures.Count > 0;
			_empty.IsVisible = structures.Count == 0;
			_empty.Text = _ctx.Project == null
				? "Open a project to build structures."
				: "No structures yet. Select tiles below and press \"New structure from selection\", start an empty one with +, or drag over the map with the Capture structure tool.";

			var s = Selected;
			_editor.IsVisible = s != null;
			if (s != null)
			{
				_name.Text = s.Name;
				_width.Text = s.Width.ToString();
				_height.Text = s.Height.ToString();
			}
			_grid.Show(s, _ctx.Project, _session);

			var tilesets = _ctx.Project?.Tilesets.ToList() ?? [];
			var keepTileset = _tilesets.SelectedItem as Tileset;
			_tilesets.ItemsSource = tilesets;
			_tilesets.SelectedItem = tilesets.Contains(keepTileset!) ? keepTileset : tilesets.FirstOrDefault();
			ShowTileset();

			var sets = _ctx.Project?.TerrainSets.ToList() ?? [];
			_terrainSets.ItemsSource = sets;
			_terrainSets.SelectedItem = sets.FirstOrDefault(t => t.Id == s?.TerrainSetId) ?? (_terrainSets.SelectedItem as TerrainSet is { } kept && sets.Contains(kept) ? kept : sets.FirstOrDefault());
			ShowTerrains();
		}
		finally
		{
			_rebuilding = false;
		}
	}

	void ShowTileset()
	{
		var t = _tilesets.SelectedItem as Tileset;
		_tilesetView.Tileset = t;
		_tilesetView.Source = t != null ? _session?.Assets.Bitmap(t.Image) : null;
	}

	void ShowTerrains()
	{
		var keep = (_terrains.SelectedItem as TerrainItem)?.Value;
		var items = new List<TerrainItem>();
		if (_terrainSets.SelectedItem is TerrainSet set)
			for (int i = 0; i < set.Terrains.Count; i++)
			{
				var def = set.Terrains[i];
				items.Add(new TerrainItem((byte)(i + 1), def.Name, Swatch(def), def.Style.ToString()));
			}
		_terrains.ItemsSource = items;
		// a liquid is what people usually want first in a structure (lakes, ponds)
		_terrains.SelectedItem = items.FirstOrDefault(t => t.Value == keep) ?? items.FirstOrDefault(t => t.Style == nameof(TerrainStyle.Animated)) ?? items.FirstOrDefault();
	}

	IBrush Swatch(TerrainDef def)
	{
		if (def.Style == TerrainStyle.Animated)
			return new SolidColorBrush(Color.FromArgb(def.Shallow.A, def.Shallow.R, def.Shallow.G, def.Shallow.B));
		if (def.Texture != null && _session?.Assets.Bitmap(def.Texture) is { } bmp)
			return new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
		return new SolidColorBrush(Color.FromArgb(def.Color.A, def.Color.R, def.Color.G, def.Color.B));
	}

	/// <summary>Selects a terrain to paint with by name (e.g. "Water").</summary>
	public void SelectTerrain(string name)
	{
		if (_terrains.ItemsSource is IEnumerable<TerrainItem> items && items.FirstOrDefault(t => t.Name == name) is { } item)
			_terrains.SelectedItem = item;
	}

	// ---------------------------------------------------------------- edits (undoable through the open map)

	/// <summary>The tiles selected in the window's tileset.</summary>
	(Tileset set, int x, int y, int w, int h)? TileBrush()
	{
		if (_tilesets.SelectedItem is not Tileset t || _session?.Assets.Image(t.Image) is not { } img)
			return null;
		var r = _tilesetView.Selection;
		int cols = t.Columns(img.Width), rows = t.Rows(img.Height);
		int x = Math.Clamp(r.X, 0, cols - 1), y = Math.Clamp(r.Y, 0, rows - 1);
		return (t, x, y, Math.Clamp(r.Width, 1, cols - x), Math.Clamp(r.Height, 1, rows - y));
	}

	/// <summary>Changes the selected structure as one undo step of the open map, saving and redrawing everywhere.</summary>
	void Edit(string name, Action<Structure> change)
	{
		if (Selected is not { } s || Library is not { } library)
			return;
		var before = s.Clone(s.Id, s.Name);
		change(s);
		var after = s.Clone(s.Id, s.Name);
		Commit(library);
		_ctx.Tab?.Editor.Record(new ActionCommand(name, () => Restore(s, after), () => Restore(s, before)));
	}

	void Restore(Structure s, Structure state)
	{
		s.CopyFrom(state);
		if (Library is { } library)
			Commit(library);
	}

	void Commit(StructureLibrary library)
	{
		library.Save();
		_ctx.Session?.MarkChanged();
	}

	void OnCellPainted(int cx, int cy, bool erase)
	{
		if (Selected is not { } s)
			return;
		if (erase)
		{
			_pending ??= s.Clone(s.Id, s.Name);
			if (cx >= 0 && cy >= 0 && cx < s.Width && cy < s.Height)
				s[cx, cy] = 0;
			_grid.InvalidateVisual();
			return;
		}
		if (TileBrush() is not { } brush)
		{
			_ctx.Status("Select tiles in the Structures window's tileset first.");
			return;
		}
		_pending ??= s.Clone(s.Id, s.Name);
		int cols = brush.set.Columns(_session!.Assets.Image(brush.set.Image)!.Width);
		for (int j = 0; j < brush.h; j++)
			for (int i = 0; i < brush.w; i++)
				if (cx + i < s.Width && cy + j < s.Height && cx + i >= 0 && cy + j >= 0)
					s[cx + i, cy + j] = s.MakeCell(brush.set.Id, (brush.y + j) * cols + brush.x + i);
		_grid.InvalidateVisual();
	}

	void OnCornerPainted(int vx, int vy, bool erase)
	{
		if (Selected is not { } s)
			return;
		if (_terrainSets.SelectedItem is not TerrainSet set || (!erase && _terrains.SelectedItem is not TerrainItem))
		{
			_ctx.Status("Pick a terrain set and a terrain in the Structures window first.");
			return;
		}
		_pending ??= s.Clone(s.Id, s.Name);
		s.TerrainSetId ??= set.Id;
		byte value = erase ? (byte)0 : ((TerrainItem)_terrains.SelectedItem!).Value;
		foreach (var (x, y) in TerrainEditing.Brush(vx, vy, _grid.BrushSize))
			s.SetCorner(x, y, value);
		_grid.InvalidateVisual();
	}

	void OnStrokeFinished()
	{
		if (_pending is not { } before || Selected is not { } s || Library is not { } library)
			return;
		_pending = null;
		var after = s.Clone(s.Id, s.Name);
		Commit(library);
		_ctx.Tab?.Editor.Record(new ActionCommand($"Paint {s.Name}", () => Restore(s, after), () => Restore(s, before)));
	}

	void Rename(string name)
	{
		name = name.Trim();
		if (Selected is { } s && name.Length > 0 && name != s.Name)
			Edit("Rename structure", x => x.Name = name);
	}

	void ResizeFromFields()
	{
		if (Selected is not { } s || !int.TryParse(_width.Text, out int w) || !int.TryParse(_height.Text, out int h))
			return;
		if (w != s.Width || h != s.Height)
			Edit("Resize structure", x => x.Resize(w, h));
	}

	/// <summary>Adds a structure built from the tiles selected in the window's tileset.</summary>
	public Structure? NewFromTiles()
	{
		if (Library is not { } library || TileBrush() is not { } brush)
		{
			_ctx.Status("Select tiles in the Structures window's tileset first (drag for a block).");
			return null;
		}
		int cols = brush.set.Columns(_session!.Assets.Image(brush.set.Image)!.Width);
		var s = new Structure { Id = library.NewId(brush.set.Name), Name = $"{brush.set.Name} {library.Structures.Count + 1}" };
		s.Resize(brush.w, brush.h);
		for (int j = 0; j < brush.h; j++)
			for (int i = 0; i < brush.w; i++)
				s[i, j] = s.MakeCell(brush.set.Id, (brush.y + j) * cols + brush.x + i);
		StructureCommands.Add(_ctx, library, s);
		return s;
	}

	/// <summary>An empty 6 x 6 structure to paint (terrain mode, ready for a pond).</summary>
	public Structure? NewEmpty()
	{
		if (Library is not { } library)
			return null;
		var s = new Structure { Id = library.NewId("structure"), Name = $"Structure {library.Structures.Count + 1}" };
		s.Resize(6, 6);
		s.TerrainSetId = (_terrainSets.SelectedItem as TerrainSet)?.Id ?? _ctx.Project?.TerrainSets.FirstOrDefault()?.Id;
		StructureCommands.Add(_ctx, library, s);
		SetMode(terrain: true);
		return s;
	}

	void Duplicate()
	{
		if (Selected is { } s && Library is { } library)
			StructureCommands.Add(_ctx, library, s.Clone(library.NewId(s.Name + " copy"), s.Name + " copy"));
	}

	void Delete()
	{
		if (Selected is { } s && Library is { } library)
			StructureCommands.Delete(_ctx, library, s);
	}
}

/// <summary>A zoomed, editable grid of one structure: tile cells, or terrain corners in terrain mode.</summary>
sealed class StructureEditor : Control
{
	Structure? _structure;
	Project? _project;
	ProjectSession? _session;
	Point? _pointer;
	(int x, int y)? _last;
	bool _painting, _erasing;

	static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
	static readonly IPen HoverPen = new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 2);
	static readonly IBrush Empty = new SolidColorBrush(Color.Parse("#2B2D30"));

	public event Action<int, int, bool>? CellPainted;
	public event Action<int, int, bool>? CornerPainted;
	public event Action? StrokeFinished;

	public bool TerrainMode { get; set; }
	public int BrushSize { get; set; } = 1;

	public StructureEditor()
	{
		Height = 220;
		ClipToBounds = true;
		RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
	}

	public void Show(Structure? s, Project? project, ProjectSession? session)
	{
		_structure = s;
		_project = project;
		_session = session;
		InvalidateVisual();
	}

	double Cell => _structure is { } s ? Math.Max(4, Math.Floor(Math.Min((Bounds.Width - 8) / s.Width, (Bounds.Height - 8) / s.Height))) : 16;
	Point Origin => _structure is { } s ? new Point((Bounds.Width - s.Width * Cell) / 2, (Bounds.Height - s.Height * Cell) / 2) : default;

	/// <summary>The cell (tiles mode) or nearest corner (terrain mode) under a point.</summary>
	(int x, int y)? At(Point p)
	{
		if (_structure is not { } s)
			return null;
		double fx = (p.X - Origin.X) / Cell, fy = (p.Y - Origin.Y) / Cell;
		if (TerrainMode)
		{
			int vx = (int)Math.Round(fx), vy = (int)Math.Round(fy);
			return vx >= -1 && vy >= -1 && vx <= s.Width + 1 && vy <= s.Height + 1 ? (vx, vy) : null;
		}
		int x = (int)Math.Floor(fx), y = (int)Math.Floor(fy);
		return x >= 0 && y >= 0 && x < s.Width && y < s.Height ? (x, y) : null;
	}

	public override void Render(DrawingContext ctx)
	{
		if (_structure is not { } s || _project == null || _session == null)
			return;
		double c = Cell;
		var o = Origin;
		var area = new Rect(o, new Size(s.Width * c, s.Height * c));
		ctx.FillRectangle(Empty, area);
		ctx.DrawImage(AssetStore.ToBitmap(StructureDrawing.Picture(s, _project, _session.Assets)), area);
		for (int x = 0; x <= s.Width; x++)
			ctx.DrawLine(GridPen, new Point(o.X + x * c, o.Y), new Point(o.X + x * c, area.Bottom));
		for (int y = 0; y <= s.Height; y++)
			ctx.DrawLine(GridPen, new Point(o.X, o.Y + y * c), new Point(area.Right, o.Y + y * c));
		if (_pointer is not { } p || At(p) is not { } h)
			return;
		if (TerrainMode)
			foreach (var (vx, vy) in TerrainEditing.Brush(h.x, h.y, BrushSize))
			{
				if (vx < 0 || vy < 0 || vx > s.Width || vy > s.Height)
					continue;
				var dot = new Point(o.X + vx * c, o.Y + vy * c);
				ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3), dot, 3, 3);
				ctx.DrawEllipse(null, new Pen(Brushes.White, 1.25), dot, 3, 3);
			}
		else
			ctx.DrawRectangle(null, HoverPen, new Rect(o.X + h.x * c, o.Y + h.y * c, c, c));
	}

	void Paint((int x, int y) at)
	{
		if (TerrainMode)
			CornerPainted?.Invoke(at.x, at.y, _erasing);
		else
			CellPainted?.Invoke(at.x, at.y, _erasing);
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		var point = e.GetCurrentPoint(this);
		if (At(point.Position) is not { } at)
			return;
		_painting = true;
		_erasing = point.Properties.IsRightButtonPressed;
		_last = at;
		e.Pointer.Capture(this);
		Paint(at);
		e.Handled = true;
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		_pointer = e.GetPosition(this);
		if (_painting && At(_pointer.Value) is { } at && at != _last)
		{
			_last = at;
			Paint(at);
		}
		InvalidateVisual();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		if (!_painting)
			return;
		_painting = false;
		e.Pointer.Capture(null);
		StrokeFinished?.Invoke();
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_pointer = null;
		InvalidateVisual();
	}
}
