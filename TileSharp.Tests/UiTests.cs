using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

[assembly: AvaloniaTestApplication(typeof(TileSharp.Tests.TestAppBuilder))]

namespace TileSharp.Tests;

public class TestAppBuilder
{
	public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
		.UseSkia()
		.WithInterFont()
		.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Drives the real editor UI headlessly (with real Skia rendering) on a throwaway copy of
/// the Survivor RPG project, and saves screenshots to TILESHARP_SHOTS (default /tmp/tilesharp-shots).
/// </summary>
public class UiTests
{
	const string Game = "/home/adde/survivor-rpg";
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	static UiTests() => Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");

	static string CopyProject()
	{
		var dir = Path.Combine(Path.GetTempPath(), "tilesharp-ws-" + Guid.NewGuid().ToString("N")[..8]);
		void Copy(string rel)
		{
			var src = Path.Combine(Game, rel);
			if (File.Exists(src))
			{
				Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, rel))!);
				File.Copy(src, Path.Combine(dir, rel));
				return;
			}
			foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
			{
				var dst = Path.Combine(dir, rel, Path.GetRelativePath(src, f));
				Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
				File.Copy(f, dst);
			}
		}
		Copy(Project.FileName);
		Copy("maps");
		Copy("assets/sprites/env");
		// a small tileset: 4 x 2 tiles of 16 px in different colours, with a dark border
		var tiles = new Image32(64, 32);
		for (int y = 0; y < 32; y++)
			for (int x = 0; x < 64; x++)
			{
				int t = y / 16 * 4 + x / 16;
				bool border = x % 16 == 0 || y % 16 == 0;
				tiles.Set(x, y, border ? new Rgba(40, 30, 20) : new Rgba((byte)(120 + t * 15), (byte)(90 + t * 10), 60));
			}
		Directory.CreateDirectory(Path.Combine(dir, "art"));
		File.WriteAllBytes(Path.Combine(dir, "art/bricks.png"), Png.Encode(tiles));
		return dir;
	}

	static void Shot(Avalonia.Controls.Window w, string name)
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
		for (int i = 0; i < 5; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	[AvaloniaFact]
	public void Welcome_screen()
	{
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1400, Height = 850 };
		window.Show();
		Shot(window, "00_welcome");
		Assert.False(vm.HasProject);
		window.Close();
	}

	[AvaloniaFact]
	public async Task Edit_layers_tiles_and_objects_then_save_and_export()
	{
		if (!File.Exists(Path.Combine(Game, Project.FileName)))
			return; // dev machine only
		var ws = CopyProject();
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.OpenWorkspaceAsync(Workspace.FromPath(ws), "verdant_wilds.tsmap");
		await Settle();
		var tab = vm.ActiveTab!;
		var map = tab.Map;
		Assert.Equal("Verdant Wilds", map.Name);
		Assert.Equal(["Markers", "Props", "Terrain", "Background"], tab.Layers.Select(l => l.Name));
		Assert.Equal("Terrain", tab.SelectedLayer!.Name);
		int props = map.LayersOf<ObjectLayer>().First(l => l.Name == "Props").Objects.Count;
		Shot(window, "01_open");

		// every menu and flyout opens without throwing (a recent project makes the Recent submenu non-empty)
		vm.RecentProjects.Add(ws);
		foreach (var button in window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Where(b => b.Flyout != null).ToList())
		{
			button.Flyout!.ShowAt(button);
			Dispatcher.UIThread.RunJobs();
			if (button.Flyout is Avalonia.Controls.MenuFlyout menu)
				foreach (var item in menu.Items.OfType<Avalonia.Controls.MenuItem>().Where(i => i.ItemCount > 0))
				{
					item.Open();
					Dispatcher.UIThread.RunJobs();
					item.Close();
				}
			button.Flyout.Hide();
			Dispatcher.UIThread.RunJobs();
		}

		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		Point Screen(double wx, double wy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(wx, wy)), window)!.Value;

		// ---- terrain: paint water straight across the left/right seam in one drag
		canvas.SetView(new Point(0, 1280), 3);
		vm.SetToolCommand.Execute("Brush");
		vm.Palette.SelectedTerrain = vm.Palette.Terrains.First(t => t.Name == "Water");
		vm.BrushSize = 2;
		window.MouseMove(Screen(-60, 1280));
		window.MouseDown(Screen(-60, 1280), MouseButton.Left);
		for (int x = -60; x <= 60; x += 8)
			window.MouseMove(Screen(x, 1280 + x / 4.0));
		window.MouseUp(Screen(60, 1295), MouseButton.Left);
		var terrain = (TerrainLayer)tab.SelectedLayer.Layer;
		byte water = vm.Palette.Terrains.First(t => t.Name == "Water").Value;
		Assert.Equal(water, map.GetCorner(terrain, -3, 80)); // left of the seam (stored at the right edge)
		Assert.Equal(water, map.GetCorner(terrain, 3, 80));  // right of the seam
		Assert.True(vm.CanUndo);
		Shot(window, "02_terrain_across_seam");

		// ---- objects: place a well just left of the seam on the Props layer
		tab.SelectLayer(map.Layers.First(l => l.Name == "Props"));
		vm.SetToolCommand.Execute("Sprite");
		await Settle();
		vm.Palette.SelectedSprite = vm.Palette.Sprites.First(p => p.Name == "well");
		var propsLayer = (ObjectLayer)tab.ActiveLayer!;
		int spotY = Enumerable.Range(0, 80).Select(i => 1200 + i * 4)
			.First(y => ObjectEditing.HitTest(map, [propsLayer], -6, y, vm.Session!.Assets.Size) == null);
		window.MouseMove(Screen(-6, spotY));
		window.MouseDown(Screen(-6, spotY), MouseButton.Left);
		window.MouseUp(Screen(-6, spotY), MouseButton.Left);
		Assert.Equal(props + 1, propsLayer.Objects.Count);
		var well = propsLayer.Objects[^1];
		Assert.Equal(("assets/sprites/env/well.png", 2554f, (float)spotY), (well.Sprite, well.X, well.Y)); // stored inside the map
		Assert.Same(well, tab.SelectedObject);
		Shot(window, "03_sprite_selected");

		// ---- custom property on the well, through the inspector
		tab.ObjectInspector!.Name = "Wishing well";
		tab.ObjectInspector.Properties.AddCommand.Execute(null);
		tab.ObjectInspector.Properties.Rows[0].Name = "coins";
		tab.ObjectInspector.Properties.Rows[0].TypeChoice = tab.ObjectInspector.Properties.TypeChoices.First(c => c.Type == PropertyType.Int);
		tab.ObjectInspector.Properties.Rows[0].Value = "12";
		Assert.Equal("12", well.Properties.Get("coins"));
		Shot(window, "04_custom_property");

		// ---- a circle on the Markers layer
		tab.SelectLayer(map.Layers.First(l => l.Name == "Markers"));
		vm.SetToolCommand.Execute("Circle");
		window.MouseDown(Screen(40, 1240), MouseButton.Left);
		window.MouseMove(Screen(70, 1240));
		window.MouseUp(Screen(70, 1240), MouseButton.Left);
		var circle = map.LayersOf<ObjectLayer>().First(l => l.Name == "Markers").Objects[^1];
		Assert.Equal((ObjectKind.Circle, 30f), (circle.Kind, circle.Radius));

		// ---- tiles: add a tileset to the project, a tile layer, and stamp a 2x2 block across the seam
		var project = vm.Session!.Project;
		project.Tilesets.Add(new Tileset { Id = "bricks", Name = "Bricks", Image = "art/bricks.png", TileWidth = 16, TileHeight = 16 });
		vm.Session.MarkChanged();
		tab.SelectLayer(map.Layers.First(l => l.Name == "Terrain"));
		vm.AddLayerCommand.Execute("tiles");
		var tiles = (TileLayer)tab.ActiveLayer!;
		Assert.Equal(map.Layers.IndexOf(terrain) + 1, map.Layers.IndexOf(tiles)); // right above the terrain
		await vm.Session.Assets.EnsureAsync(["art/bricks.png"]);
		vm.Palette.Rebuild();
		vm.Palette.SelectedTileset = vm.Palette.Tilesets.First(t => t.Id == "bricks");
		vm.Palette.TileSelection = new PixelRect(1, 0, 2, 2);
		Assert.Equal("2 × 2", vm.Palette.StampText);
		vm.SetToolCommand.Execute("Brush");
		window.MouseMove(Screen(-8, 1320));
		window.MouseDown(Screen(-8, 1320), MouseButton.Left);
		window.MouseUp(Screen(-8, 1320), MouseButton.Left);
		Assert.Equal(TileLayer.Make(0, 1), map.GetTile(tiles, -1, 82)); // top-left of the stamp, left of the seam
		Assert.Equal(TileLayer.Make(0, 6), map.GetTile(tiles, 0, 83));
		window.MouseMove(Screen(30, 1360));
		Shot(window, "05_tiles");

		// ---- layer panel: hide the background picture, then show it again (both undoable)
		var bg = tab.Layers.First(l => l.Name == "Background");
		bg.ToggleVisibleCommand.Execute(null);
		Assert.False(bg.Layer.Visible);
		Shot(window, "06_background_hidden");
		vm.UndoCommand.Execute(null);
		Assert.True(bg.Layer.Visible);

		// ---- wrap X off: hard edge on the left and right
		tab.MapInspector.WrapX = false;
		Assert.False(map.WrapX);
		canvas.SetView(new Point(0, 1280), 2);
		Shot(window, "07_wrapx_off");
		tab.MapInspector.WrapX = true;

		// ---- dialogs
		vm.ShowSettingsCommand.Execute("Terrain sets");
		await Settle();
		Shot(window, "08_settings_terrain");
		var settings = (SettingsViewModel)vm.Dialogs[^1];
		settings.SelectedPage = "Tilesets";
		await Settle();
		Shot(window, "09_settings_tilesets");
		settings.SelectedPage = "Export profiles";
		await Settle();
		Shot(window, "10_settings_export");
		await settings.DoneCommand.ExecuteAsync(null);
		Assert.True(File.Exists(Path.Combine(ws, Project.FileName)));
		Assert.Contains("bricks", File.ReadAllText(Path.Combine(ws, Project.FileName)));
		vm.NewMapCommand.Execute(null);
		await Settle();
		Shot(window, "11_new_map");
		vm.CancelDialog();

		// ---- save and export with the project's profile
		canvas.FitMap();
		Shot(window, "12_fit");
		await vm.SaveCommand.ExecuteAsync(null);
		Assert.False(tab.IsDirty);
		Assert.Equal("Survivor RPG", vm.SelectedProfile!.Name);
		await vm.ExportCommand.ExecuteAsync(null);
		var ground = Png.Decode(File.ReadAllBytes(Path.Combine(ws, "assets/maps/verdant_wilds/ground.png")));
		Assert.Equal(2560, ground.Width);
		var left = ground.Get(2, 1280);
		var right = ground.Get(2557, 1280);
		Assert.True(left.B > left.R && right.B > right.R, $"exported water at both edges ({left}, {right})");
		using (var layout = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(ws, "assets/maps/verdant_wilds/layout.json"))))
		{
			var objects = layout.RootElement.GetProperty("layers").EnumerateArray()
				.Where(l => l.GetProperty("type").GetString() == "objects")
				.SelectMany(l => l.GetProperty("objects").EnumerateArray()).ToList();
			var exportedWell = objects.Single(o => o.GetProperty("name").GetString() == "Wishing well");
			Assert.Equal(12, exportedWell.GetProperty("properties").GetProperty("coins").GetInt32());
			Assert.Contains(objects, o => o.GetProperty("name").GetString() == "start");
		}
		Assert.True(File.Exists(Path.Combine(ws, "assets/maps/verdant_wilds/overview.png")));
		var saved = MapFile.Read(File.ReadAllBytes(Path.Combine(ws, "maps/verdant_wilds.tsmap")));
		Assert.Equal(5, saved.Layers.Count);
		Shot(window, "13_exported");

		// ---- undo everything
		while (vm.CanUndo)
			vm.UndoCommand.Execute(null);
		Assert.Equal(props, propsLayer.Objects.Count);
		Assert.Equal(4, map.Layers.Count);
		Assert.All(terrain.Corners, c => Assert.Equal(0, c));
		window.Close();
		Directory.Delete(ws, true);
	}

	[AvaloniaFact]
	public async Task Pixel_editor_creates_draws_and_updates_maps_live()
	{
		if (!File.Exists(Path.Combine(Game, Project.FileName)))
			return; // dev machine only
		var ws = CopyProject();
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.OpenWorkspaceAsync(Workspace.FromPath(ws), "verdant_wilds.tsmap");
		await Settle();
		var pixel = window.GetVisualDescendants().OfType<PixelCanvas>().First();
		Point Screen(double x, double y) => pixel.TranslatePoint(pixel.ImageToScreen(new Point(x + 0.5, y + 0.5)), window)!.Value;
		var red = new Rgba(228, 59, 68);

		// ---- a new sprite in the env library
		vm.NewImageCommand.Execute("sprite");
		var dialog = (NewImageDialogViewModel)vm.Dialogs[^1];
		dialog.Name = "barrel";
		dialog.Width = 12;
		dialog.Height = 16;
		Assert.Equal("assets/sprites/env/barrel.png", dialog.PathPreview);
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var sprite = vm.ActiveImage!;
		Assert.Equal((12, 16), (sprite.Width, sprite.Height));
		Assert.True(File.Exists(Path.Combine(ws, "assets/sprites/env/barrel.png")));

		// the pointer is the default, so a click doesn't paint; Esc in a paint tool comes back to it
		Assert.Equal(PixelTool.Pointer, vm.Pixel.Tool);
		var untouched = (byte[])sprite.Doc.Image.Pixels.Clone();
		window.MouseMove(Screen(3, 3));
		window.MouseDown(Screen(3, 3), MouseButton.Left);
		window.MouseUp(Screen(3, 3), MouseButton.Left);
		Assert.Equal(untouched, sprite.Doc.Image.Pixels);
		Assert.False(sprite.Undo.CanUndo);
		vm.Pixel.Tool = PixelTool.Pencil;
		window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
		Assert.Equal(PixelTool.Pointer, vm.Pixel.Tool);

		// pencil stroke with mirror on: drawn on the left, mirrored on the right
		vm.Pixel.Primary = red;
		vm.Pixel.MirrorX = true;
		vm.Pixel.Tool = PixelTool.Pencil;
		window.MouseMove(Screen(1, 2));
		window.MouseDown(Screen(1, 2), MouseButton.Left);
		window.MouseMove(Screen(1, 8));
		window.MouseUp(Screen(1, 8), MouseButton.Left);
		Assert.Equal(red, sprite.Doc.Image.Get(1, 5));
		Assert.Equal(red, sprite.Doc.Image.Get(10, 5)); // mirror of x = 1 in a 12 px image

		// Mirror Y copies top to bottom; with both on, one dot lands in all four corners
		var green = new Rgba(99, 199, 77);
		vm.Pixel.Primary = green;
		vm.Pixel.MirrorX = false;
		vm.Pixel.MirrorY = true;
		window.MouseMove(Screen(4, 1));
		window.MouseDown(Screen(4, 1), MouseButton.Left);
		window.MouseUp(Screen(4, 1), MouseButton.Left);
		Assert.Equal(green, sprite.Doc.Image.Get(4, 1));
		Assert.Equal(green, sprite.Doc.Image.Get(4, 14)); // mirror of y = 1 in a 16 px image
		Assert.NotEqual(green, sprite.Doc.Image.Get(7, 1));
		vm.Pixel.MirrorX = true;
		window.MouseMove(Screen(2, 3));
		window.MouseDown(Screen(2, 3), MouseButton.Left);
		window.MouseUp(Screen(2, 3), MouseButton.Left);
		Assert.All(new[] { (2, 3), (9, 3), (2, 12), (9, 12) }, p => Assert.Equal(green, sprite.Doc.Image.Get(p.Item1, p.Item2)));
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		Assert.Equal(0, sprite.Doc.Image.Get(4, 14).A);
		vm.Pixel.Primary = red;
		vm.Pixel.MirrorX = false;
		vm.Pixel.MirrorY = false;

		// a reference picture behind the pixels: shown, never part of the image
		var reference = new Image32(40, 30);
		for (int i = 0; i < 40 * 30; i++)
			reference.Set(i % 40, i / 40, new Rgba(40, 90, (byte)(i % 40 * 6), 255));
		var before = (byte[])sprite.Doc.Image.Pixels.Clone();
		await sprite.SetReferenceAsync("sketch.png", Png.Encode(reference));
		Assert.True(sprite.HasReference);
		sprite.ReferencePercent = 70;
		sprite.ReferenceScale = 150;
		sprite.ReferenceX = 3;
		sprite.ReferenceY = -2;
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "125_pixel_reference.png"));
		Assert.Equal(before, sprite.Doc.Image.Pixels);

		// remembered per image, in a dot folder asset lists never see: opening the image again brings it back
		await sprite.SaveReferenceAsync();
		Assert.True(File.Exists(Path.Combine(ws, ".tilesharp", "references", "references.json")));
		var again = new ImageTabViewModel(vm, vm.Session!, sprite.Path, Png.Decode(Png.Encode(sprite.Doc.Image)));
		await again.LoadReferenceAsync();
		Assert.True(again.HasReference);
		Assert.Equal(("sketch.png", 70.0, 150.0, 3.0, -2.0), (again.ReferenceName, again.ReferencePercent, again.ReferenceScale, again.ReferenceX, again.ReferenceY));
		again.ResetReferencePlacementCommand.Execute(null);
		Assert.Equal((100.0, 0.0, 0.0), (again.ReferenceScale, again.ReferenceX, again.ReferenceY));
		Assert.Equal(new PixelSize(40, 30), again.Reference!.PixelSize);
		Assert.DoesNotContain(await vm.Session!.Workspace.FindFilesAsync(".png"), p => p.Contains("references"));

		// on the canvas, Ctrl+drag moves it and Ctrl+wheel zooms it; neither paints nor zooms the canvas
		var unpainted = (byte[])sprite.Doc.Image.Pixels.Clone();
		double canvasZoom = pixel.Zoom, refX = sprite.ReferenceX, refY = sprite.ReferenceY, refScale = sprite.ReferenceScale;
		window.MouseMove(Screen(5, 5), RawInputModifiers.Control);
		window.MouseDown(Screen(5, 5), MouseButton.Left, RawInputModifiers.Control);
		window.MouseMove(Screen(7, 6), RawInputModifiers.Control);
		window.MouseUp(Screen(7, 6), MouseButton.Left, RawInputModifiers.Control);
		Assert.Equal((refX + 2, refY + 1), (sprite.ReferenceX, sprite.ReferenceY));
		window.MouseWheel(Screen(7, 6), new Vector(0, 1), RawInputModifiers.Control);
		Assert.True(sprite.ReferenceScale > refScale);
		Assert.Equal(canvasZoom, pixel.Zoom);
		Assert.Equal(unpainted, sprite.Doc.Image.Pixels);

		// the picker takes the reference's colour where nothing is drawn, the drawn pixel elsewhere
		var plain = new Image32(40, 30);
		var sky = new Rgba(120, 180, 230);
		for (int i = 0; i < 40 * 30; i++)
			plain.Set(i % 40, i / 40, sky);
		await sprite.SetReferenceAsync("sky.png", Png.Encode(plain)); // fitted: rows 3.5 to 12.5 of the 16
		sprite.ReferencePercent = 30;
		var keepTool = vm.Pixel.Tool;
		vm.Pixel.Tool = PixelTool.Picker;
		void Pick(int x, int y)
		{
			window.MouseMove(Screen(x, y));
			window.MouseDown(Screen(x, y), MouseButton.Left);
			window.MouseUp(Screen(x, y), MouseButton.Left);
		}
		Pick(6, 8);
		Assert.Equal(sky, vm.Pixel.Primary); // its own colour, not faded
		Pick(1, 5);
		Assert.Equal(red, vm.Pixel.Primary);
		Pick(6, 0);
		Assert.Equal(0, vm.Pixel.Primary.A); // no reference there: the empty pixel
		sprite.ShowReference = false;
		Pick(6, 8);
		Assert.Equal(0, vm.Pixel.Primary.A);
		vm.Pixel.Tool = keepTool;
		vm.Pixel.Primary = red;

		// removing it forgets it
		await sprite.ClearReferenceCommand.ExecuteAsync(null);
		Assert.False(sprite.HasReference);
		var gone = new ImageTabViewModel(vm, vm.Session!, sprite.Path, Png.Decode(Png.Encode(sprite.Doc.Image)));
		await gone.LoadReferenceAsync();
		Assert.False(gone.HasReference);
		Assert.Empty(Directory.GetFiles(Path.Combine(ws, ".tilesharp", "references"), "*.png"));

		// filled rectangle with the secondary colour (right button)
		vm.Pixel.Secondary = new Rgba(254, 174, 52);
		vm.Pixel.Tool = PixelTool.Rect;
		vm.Pixel.FillShapes = true;
		window.MouseDown(Screen(3, 10), MouseButton.Right);
		window.MouseMove(Screen(8, 14));
		window.MouseUp(Screen(8, 14), MouseButton.Right);
		Assert.Equal(new Rgba(254, 174, 52), sprite.Doc.Image.Get(5, 12));
		Assert.Equal(2, sprite.Undo.CanUndo ? 2 : 0);
		// strokes are live: maps and palettes see the edited pixels before saving
		Assert.Equal(red, vm.Session!.Assets.Image("assets/sprites/env/barrel.png")!.Get(1, 5));
		Shot(window, "20_pixel_sprite");

		await vm.SaveCommand.ExecuteAsync(null);
		Assert.False(sprite.IsDirty);
		Assert.Equal(red, Png.Decode(File.ReadAllBytes(Path.Combine(ws, "assets/sprites/env/barrel.png"))).Get(10, 5));

		// ---- a new tileset; seamless strokes wrap inside the focused tile
		vm.NewImageCommand.Execute("tileset");
		var tsDialog = (NewImageDialogViewModel)vm.Dialogs[^1];
		tsDialog.Name = "Walls";
		tsDialog.TileWidth = tsDialog.TileHeight = 16;
		tsDialog.Columns = 4;
		tsDialog.Rows = 2;
		await tsDialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var tiles = vm.ActiveImage!;
		Assert.True(tiles.IsTileset);
		Assert.Equal("tilesets/walls.png", tiles.Path);
		Assert.Contains(vm.Session.Project.Tilesets, t => t.Image == "tilesets/walls.png");
		Assert.Equal((4, 2), (tiles.Doc.Columns, tiles.Doc.Rows));

		tiles.Seamless = true;
		vm.Pixel.Tool = PixelTool.Line;
		vm.Pixel.BrushSize = 1;
		vm.Pixel.Primary = red;
		// a line in tile (1, 0) that runs past its right edge comes back in on its left edge
		window.MouseMove(Screen(28, 4));
		window.MouseDown(Screen(28, 4), MouseButton.Left);
		window.MouseMove(Screen(35, 4));
		window.MouseUp(Screen(35, 4), MouseButton.Left);
		Assert.Equal((1, 0), (tiles.FocusColumn, tiles.FocusRow));
		Assert.Equal(red, tiles.Doc.Image.Get(31, 4));
		Assert.Equal(red, tiles.Doc.Image.Get(16, 4)); // x = 32 wrapped to the tile's left edge
		Assert.Equal(0, tiles.Doc.Image.Get(32, 4).A);  // the next tile stays untouched

		// copy the tile and paste it into the next one
		tiles.Copy(cut: false);
		tiles.FocusColumn = 2;
		tiles.Paste();
		tiles.CommitFloating();
		Assert.Equal(red, tiles.Doc.Image.Get(47, 4));

		// grow the tileset by a row; undo shrinks it again
		tiles.AddRowCommand.Execute(null);
		Assert.Equal(3, tiles.Doc.Rows);
		vm.UndoCommand.Execute(null);
		Assert.Equal(2, tiles.Doc.Rows);
		pixel.Focus();
		Shot(window, "21_pixel_tileset");
		vm.ShowProject = true;
		await Settle();
		Shot(window, "22_project_tree");

		// ---- closing an unsaved image puts the saved file back everywhere
		await vm.SaveCommand.ExecuteAsync(null);
		vm.ActiveDocument = sprite;
		vm.Pixel.Tool = PixelTool.Fill;
		vm.Pixel.Primary = new Rgba(0, 153, 219);
		window.MouseDown(Screen(0, 0), MouseButton.Left);
		window.MouseUp(Screen(0, 0), MouseButton.Left);
		Assert.True(sprite.IsDirty);
		Assert.Equal(new Rgba(0, 153, 219), vm.Session.Assets.Image("assets/sprites/env/barrel.png")!.Get(0, 0));
		var closing = vm.CloseTabCommand.ExecuteAsync(sprite);
		await Settle();
		((ConfirmDialogViewModel)vm.Dialogs[^1]).AnswerCommand.Execute("1"); // don't save
		await closing;
		await vm.Session.Assets.EnsureAsync(["assets/sprites/env/barrel.png"]);
		await Settle();
		Assert.Equal(0, vm.Session.Assets.Image("assets/sprites/env/barrel.png")!.Get(0, 0).A);

		window.Close();
		Directory.Delete(ws, true);
	}

	[AvaloniaFact]
	public async Task Project_window_rename_copy_paste_and_delete()
	{
		if (!File.Exists(Path.Combine(Game, Project.FileName)))
			return; // dev machine only
		var ws = CopyProject();
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.OpenWorkspaceAsync(Workspace.FromPath(ws), "verdant_wilds.tsmap");
		vm.ShowProject = true;
		await Settle();
		var tab = vm.ActiveTab!;
		var s = vm.Session!;
		int wells = tab.Map.AllObjects.Count(o => o.Sprite == "assets/sprites/env/well.png");
		Assert.True(wells > 0);
		// the open map is selected in the Project window
		Assert.Equal("maps/verdant_wilds.tsmap", vm.SelectedProjectItem?.Path);

		// right-click menu on a sprite
		var env = vm.LibraryEntries.Single();
		var well = env.Sprites.Single(x => x.Name == "well");
		var libSection = window.GetVisualDescendants().OfType<Section>().First(x => x.Header as string == env.Name);
		libSection.IsExpanded = true;
		await Settle();
		var wellButton = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.DataContext == well);
		wellButton.ContextMenu!.Open(wellButton);
		await Settle();
		Shot(window, "30_context_menu");
		wellButton.ContextMenu.Close();

		// copy + paste in the same library = a copy next to it
		vm.CopyItemCommand.Execute(well);
		await vm.PasteItemCommand.ExecuteAsync(env);
		Assert.True(File.Exists(Path.Combine(ws, "assets/sprites/env/well_copy.png")));
		Assert.Contains(vm.LibraryEntries.Single().Sprites, x => x.Name == "well_copy");

		// rename a sprite that maps use: the file moves and every reference follows
		var closedMap = "maps/hollow_graveyard.tsmap";
		var renamed = vm.LibraryEntries.Single().Sprites.Single(x => x.Name == "well");
		vm.RenameItemCommand.Execute(renamed);
		var input = (InputDialogViewModel)vm.Dialogs[^1];
		input.Text = "wishing_well";
		await input.OkCommand.ExecuteAsync(null);
		Assert.Null(input.Error);
		Assert.False(File.Exists(Path.Combine(ws, "assets/sprites/env/well.png")));
		Assert.True(File.Exists(Path.Combine(ws, "assets/sprites/env/wishing_well.png")));
		Assert.Equal(wells, tab.Map.AllObjects.Count(o => o.Sprite == "assets/sprites/env/wishing_well.png")); // open map: undoable change
		Assert.True(tab.IsDirty);
		var other = MapFile.Read(File.ReadAllBytes(Path.Combine(ws, closedMap)), new Project(), out _);
		Assert.DoesNotContain(other.AllObjects, o => o.Sprite == "assets/sprites/env/well.png"); // closed maps were rewritten

		// a name that's taken is refused
		vm.RenameItemCommand.Execute(vm.LibraryEntries.Single().Sprites.Single(x => x.Name == "well_copy"));
		input = (InputDialogViewModel)vm.Dialogs[^1];
		input.Text = "wishing_well";
		await input.OkCommand.ExecuteAsync(null);
		Assert.Contains("already exists", input.Error);
		Shot(window, "31_rename_taken");
		input.CancelCommand.Execute(null);

		// cut + paste into another library moves the file
		s.Project.SpriteLibraries.Add(new SpriteLibrary { Id = "props", Name = "props", Folder = "art/props" });
		s.MarkChanged();
		await vm.RefreshImageTreeAsync();
		var copy = vm.LibraryEntries.First().Sprites.Single(x => x.Name == "well_copy");
		vm.CutItemCommand.Execute(copy);
		await vm.PasteItemCommand.ExecuteAsync(vm.LibraryEntries.Single(l => l.Library.Id == "props"));
		Assert.True(File.Exists(Path.Combine(ws, "art/props/well_copy.png")));
		Assert.False(File.Exists(Path.Combine(ws, "assets/sprites/env/well_copy.png")));

		// delete asks first
		var moved = vm.LibraryEntries.Single(l => l.Library.Id == "props").Sprites.Single();
		var deleting = vm.DeleteItemCommand.ExecuteAsync(moved);
		await Settle();
		Shot(window, "32_delete_confirm");
		((ConfirmDialogViewModel)vm.Dialogs[^1]).AnswerCommand.Execute("0");
		await deleting;
		Assert.False(File.Exists(Path.Combine(ws, "art/props/well_copy.png")));

		// maps: duplicate, then rename the copy (its id follows the file name)
		await vm.DuplicateItemCommand.ExecuteAsync(vm.Maps.Single(m => m.Path == closedMap));
		Assert.True(File.Exists(Path.Combine(ws, "maps/hollow_graveyard_copy.tsmap")));
		vm.RenameItemCommand.Execute(vm.Maps.Single(m => m.Name == "hollow_graveyard_copy"));
		input = (InputDialogViewModel)vm.Dialogs[^1];
		input.Text = "crypt";
		await input.OkCommand.ExecuteAsync(null);
		var crypt = MapFile.Read(File.ReadAllBytes(Path.Combine(ws, "maps/crypt.tsmap")), new Project(), out _);
		Assert.Equal("crypt", crypt.Id);
		Assert.Contains(vm.Maps, m => m.Name == "crypt");

		// renaming the open map keeps the tab and changes its id (undoable, so the map is dirty)
		vm.RenameItemCommand.Execute(vm.Maps.Single(m => m.Path == "maps/verdant_wilds.tsmap"));
		input = (InputDialogViewModel)vm.Dialogs[^1];
		input.Text = "meadows";
		await input.OkCommand.ExecuteAsync(null);
		Assert.Equal("maps/meadows.tsmap", tab.Path);
		Assert.Equal("meadows", tab.Map.Id);
		Shot(window, "33_project_after");

		window.Close();
		Directory.Delete(ws, true);
	}

	[AvaloniaFact]
	public async Task Animated_sprites_and_tiles_are_created_in_the_pixel_editor_and_play_on_maps()
	{
		if (!File.Exists(Path.Combine(Game, Project.FileName)))
			return; // dev machine only
		var ws = CopyProject();
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.OpenWorkspaceAsync(Workspace.FromPath(ws), "verdant_wilds.tsmap");
		await Settle();
		var map = vm.ActiveTab!;
		var s = vm.Session!;
		var pixel = window.GetVisualDescendants().OfType<PixelCanvas>().First();
		Point Screen(double x, double y) => pixel.TranslatePoint(pixel.ImageToScreen(new Point(x + 0.5, y + 0.5)), window)!.Value;

		// ---- a new 3-frame sprite
		vm.NewImageCommand.Execute("sprite");
		var dialog = (NewImageDialogViewModel)vm.Dialogs[^1];
		dialog.Name = "torch";
		dialog.Width = 8;
		dialog.Height = 8;
		dialog.Frames = 3;
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var torch = vm.ActiveImage!;
		Assert.True(torch.IsSheet);
		Assert.True(torch.FrameView);
		Assert.Equal((24, 8), (torch.Width, torch.Height));
		Assert.Equal(3, torch.Frames.Count);
		Assert.Equal(new[] { 120, 120, 120 }, s.Project.SpriteSheet("assets/sprites/env/torch.png")!.Durations);

		// draw a different pixel in each frame; strokes stay inside the frame you see
		var colors = new[] { new Rgba(254, 231, 97), new Rgba(247, 118, 34), new Rgba(228, 59, 68) };
		vm.Pixel.Tool = PixelTool.Pencil;
		for (int f = 0; f < 3; f++)
		{
			torch.SelectFrame(f);
			await Settle();
			vm.Pixel.Primary = colors[f];
			var a = torch.FocusArea;
			window.MouseMove(Screen(a.X + 3, 3));
			window.MouseDown(Screen(a.X + 3, 3), MouseButton.Left);
			window.MouseMove(Screen(a.X + 3, 6));
			window.MouseUp(Screen(a.X + 3, 6), MouseButton.Left);
		}
		Assert.Equal(colors[1], torch.Doc.Image.Get(8 + 3, 4));
		Assert.Equal(colors[2], torch.Doc.Image.Get(16 + 3, 4));
		Shot(window, "40_sprite_frames");

		// duplicate frame 3, change its timing, move it, and undo it all
		torch.DuplicateFrameCommand.Execute(null);
		Assert.Equal(4, torch.Frames.Count);
		Assert.Equal((32, 8), (torch.Width, torch.Height));
		Assert.Equal(3, torch.CurrentFrame);
		torch.Frames[3].Duration = 400;
		Assert.Equal(400, s.Project.SpriteSheet(torch.Path)!.Durations[3]);
		torch.MoveFrameCommand.Execute("left");
		Assert.Equal(400, s.Project.SpriteSheet(torch.Path)!.Durations[2]);
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		Assert.Equal(3, torch.Frames.Count);
		Assert.Equal((24, 8), (torch.Width, torch.Height));
		await vm.SaveCommand.ExecuteAsync(null);

		// ---- place it on the map: it is one frame big and animates
		vm.ActiveDocument = map;
		map.SelectLayer(map.Map.Layers.First(l => l.Name == "Props"));
		vm.SetToolCommand.Execute("Sprite");
		await Settle();
		vm.Palette.SelectedSprite = vm.Palette.Sprites.First(x => x.Name == "torch");
		Assert.True(vm.Palette.SelectedSprite.IsAnimated);
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		canvas.SetView(new Point(1280, 1280), 4);
		var spot = canvas.TranslatePoint(canvas.WorldToScreen(new Point(1281, 1301)), window)!.Value;
		window.MouseMove(spot);
		window.MouseDown(spot, MouseButton.Left);
		window.MouseUp(spot, MouseButton.Left);
		var placed = map.SelectedObject!;
		Assert.Equal("assets/sprites/env/torch.png", placed.Sprite);
		Assert.Equal((8, 8), s.SpriteSize(placed.Sprite!));
		Shot(window, "41_animated_on_map");
		// the chunk under it knows it is animated and goes stale when the frame changes
		var key = (0, (int)(1281 / MapEditor.ChunkPixels), (int)(1297 / MapEditor.ChunkPixels));
		map.Editor.RenderPending([key], TimeSpan.FromSeconds(5), time: 0);
		Assert.True(map.Editor.AdvanceAnimations([key], 130));
		Assert.True(map.Editor.RenderPending([key], TimeSpan.FromSeconds(5), time: 130) == false);

		// ---- a tile animation in a new tileset
		vm.NewImageCommand.Execute("tileset");
		var tsDialog = (NewImageDialogViewModel)vm.Dialogs[^1];
		tsDialog.Name = "Water";
		tsDialog.TileWidth = tsDialog.TileHeight = 16;
		tsDialog.Columns = 4;
		tsDialog.Rows = 1;
		await tsDialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var water = vm.ActiveImage!;
		Assert.True(water.CanMakeTileAnimation);
		water.NewFrameCount = 3;
		water.NewFrameDuration = 200;
		water.MakeTileAnimationCommand.Execute(null);
		var anim = water.Tileset!.Animations[0];
		Assert.Equal(new[] { 0, 1, 2 }, anim.Frames.Select(f => f.TileId));
		Assert.Equal(3, water.Frames.Count);
		// visiting a frame tile keeps the timeline on the animation
		water.SelectFrame(1);
		Assert.Equal((1, 0), (water.FocusColumn, water.FocusRow));
		Assert.Equal(0, water.AnimationTileId);
		Assert.Equal(1, water.CurrentFrame);
		vm.Pixel.Primary = new Rgba(0, 153, 219);
		vm.Pixel.Tool = PixelTool.Fill;
		window.MouseDown(Screen(20, 5), MouseButton.Left);
		window.MouseUp(Screen(20, 5), MouseButton.Left);
		Assert.Equal(new Rgba(0, 153, 219), water.Doc.Image.Get(20, 5));
		Shot(window, "42_tile_animation");

		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = ProjectFile.Read(File.ReadAllBytes(Path.Combine(ws, Project.FileName)));
		Assert.Equal(3, saved.Tilesets.Single(t => t.Name == "Water").Animations[0].Frames.Count);
		Assert.True(File.Exists(Path.Combine(ws, "assets/sprites/env/torch.anim.json"))); // the animation's sidecar

		window.Close();
		Directory.Delete(ws, true);
	}

	[AvaloniaFact]
	public async Task New_project_from_the_starter_or_empty_template()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-new-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();

		// ---- starter, from the welcome screen
		vm.NewProjectCommand.Execute(null);
		await Settle();
		var dialog = (NewProjectDialogViewModel)vm.Dialogs[^1];
		dialog.Name = "Tiny Quest";
		dialog.ParentPath = parent;
		Assert.True(dialog.IsStarter);
		Assert.Equal(Path.Combine(parent, "Tiny Quest"), dialog.FolderPreview);
		Shot(window, "52_new_project_dialog");
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		Assert.Null(dialog.Error);
		var root = Path.Combine(parent, "Tiny Quest");
		Assert.True(File.Exists(Path.Combine(root, Project.FileName)));
		Assert.Equal("Tiny Quest", vm.ProjectName);
		var tab = vm.ActiveTab!;
		Assert.Equal("maps/village.tsmap", tab.Path);
		Assert.Single(vm.TilesetEntries);
		Assert.Equal(11, vm.LibraryEntries.Single().Sprites.Count);
		vm.ShowProject = true;
		vm.LibraryEntries.Single().IsExpanded = true;
		await Settle();
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		canvas.SetView(new Point(320, 240), 2);
		Shot(window, "53_starter_project");
		Assert.True(tab.CanSeamless && tab.Seamless);
		canvas.SetView(new Point(0, 0), 1);
		Shot(window, "54_starter_seamless");
		tab.MapInspector.WrapX = false;
		tab.MapInspector.WrapY = false;
		Assert.False(tab.CanSeamless);
		vm.ToggleSeamlessCommand.Execute(null);
		Assert.Contains("doesn't wrap", vm.Status);
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		Assert.True(tab.CanSeamless);
				await vm.ExportCommand.ExecuteAsync(null);
		Assert.True(File.Exists(Path.Combine(root, "export/village.png")));

		// a second project with the same name in the same place is refused
		vm.NewProjectCommand.Execute(null);
		dialog = (NewProjectDialogViewModel)vm.Dialogs[^1];
		dialog.Name = "Tiny Quest";
		dialog.ParentPath = parent;
		await dialog.CreateCommand.ExecuteAsync(null);
		Assert.Contains("isn't empty", dialog.Error);

		// ---- empty
		dialog.Name = "Blank";
		dialog.IsEmpty = true;
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		Assert.Equal("Blank", vm.ProjectName);
		Assert.Empty(vm.Maps);
		Assert.Null(vm.ActiveTab);
		Assert.Equal([Project.FileName], Directory.GetFiles(Path.Combine(parent, "Blank")).Select(Path.GetFileName));

		window.Close();
		Directory.Delete(parent, true);
	}
}
