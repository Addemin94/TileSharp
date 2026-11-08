using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using TileSharp.Core.Collisions;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Objects: classes, rotation, ellipses, text, tile objects, several at once, arranging, copy and paste.</summary>
public class ObjectTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Red = new(220, 20, 20), Blue = new(20, 20, 220);

	[Fact]
	public void New_object_kinds_and_fields_are_saved()
	{
		var map = new MapDocument(8, 8);
		var layer = new ObjectLayer { Name = "Things", DrawOrder = DrawOrder.Manual };
		var text = map.NewObject(ObjectKind.Text, 10, 20);
		(text.Text, text.FontSize, text.TextColor, text.Bold, text.Align, text.Width, text.Height, text.Class) =
			("Welcome to\nthe village", 16, new Rgba(250, 200, 10), true, TextAlign.Center, 96, 32, "Sign");
		var ellipse = map.NewObject(ObjectKind.Ellipse, 4, 4);
		(ellipse.Width, ellipse.Height, ellipse.Rotation) = (40, 20, 30);
		var tile = map.NewObject(ObjectKind.Tile, 50, 60);
		(tile.Tileset, tile.Tile, tile.TilesWide, tile.TilesHigh, tile.Width, tile.Height, tile.Flip, tile.Rotation) = ("village", 17, 2, 3, 32, 48, true, 90);
		layer.Objects.AddRange([text, ellipse, tile]);
		map.Layers.Add(layer);
		var back = MapFile.Read(MapFile.Write(map));
		var ol = (ObjectLayer)back.Layers[0];
		Assert.Equal(DrawOrder.Manual, ol.DrawOrder);
		for (int i = 0; i < 3; i++)
			Assert.True(layer.Objects[i].SameAs(ol.Objects[i]), layer.Objects[i].Kind.ToString());
		Assert.Equal(MapFile.Write(map), MapFile.Write(back));
		Assert.Equal("Sign", ol.Objects[0].Label == "Sign" ? "Sign" : ol.Objects[0].Class);
	}

	static (MapDocument map, Project project, AssetCache assets, ObjectLayer layer) Scene()
	{
		var project = new Project();
		project.Tilesets.Add(new Tileset { Id = "t", Name = "T", Image = "t.png", TileWidth = 8, TileHeight = 8 });
		var assets = new AssetCache();
		// a 2 x 2 tile sheet: red, blue / blue, red
		var sheet = new Image32(16, 16);
		for (int y = 0; y < 16; y++)
			for (int x = 0; x < 16; x++)
				sheet.Set(x, y, (x < 8) == (y < 8) ? Red : Blue);
		assets.Set("t.png", sheet);
		var bar = new Image32(16, 4);
		bar.Fill(Red);
		assets.Set("bar.png", bar);
		var map = new MapDocument(8, 8) { TileSize = 8 };
		var layer = new ObjectLayer();
		map.Layers.Add(layer);
		return (map, project, assets, layer);
	}

	[Fact]
	public void Tile_objects_and_turned_sprites_render_and_block()
	{
		var (map, project, assets, layer) = Scene();
		// a 2 x 2 block of tiles as one object, at its bottom centre (32, 32), stretched to twice its size
		var block = map.NewObject(ObjectKind.Tile, 32, 32);
		(block.Tileset, block.Tile, block.TilesWide, block.TilesHigh, block.Width, block.Height) = ("t", 0, 2, 2, 32, 32);
		layer.Objects.Add(block);
		var img = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { IncludeObjects = true });
		Assert.Equal(Red, img.Get(20, 4));   // top-left quarter of the block
		Assert.Equal(Blue, img.Get(44, 4));  // top-right quarter
		Assert.Equal(Red, img.Get(44, 28));

		// a 16 x 4 bar turned 90° clockwise round its bottom centre: its top now faces right, so it spans x 32..36, y 24..40
		layer.Objects.Clear();
		var bar = map.NewObject(ObjectKind.Sprite, 32, 32);
		bar.Sprite = "bar.png";
		bar.Rotation = 90;
		layer.Objects.Add(bar);
		img = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { IncludeObjects = true });
		Assert.Equal(Red, img.Get(33, 26));  // the bar now reaches along y
		Assert.Equal(Red, img.Get(33, 38));
		Assert.NotEqual(Red, img.Get(24, 30)); // and no longer along x
		// it blocks where it's drawn, turned
		project.SpriteCollisions["bar.png"] = Collision.Solid;
		var cm = CollisionMap.Build(map, project, assets, 4);
		Assert.True(cm[(int)(33 / cm.Step), (int)(26 / cm.Step)]);
		Assert.False(cm[(int)(24 / cm.Step), (int)(30 / cm.Step)]);
		// and it's hit (and bounded) turned
		Assert.True(ObjectEditing.Contains(map, bar, 33, 26, _ => (16, 4)));
		Assert.False(ObjectEditing.Contains(map, bar, 24, 30, _ => (16, 4)));
		var (_, _, bw, bh) = ObjectEditing.Bounds(bar, _ => (16, 4));
		Assert.Equal((4, 16), ((int)Math.Round(bw), (int)Math.Round(bh)));
	}

	[Fact]
	public void Exports_carry_classes_rotation_text_and_tile_objects()
	{
		var (map, project, assets, layer) = Scene();
		var tile = map.NewObject(ObjectKind.Tile, 16, 16);
		(tile.Tileset, tile.Tile, tile.Width, tile.Height, tile.Class) = ("t", 3, 8, 8, "Chest");
		var block = map.NewObject(ObjectKind.Tile, 40, 40);
		(block.Tileset, block.Tile, block.TilesWide, block.TilesHigh, block.Width, block.Height) = ("t", 0, 2, 2, 16, 16);
		var text = map.NewObject(ObjectKind.Text, 0, 0);
		(text.Text, text.Width, text.Height) = ("Hello", 40, 10);
		var ellipse = map.NewObject(ObjectKind.Ellipse, 4, 4);
		(ellipse.Width, ellipse.Height, ellipse.Rotation) = (10, 6, 45);
		layer.Objects.AddRange([tile, block, text, ellipse]);
		var json = Encoding.UTF8.GetString(Exporter.WriteJson(map, project, assets));
		Assert.Contains("\"class\": \"Chest\"", json);
		Assert.Contains("\"gid\": 4", json); // tileset "t" starts at gid 1
		Assert.Contains("\"text\": \"Hello\"", json);
		Assert.Contains("\"rotation\": 45", json);
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("export/m.tmj", map, project, assets, new MapRenderer(map, project, assets)).First().Data);
		Assert.Contains("\"type\": \"Chest\"", tiled);
		Assert.Contains("\"ellipse\": true", tiled);
		Assert.Contains("\"pixelsize\"", tiled);
		// a 2 x 2 block is four tile objects in Tiled
		Assert.Equal(1 + 4, System.Text.RegularExpressions.Regex.Matches(tiled, "\"gid\"").Count);
	}

	[Fact]
	public void Arranging_reordering_and_clipboard()
	{
		var map = new MapDocument(16, 16);
		var layer = new ObjectLayer();
		map.Layers.Add(layer);
		MapObject Box(float x, float y)
		{
			var o = map.NewObject(ObjectKind.Rect, x, y);
			(o.Width, o.Height) = (10, 10);
			layer.Objects.Add(o);
			return o;
		}
		var a = Box(0, 0);
		var b = Box(30, 5);
		var c = Box(100, 50);
		var all = new[] { a, b, c };
		(int, int) Size(string _) => (16, 16);

		ObjectArrange.Align(all, AlignMode.Right, Size)!.Undo();
		Assert.Equal(0, a.X); // undo puts them back
		var align = ObjectArrange.Align(all, AlignMode.Right, Size)!;
		Assert.All(all, o => Assert.Equal(100, o.X));
		align.Undo();
		ObjectArrange.Distribute(all, horizontal: true, Size);
		Assert.Equal(50, b.X); // halfway between 0 and 100
		ObjectArrange.Align(all, AlignMode.Top, Size);
		Assert.All(all, o => Assert.Equal(0, o.Y));

		var front = new ReorderObjectsCommand(layer, new HashSet<MapObject> { a }, "front");
		front.Do();
		Assert.Same(a, layer.Objects[^1]);
		front.Undo();
		Assert.Same(a, layer.Objects[0]);
		var lower = new ReorderObjectsCommand(layer, new HashSet<MapObject> { c }, "lower");
		lower.Do();
		Assert.Equal([a, c, b], layer.Objects);

		// copied as text, pasted with new ids round a point
		var text = ObjectClipboard.Write([a, b]);
		var read = ObjectClipboard.Read(text);
		Assert.Equal(2, read.Count);
		Assert.Empty(ObjectClipboard.Read("hello"));
		int next = map.NextObjectId;
		var placed = ObjectClipboard.Place(map, read, Size, 200, 200);
		Assert.Equal([next, next + 1], placed.Select(o => o.Id));
		var (x0, y0, _, _) = ObjectEditing.Bounds(placed[0], Size);
		var (x1, y1, w1, h1) = ObjectEditing.Bounds(placed[1], Size);
		Assert.Equal(200, (Math.Min(x0, x1) + Math.Max(x0 + 10, x1 + w1)) / 2, 0.6);
	}

	[AvaloniaFact]
	public async Task Select_several_move_turn_copy_paste_and_place_tiles()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-objects-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		async Task Settle()
		{
			for (int i = 0; i < 8; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var tab = vm.ActiveTab!;
		var props = tab.Map.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Props");
		tab.SelectLayer(props);
		vm.SetToolCommand.Execute("Select");
		await Settle();
		var canvas = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TileSharp.Controls.MapCanvas>().First();

		// a box round three trees selects them all
		var trees = props.Objects.Where(o => o.Sprite?.Contains("tree") == true).OrderBy(o => o.X).Take(3).ToList();
		double x0 = trees.Min(o => o.X) - 40, y0 = trees.Min(o => o.Y) - 60, x1 = trees.Max(o => o.X) + 40, y1 = trees.Max(o => o.Y) + 4;
		canvas.SetView(new Point((x0 + x1) / 2, (y0 + y1) / 2), 2);
		await Settle();
		Point Screen(double wx, double wy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(wx, wy)), window)!.Value;
		// from the bottom-right corner: the top-left one is under the tool options
		window.MouseDown(Screen(x1, y1), MouseButton.Left);
		window.MouseMove(Screen((x0 + x1) / 2, (y0 + y1) / 2));
		window.MouseMove(Screen(x0, y0));
		window.MouseUp(Screen(x0, y0), MouseButton.Left);
		await Settle();
		var selected = tab.SelectedObjects.ToList();
		Assert.True(selected.Count >= 3, $"selected {selected.Count}");
		Assert.NotNull(tab.SelectionInspector);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "180_objects_selected.png"));

		// dragging one moves them all, as one undo step
		var before = selected.Select(o => (o.X, o.Y)).ToList();
		var grab = selected[0];
		float gx = grab.X, gy = grab.Y;
		window.MouseDown(Screen(gx, gy - 6), MouseButton.Left);
		window.MouseMove(Screen(gx + 10, gy - 6));
		window.MouseMove(Screen(gx + 32, gy + 10));
		window.MouseUp(Screen(gx + 32, gy + 10), MouseButton.Left);
		await Settle();
		Assert.All(selected.Zip(before), p =>
		{
			Assert.Equal(p.Second.X + 32, p.First.X, 0.01);
			Assert.Equal(p.Second.Y + 16, p.First.Y, 0.01);
		});
		vm.UndoCommand.Execute(null);
		Assert.All(selected.Zip(before), p => Assert.Equal(p.Second, (p.First.X, p.First.Y)));

		// arrows nudge; the inspector turns them all
		window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
		Assert.Equal(before[0].X + 16, selected[0].X);
		tab.SelectionInspector!.Rotation = "45";
		Assert.All(selected, o => Assert.Equal(45, o.Rotation));

		// copy, then paste at the pointer: new objects, selected
		int count = props.Objects.Count;
		window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
		window.MouseMove(Screen(x1 + 100, y1));
		window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
		await Settle();
		Assert.Equal(count + selected.Count, props.Objects.Count);
		Assert.All(tab.SelectedObjects, o => Assert.DoesNotContain(o, selected));
		window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, null);
		await Settle();
		Assert.Equal(count + 2 * selected.Count, props.Objects.Count);
		window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
		Assert.Equal(count + selected.Count, props.Objects.Count);

		// one object: the round handle turns it
		var one = selected[0];
		tab.SelectObjects([one]);
		tab.EditObject(one, "reset", o => o.Rotation = 0);
		await Settle();
		var handle = TileSharp.Plugins.ObjectToolBase.RotateHandle(one, tab.Session.SpriteSize, canvas.Zoom);
		window.MouseDown(Screen(handle.X, handle.Y), MouseButton.Left);
		// to the right of the anchor, level with it: a quarter turn
		window.MouseMove(Screen(one.X + 30, one.Y - 1));
		window.MouseMove(Screen(one.X + 60, one.Y));
		window.MouseUp(Screen(one.X + 60, one.Y), MouseButton.Left);
		await Settle();
		Assert.InRange(one.Rotation, 85, 95);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "181_object_turned.png"));

		// tiles as objects: a 2 x 2 block from the village tileset, placed with one click
		vm.Palette.PlaceTiles = true;
		vm.Palette.ObjectTileset = vm.Palette.GridTilesets.First();
		vm.Palette.ObjectTileSelection = new PixelRect(0, 0, 2, 2);
		vm.SetToolCommand.Execute("Sprite");
		await Settle();
		count = props.Objects.Count;
		// an empty spot near the view's centre (a click on a sprite would select it instead)
		var spot = Enumerable.Range(0, 400).Select(i => new Point(canvas.Center.X + (i % 20 - 10) * 8, canvas.Center.Y + (i / 20 - 10) * 8))
			.First(p => ObjectEditing.HitTest(tab.Map, [props], p.X, p.Y, tab.Session.SpriteSize) == null
			            && ObjectEditing.HitTest(tab.Map, [props], p.X, p.Y - 20, tab.Session.SpriteSize) == null);
		window.MouseMove(Screen(spot.X, spot.Y));
		window.MouseDown(Screen(spot.X, spot.Y), MouseButton.Left);
		window.MouseUp(Screen(spot.X, spot.Y), MouseButton.Left);
		await Settle();
		var placed = props.Objects[^1];
		Assert.Equal(count + 1, props.Objects.Count);
		Assert.Equal((ObjectKind.Tile, 2, 2, 32f, 32f), (placed.Kind, placed.TilesWide, placed.TilesHigh, placed.Width, placed.Height));
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "182_tile_object.png"));

		// text and ellipse shapes
		var markers = tab.Map.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Markers");
		tab.SelectLayer(markers);
		vm.SetToolCommand.Execute("Text");
		await Settle();
		window.MouseMove(Screen(spot.X - 40, spot.Y + 30));
		window.MouseDown(Screen(spot.X - 40, spot.Y + 30), MouseButton.Left);
		window.MouseMove(Screen(spot.X + 20, spot.Y + 45));
		window.MouseUp(Screen(spot.X + 40, spot.Y + 50), MouseButton.Left);
		await Settle();
		Assert.Equal(ObjectKind.Text, tab.SelectedObject?.Kind);
		tab.ObjectInspector!.Text = "Village gate";
		Assert.Equal("Village gate", markers.Objects[^1].Text);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "183_text_object.png"));
	}
}
