using System.Numerics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>The map tools: modes, the draw shapes, random tiles, sprite scattering and polygon/path shapes.</summary>
public class ToolsTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	static void Shot(Window w, string name)
	{
		Directory.CreateDirectory(Shots);
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		w.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
	}

	static async Task Settle()
	{
		for (int i = 0; i < 6; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	// ------------------------------------------------------------------ core

	[Fact]
	public void Scatter_keeps_its_spacing_and_stays_inside()
	{
		var rng = new Random(7);
		var existing = new List<(double x, double y)> { (50, 50) };
		var pts = Scatter.InRect(rng, 0, 0, 200, 100, 16, 1, existing);
		Assert.True(pts.Count > 30, $"fills the area ({pts.Count})");
		Assert.All(pts, p => Assert.True(p.x >= 0 && p.y >= 0 && p.x < 200 && p.y < 100));
		for (int i = 0; i < pts.Count; i++)
		{
			Assert.True(Dist(pts[i], (50, 50)) >= 16, "keeps clear of what's there");
			for (int j = i + 1; j < pts.Count; j++)
				Assert.True(Dist(pts[i], pts[j]) >= 16 - 1e-9);
		}
		var thinned = Scatter.InRect(new Random(7), 0, 0, 200, 100, 16, 0.3, []);
		Assert.InRange(thinned.Count, 1, pts.Count * 0.6);

		var circle = Scatter.InCircle(rng, 0, 0, 40, 10, 12, []);
		Assert.All(circle, p => Assert.True(Dist(p, (0, 0)) <= 40));
		Assert.Equal(5, Scatter.AlongLine(0, 0, 100, 0, 25).Count);
	}

	static double Dist((double x, double y) a, (double x, double y) b) => Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y));

	[Fact]
	public void Random_tiles_come_from_the_stamp()
	{
		var map = new MapDocument(20, 20);
		var layer = map.NewTileLayer("T");
		map.Layers.Add(layer);
		var stamp = new TileStamp(3, 1, [TileLayer.Make(0, 1), TileLayer.Make(0, 2), TileLayer.Make(0, 3)]);
		var stroke = new TileStroke(map, layer);
		TileEditing.PaintCells(stroke, stamp, TileEditing.RectCells(0, 0, 19, 19, filled: true), 0, 0, new Random(1));
		Assert.All(layer.Cells, c => Assert.Contains(c, stamp.Cells));
		Assert.Equal(3, layer.Cells.Distinct().Count());

		var sparse = new TileStroke(map, map.NewTileLayer("S"));
		var visited = new HashSet<(int, int)>();
		TileEditing.PaintCells(sparse, stamp, TileEditing.RectCells(0, 0, 19, 19, true), 0, 0, new Random(1), 0.25, visited);
		Assert.InRange(sparse.Count, 50, 150);
		// going over the same cells again in the stroke doesn't fill them in
		TileEditing.PaintCells(sparse, stamp, TileEditing.RectCells(0, 0, 19, 19, true), 0, 0, new Random(2), 0.25, visited);
		Assert.InRange(sparse.Count, 50, 150);
	}

	[Fact]
	public void Polygons_and_paths_are_saved_hit_and_exported()
	{
		var map = new MapDocument(10, 10) { TileSize = 16 };
		var layer = new ObjectLayer { Name = "Shapes" };
		map.Layers.Add(layer);
		var poly = map.NewObject(ObjectKind.Polygon, 20, 20);
		poly.Points = [new(0, 0), new(40, 0), new(40, 30), new(0, 30)];
		var path = map.NewObject(ObjectKind.Polyline, 100, 100);
		path.Points = [new(0, 0), new(30, 0), new(30, 30)];
		layer.Objects.AddRange([poly, path]);

		var back = MapFile.Read(MapFile.Write(map));
		var objects = back.Layers.OfType<ObjectLayer>().Single().Objects;
		Assert.Equal(poly.Points, objects[0].Points);
		Assert.Equal(ObjectKind.Polyline, objects[1].Kind);
		Assert.Equal(path.Points, objects[1].Points);

		(int, int) Size(string _) => (16, 16);
		Assert.Same(poly, ObjectEditing.HitTest(map, [layer], 40, 35, Size));     // inside
		Assert.Null(ObjectEditing.HitTest(map, [layer], 80, 35, Size));           // outside
		Assert.Same(path, ObjectEditing.HitTest(map, [layer], 130, 115, Size));   // on the second segment
		Assert.Null(ObjectEditing.HitTest(map, [layer], 115, 115, Size));         // inside the bend: a path has no inside
		Assert.Equal((20.0, 20.0, 40.0, 30.0), ObjectEditing.Bounds(poly, Size));

		var project = Project.CreateDefault("T");
		var assets = new AssetCache();
		var tiled = TiledExport.Write("out/map.tmj", map, project, assets, new MapRenderer(map, project, assets)).First(f => f.Path.EndsWith(".tmj"));
		string json = Encoding.UTF8.GetString(tiled.Data);
		Assert.Contains("\"polygon\"", json);
		Assert.Contains("\"polyline\"", json);

		// undoable batch removal puts objects back where they were
		var extra = map.NewObject(ObjectKind.Point, 1, 1);
		layer.Objects.Insert(1, extra);
		var cmd = new ObjectBatchCommand(layer, [path, poly], add: false, "Remove");
		cmd.Do();
		Assert.Equal([extra], layer.Objects);
		cmd.Undo();
		Assert.Equal([poly, extra, path], layer.Objects);
	}

	// ------------------------------------------------------------------ editor

	[AvaloniaFact]
	public async Task Modes_draw_shapes_scatter_and_polygons_work_in_the_editor()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-tools-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var tab = vm.ActiveTab!;
		var map = tab.Map;
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		async Task View(double wx, double wy)
		{
			canvas.SetView(new Point(wx, wy), 1.5);
			await Settle();
		}
		await View(10 * 16, 8 * 16);
		Point Screen(double wx, double wy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(wx, wy)), window)!.Value;
		Point Cell(int cx, int cy) => Screen(cx * 16 + 8, cy * 16 + 8);
		Point Vertex(int vx, int vy) => Screen(vx * 16, vy * 16);
		void Drag(Point from, Point to, MouseButton button = MouseButton.Left)
		{
			window.MouseMove(from);
			window.MouseDown(from, button);
			window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
			window.MouseMove(to);
			window.MouseUp(to, button);
		}
		void Click(Point at, MouseButton button = MouseButton.Left)
		{
			window.MouseMove(at);
			window.MouseDown(at, button);
			window.MouseUp(at, button);
		}
		SettingViewModel Option(string icon) => vm.ToolOptions.Single(o => o.Setting.Icon == icon);

		// ---- modes: the palette shows one mode's tools at a time
		Assert.Equal(["Draw", "Sprites", "Shapes", "Structures"], vm.ToolGroups.Take(4).Select(g => g.Title));
		var ground = (TerrainLayer)map.Layers.Single(l => l.Name == "Ground");
		tab.SelectLayer(ground);
		Assert.Equal(ToolGroups.Draw, vm.ActiveToolGroup);
		Assert.Equal(["SelectCells", "Brush", "Erase", "DrawLine", "DrawRect", "DrawEllipse", "Fill", "Pick"], vm.ToolItems.Select(t => t.Tool.Id));
		Assert.Equal("SelectCells", vm.Tool?.Id); // the default: a click doesn't paint
		Assert.Equal("DrawRect", vm.ToolForKey(Key.R)?.Id);
		vm.SelectToolGroup(ToolGroups.Shapes);
		Assert.IsType<ObjectLayer>(tab.ActiveLayer); // jumped to a layer the mode works on
		Assert.Equal("Rect", vm.ToolForKey(Key.R)?.Id);
		Assert.Equal(["SelectShapes", "Point", "Rect", "Circle", "Ellipse", "Text", "Template", "Polygon", "Polyline"], vm.ToolItems.Select(t => t.Tool.Id));
		Assert.True(vm.Palette.IsShapes);
		vm.SelectToolGroup(ToolGroups.Sprites);
		Assert.Equal(["Select", "Sprite", "Scatter", "ScatterArea", "SpriteLine", "EraseSprites"], vm.ToolItems.Select(t => t.Tool.Id));
		Assert.True(vm.Palette.IsObjects);

		// ---- draw: a filled water rectangle on the terrain, previewed live, Esc cancels, release commits
		tab.SelectLayer(ground);
		vm.SetToolCommand.Execute("DrawRect");
		Assert.Equal(ToolGroups.Draw, vm.ActiveToolGroup);
		vm.Palette.SelectTerrain(4); // water
		byte before = map.GetCorner(ground, 4, 4);
		window.MouseMove(Vertex(2, 2));
		window.MouseDown(Vertex(2, 2), MouseButton.Left);
		window.MouseMove(Vertex(6, 5));
		Assert.Equal(4, map.GetCorner(ground, 4, 4)); // painted while dragging
		Assert.True(canvas.ToolKey(Key.Escape, KeyModifiers.None));
		Assert.Equal(before, map.GetCorner(ground, 4, 4));
		window.MouseUp(Vertex(6, 5), MouseButton.Left);
		Assert.False(tab.Editor.Undo.CanUndo && tab.Editor.Undo.UndoName?.Contains("rectangle") == true);
		Drag(Vertex(2, 2), Vertex(6, 5));
		for (int y = 2; y <= 5; y++)
			for (int x = 2; x <= 6; x++)
				Assert.Equal(4, map.GetCorner(ground, x, y));
		Assert.Equal("Draw rectangle", tab.Editor.Undo.UndoName);
		Shot(window, "90_draw_rect");
		vm.UndoCommand.Execute(null);
		Assert.Equal(before, map.GetCorner(ground, 4, 4));

		// ---- outline ellipse and a line
		vm.SetToolCommand.Execute("DrawEllipse");
		Option("I.Filled").Bool = false;
		vm.BrushSize = 0;
		Drag(Vertex(2, 2), Vertex(10, 8));
		Assert.NotEqual(4, map.GetCorner(ground, 6, 5)); // hollow
		Assert.Equal(4, map.GetCorner(ground, 2, 5));    // the rim
		vm.SetToolCommand.Execute("DrawLine");
		Drag(Vertex(12, 2), Vertex(18, 2));
		Assert.All(Enumerable.Range(12, 7), x => Assert.Equal(4, map.GetCorner(ground, x, 2)));

		// ---- random tiles: a rectangle filled with variations from a 3-tile stamp
		var buildings = (TileLayer)map.Layers.Single(l => l.Name == "Buildings");
		tab.SelectLayer(buildings);
		await vm.Session!.Assets.EnsureAsync(["art/tiles/village.png"]);
		vm.Palette.Rebuild();
		vm.Palette.SelectedTileset = vm.Session.Project.Tileset("village");
		vm.Palette.TileSelection = new PixelRect(0, 0, 3, 1);
		vm.SetToolCommand.Execute("DrawRect");
		Option("I.Filled").Bool = true;
		Option("I.Dice").Bool = true;
		await Settle();
		Assert.Contains(vm.ToolOptions, o => o.Label == "Density %");
		var stamp = vm.Palette.StampFor(buildings)!;
		Drag(Cell(2, 10), Cell(9, 13));
		var painted = Enumerable.Range(2, 8).SelectMany(x => Enumerable.Range(10, 4).Select(y => map.GetTile(buildings, x, y))).ToList();
		Assert.All(painted, c => Assert.Contains(c, stamp.Cells));
		Assert.True(painted.Distinct().Count() > 1, "mixes the variations");
		Option("I.Dice").Bool = false;

		// ---- sprites: scatter a mix of two, never stacked; one undo step
		await View(10 * 16, 20 * 16);
		var props = (ObjectLayer)map.Layers.Single(l => l.Name == "Props");
		tab.SelectLayer(props);
		vm.SetToolCommand.Execute("Scatter");
		await Settle();
		var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SpriteList");
		Assert.True(vm.Palette.Sprites.Count >= 2);
		list.SelectedItems!.Clear();
		list.SelectedItems.Add(vm.Palette.Sprites[0]);
		list.SelectedItems.Add(vm.Palette.Sprites[1]);
		await Settle();
		Assert.Equal(2, vm.Palette.SpriteSet.Count);
		Assert.Equal("2 sprites, mixed", vm.Palette.SpriteSetText);
		var mix = vm.Palette.SpriteSet.Select(s => s.Path).ToHashSet();
		int count = props.Objects.Count;
		window.MouseMove(Cell(4, 22));
		window.MouseDown(Cell(4, 22), MouseButton.Left);
		for (int x = 5; x <= 16; x++)
			window.MouseMove(Cell(x, 22));
		window.MouseUp(Cell(16, 22), MouseButton.Left);
		var scattered = props.Objects.Skip(count).ToList();
		Assert.True(scattered.Count >= 6, $"scattered {scattered.Count}");
		Assert.All(scattered, o => Assert.Contains(o.Sprite!, mix));
		for (int i = 0; i < scattered.Count; i++)
			for (int j = i + 1; j < scattered.Count; j++)
				Assert.True(Dist((scattered[i].X, scattered[i].Y), (scattered[j].X, scattered[j].Y)) >= 20 - 1.5);
		Shot(window, "91_scatter");
		vm.UndoCommand.Execute(null);
		Assert.Equal(count, props.Objects.Count);
		vm.RedoCommand.Execute(null);
		Assert.Equal(count + scattered.Count, props.Objects.Count);

		// right-drag thins them out again
		window.MouseMove(Cell(4, 22));
		window.MouseDown(Cell(4, 22), MouseButton.Right);
		for (int x = 5; x <= 16; x++)
			window.MouseMove(Cell(x, 22));
		window.MouseUp(Cell(16, 22), MouseButton.Right);
		Assert.True(props.Objects.Count < count + scattered.Count);
		vm.UndoCommand.Execute(null);
		Assert.Equal(count + scattered.Count, props.Objects.Count);

		// ---- scatter in an area
		await View(34 * 16, 5 * 16);
		vm.SetToolCommand.Execute("ScatterArea");
		count = props.Objects.Count;
		Drag(Screen(30 * 16, 2 * 16), Screen(38 * 16, 8 * 16));
		var area = props.Objects.Skip(count).ToList();
		Assert.NotEmpty(area);
		Assert.All(area, o => Assert.True(o.X >= 30 * 16 - 1 && o.X <= 38 * 16 + 1 && o.Y >= 2 * 16 - 1 && o.Y <= 8 * 16 + 1));

		// ---- a line of sprites, 32 px apart
		await View(7 * 16, 26 * 16);
		vm.SetToolCommand.Execute("SpriteLine");
		vm.ToolOptions.Single(o => o.Label == "Spacing").Number = 32;
		count = props.Objects.Count;
		Drag(Screen(2 * 16, 26 * 16), Screen(12 * 16, 26 * 16));
		var row = props.Objects.Skip(count).ToList();
		Assert.Equal(6, row.Count); // 160 px / 32 + 1
		Assert.All(row, o => Assert.Equal(26 * 16, o.Y));

		// ---- the sprite eraser
		vm.SetToolCommand.Execute("EraseSprites");
		Drag(Screen(2 * 16, 26 * 16), Screen(12 * 16, 26 * 16));
		Assert.DoesNotContain(row, props.Objects.Contains);
		vm.UndoCommand.Execute(null);
		Assert.All(row, o => Assert.Contains(o, props.Objects));

		// ---- shapes: a polygon (click the first point to close) and a path (Enter finishes)
		await View(13 * 16, 6 * 16);
		var markers = (ObjectLayer)map.Layers.Single(l => l.Name == "Markers");
		tab.SelectLayer(markers);
		vm.SetToolCommand.Execute("Polygon");
		Assert.Equal(ToolGroups.Shapes, vm.ActiveToolGroup);
		int shapes = markers.Objects.Count;
		Click(Screen(64, 64));
		Click(Screen(160, 64));
		Click(Screen(160, 128));
		Click(Screen(96, 160));
		Shot(window, "92_polygon_drawing");
		Click(Screen(64, 64));
		var poly = markers.Objects.Last();
		Assert.Equal(shapes + 1, markers.Objects.Count);
		Assert.Equal(ObjectKind.Polygon, poly.Kind);
		Assert.Equal(4, poly.Points.Count);
		Assert.Equal((64f, 64f), (poly.X, poly.Y));
		Assert.Equal(new Vector2(96, 0), poly.Points[1]);
		Assert.Same(poly, tab.SelectedObject);

		vm.SetToolCommand.Execute("Polyline");
		Click(Screen(240, 64));
		Click(Screen(300, 100));
		Assert.True(canvas.ToolKey(Key.Back, KeyModifiers.None)); // takes the last point back
		Click(Screen(320, 64));
		Click(Screen(360, 120));
		Assert.True(canvas.ToolKey(Key.Enter, KeyModifiers.None));
		var path = markers.Objects.Last();
		Assert.Equal(ObjectKind.Polyline, path.Kind);
		Assert.Equal([new Vector2(0, 0), new Vector2(80, 0), new Vector2(120, 56)], path.Points);

		// drag a polygon point with Select
		vm.SetToolCommand.Execute("SelectShapes");
		tab.SelectedObject = poly;
		Drag(Screen(160, 128), Screen(192, 144));
		Assert.Equal(new Vector2(128, 80), poly.Points[2]);
		Assert.Equal("Reshape Polygon", tab.Editor.Undo.UndoName);
		Shot(window, "93_polygon_and_path");
		vm.UndoCommand.Execute(null);
		Assert.Equal(new Vector2(96, 64), poly.Points[2]);

		// the shapes are saved with the map
		await vm.SaveCommand.ExecuteAsync(null);
		var saved = MapFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", tab.Path)));
		var savedMarkers = saved.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Markers");
		Assert.Contains(savedMarkers.Objects, o => o.Kind == ObjectKind.Polygon && o.Points.Count == 4);
		Assert.Contains(savedMarkers.Objects, o => o.Kind == ObjectKind.Polyline && o.Points.Count == 3);
	}

	[AvaloniaFact]
	public async Task Select_is_the_default_and_never_paints()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-select-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var tab = vm.ActiveTab!;
		var map = tab.Map;
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		canvas.SetView(new Point(10 * 16, 8 * 16), 1.5);
		await Settle();
		Point Cell(int cx, int cy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(cx * 16 + 8, cy * 16 + 8)), window)!.Value;
		void Drag(Point from, Point to)
		{
			window.MouseMove(from);
			window.MouseDown(from, MouseButton.Left);
			window.MouseMove(to);
			window.MouseUp(to, MouseButton.Left);
		}
		bool Key(Key key, KeyModifiers mods = KeyModifiers.None) => canvas.ToolKey(key, mods);

		var buildings = (TileLayer)map.Layers.Single(l => l.Name == "Buildings");
		tab.SelectLayer(buildings);
		Assert.Equal("SelectCells", vm.Tool?.Id);
		var before = (uint[])buildings.Cells.Clone();

		// a click and a drag select, and change nothing
		window.MouseDown(Cell(3, 3), MouseButton.Left);
		window.MouseUp(Cell(3, 3), MouseButton.Left);
		Drag(Cell(8, 6), Cell(11, 8)); // part of the starter house
		Assert.Equal(before, buildings.Cells);
		Assert.Contains(vm.ToolOptions, o => o.Text == "4 × 3 cells");

		// copy makes the stamp; clear empties the cells (one undo step); paste puts them back
		var house = Enumerable.Range(8, 4).SelectMany(x => Enumerable.Range(6, 3).Select(y => map.GetTile(buildings, x, y))).ToList();
		Assert.Contains(house, c => c != 0);
		Assert.True(Key(Avalonia.Input.Key.C, KeyModifiers.Control));
		Assert.Equal("4 × 3", vm.Palette.StampText);
		Assert.True(Key(Avalonia.Input.Key.Delete));
		Assert.All(Enumerable.Range(8, 4), x => Assert.Equal(0u, map.GetTile(buildings, x, 7)));
		Assert.Equal("Clear selection", tab.Editor.Undo.UndoName);
		Assert.True(Key(Avalonia.Input.Key.V, KeyModifiers.Control));
		Assert.Equal(before, buildings.Cells);

		// Esc deselects; with nothing selected, Del is left to the editor
		Assert.True(Key(Avalonia.Input.Key.Escape));
		Assert.Contains(vm.ToolOptions, o => o.Text == "No selection");
		Assert.False(Key(Avalonia.Input.Key.Delete));

		// Esc in a paint tool goes back to Select
		vm.SetToolCommand.Execute("Brush");
		window.KeyPress(Avalonia.Input.Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
		await Settle();
		Assert.Equal("SelectCells", vm.Tool?.Id);
		Shot(window, "94_select_cells");
	}
}
