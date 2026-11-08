using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;
using TileSharp.Core.Structures;
using TileSharp.Services;
using TileSharp.Structures;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Structures (built in): made from tiles or terrain, placed many times, linked, baked, exported.</summary>
public class StructuresTests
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

	static (MainViewModel vm, MainWindow window, string root) Open(string parent)
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		return (vm, window, Path.Combine(parent, "Village"));
	}

	[Fact]
	public void Structures_are_built_in()
	{
		Assert.NotNull(Registry.LayerType(StructureLayer.Type));
		Assert.NotNull(TileSharp.Plugins.EditorRegistry.Tool(PlaceStructureTool.ToolId));
		Assert.NotNull(TileSharp.Plugins.EditorRegistry.Tool(CaptureStructureTool.ToolId));
		Assert.Contains(TileSharp.Plugins.EditorRegistry.ToolWindows, w => w.Id == StructureCommands.WindowId);
	}

	[Fact]
	public void Structure_terrain_round_trips_resizes_and_renders_over_what_is_below()
	{
		var project = Project.CreateDefault("T"); // Grass, Dirt, Stone, Water (4 = water)
		var lib = StructureLibrary.For(project);
		var lake = new Structure { Id = "lake", Name = "Lake", TerrainSetId = "basic" };
		lake.Resize(4, 4);
		for (int y = 1; y <= 3; y++)
			for (int x = 1; x <= 3; x++)
				lake.SetCorner(x, y, 4);
		lib.Structures.Add(lake);
		lib.Save();
		var back = StructureLibrary.For(ProjectFile.Read(ProjectFile.Write(project))).Find("lake")!;
		Assert.Equal(lake.Corners, back.Corners);
		Assert.Equal("basic", back.TerrainSetId);
		back.Resize(5, 3);
		Assert.Equal(4, back.Corner(2, 2));
		Assert.Equal(0, back.Corner(5, 3));

		// placed on a grass map: water in the middle, grass still around it
		var map = new MapDocument(8, 8) { TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", "basic");
		Array.Fill(ground.Corners, (byte)1);
		map.Layers.Add(ground);
		var layer = new StructureLayer();
		layer.Placements.Add(new Placement { StructureId = "lake", X = 2, Y = 2 });
		map.Layers.Add(layer);
		var img = new MapRenderer(map, project, new AssetCache()).RenderMap();
		var water = img.Get(4 * 16, 4 * 16);
		Assert.True(water.B > water.R && water.B > water.G, $"water at the centre ({water})");
		Assert.Equal(new Rgba(76, 128, 64), img.Get(8, 8)); // untouched grass
	}

	[AvaloniaFact]
	public async Task Structures_from_tiles_and_terrain_are_placed_linked_baked_and_exported()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-structures-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var (vm, window, root) = Open(parent);
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var tab = vm.ActiveTab!;
		var project = vm.Session!.Project;
		var library = StructureLibrary.For(project);
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		Point Screen(int cx, int cy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(cx * 16 + 8, cy * 16 + 8)), window)!.Value;

		// ---- 1. tiles: a 4 x 2 block of the tileset, from the stamp
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Buildings"));
		await vm.Session.Assets.EnsureAsync(["art/tiles/village.png"]);
		vm.Palette.Rebuild();
		vm.Palette.SelectedTileset = project.Tileset("village");
		vm.Palette.TileSelection = new PixelRect(0, 0, 4, 2);
		await vm.CommandItems.Single(c => c.Command.Id == "tilesharp.structures.from-stamp").RunCommand.ExecuteAsync(null);
		await Settle();
		var house = Assert.Single(library.Structures);
		Assert.Equal((4, 2), (house.Width, house.Height));
		var structuresWindow = window.GetVisualDescendants().OfType<StructureWindow>().Single();

		// ---- 2. terrain: capture the starter village's pond with the Capture tool
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Ground"));
		vm.SetToolCommand.Execute(CaptureStructureTool.ToolId);
		Assert.Equal(CaptureStructureTool.ToolId, vm.Tool?.Id);
		canvas.SetView(new Point(31 * 16, 23 * 16), 1);
		await Settle();
		window.MouseMove(Screen(25, 19));
		window.MouseDown(Screen(25, 19), MouseButton.Left);
		window.MouseMove(Screen(31, 23));
		window.MouseMove(Screen(38, 28));
		Shot(window, "80_capture_pond");
		window.MouseUp(Screen(38, 28), MouseButton.Left);
		var pond = library.Structures.Last();
		Assert.Equal((14, 10), (pond.Width, pond.Height));
		Assert.Equal("overworld", pond.TerrainSetId);
		Assert.Contains(pond.Corners, c => c == 4); // water
		Assert.True(pond.HasTerrain);
		Assert.DoesNotContain(pond.Corners, c => c == 1); // the surrounding grass was left out
		Assert.Contains("left out", vm.Status);

		// ---- 3. a lake painted from scratch in the window's terrain mode
		var empty = structuresWindow.NewEmpty()!;
		await Settle();
		structuresWindow.SelectTerrain("Water");
		var editor = structuresWindow.GetVisualDescendants().OfType<Control>().Single(c => c.GetType().Name == "StructureEditor");
		double cell = Math.Max(4, Math.Floor(Math.Min((editor.Bounds.Width - 8) / empty.Width, (editor.Bounds.Height - 8) / empty.Height)));
		var origin = new Point((editor.Bounds.Width - empty.Width * cell) / 2, (editor.Bounds.Height - empty.Height * cell) / 2);
		Point Corner(int vx, int vy) => editor.TranslatePoint(origin + new Point(vx * cell, vy * cell), window)!.Value;
		window.MouseMove(Corner(3, 3));
		window.MouseDown(Corner(3, 3), MouseButton.Left);
		window.MouseMove(Corner(3, 2));
		window.MouseUp(Corner(3, 2), MouseButton.Left);
		Assert.Equal(4, empty.Corner(3, 3));
		Assert.Equal(4, empty.Corner(2, 3)); // brush size 1 = a plus
		Assert.Equal(0, empty.Corner(0, 0));
		Shot(window, "81_paint_lake");
		vm.UndoCommand.Execute(null); // painting is one undo step of the open map
		Assert.Equal(0, empty.Corner(3, 3));
		vm.RedoCommand.Execute(null);
		Assert.Equal(4, empty.Corner(3, 3));

		// ---- 4. place the house twice and the pond once
		StructureSelection.Id = house.Id;
		await Settle();
		structuresWindow.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Place on map")
			.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		var layer = Assert.IsType<StructureLayer>(tab.ActiveLayer);
		Assert.Equal(PlaceStructureTool.ToolId, vm.Tool?.Id);
		canvas.SetView(new Point(10 * 16, 22 * 16), 2);
		await Settle();
		void Click(int cx, int cy, MouseButton button = MouseButton.Left)
		{
			window.MouseMove(Screen(cx, cy));
			window.MouseDown(Screen(cx, cy), button);
			window.MouseUp(Screen(cx, cy), button);
		}
		Click(5, 21);
		Click(13, 21);
		StructureSelection.Id = pond.Id;
		canvas.SetView(new Point(12 * 16, 8 * 16), 1);
		await Settle();
		Click(12, 8);
		Assert.Equal(3, layer.Placements.Count);
		Assert.Equal((4, 21), (layer.Placements[0].X, layer.Placements[0].Y)); // centred on the pointer
		Assert.Equal((6, 4), (layer.Placements[2].X, layer.Placements[2].Y));
		Shot(window, "82_pond_placed");

		Image32 Render() => new MapRenderer(tab.Map, project, vm.Session.Assets).RenderMap();
		var rendered = Render();
		var lakeWater = rendered.Get(12 * 16 + 8, 9 * 16 + 8); // the copy of the pond, on grass in the north
		Assert.True(lakeWater.B > lakeWater.R, $"water where the pond was placed ({lakeWater})");
		var brick = rendered.Get(4 * 16 + 4, 21 * 16 + 4);

		// ---- 5. edits change every placement (linked), undoably
		StructureSelection.Id = house.Id;
		await Settle();
		structuresWindow.SetMode(terrain: false);
		editor = structuresWindow.GetVisualDescendants().OfType<Control>().Single(c => c.GetType().Name == "StructureEditor");
		cell = Math.Max(4, Math.Floor(Math.Min((editor.Bounds.Width - 8) / house.Width, (editor.Bounds.Height - 8) / house.Height)));
		origin = new Point((editor.Bounds.Width - house.Width * cell) / 2, (editor.Bounds.Height - house.Height * cell) / 2);
		var topLeft = editor.TranslatePoint(origin + new Point(cell / 2, cell / 2), window)!.Value;
		window.MouseMove(topLeft);
		window.MouseDown(topLeft, MouseButton.Right);
		window.MouseUp(topLeft, MouseButton.Right);
		Assert.Equal(0u, house[0, 0]);
		var edited = Render();
		Assert.NotEqual(brick, edited.Get(4 * 16 + 4, 21 * 16 + 4));
		Assert.NotEqual(brick, edited.Get(12 * 16 + 4, 21 * 16 + 4));
		vm.UndoCommand.Execute(null);
		Assert.Equal(brick, Render().Get(4 * 16 + 4, 21 * 16 + 4));

		// ---- 6. move, remove, undo
		canvas.SetView(new Point(10 * 16, 22 * 16), 2);
		await Settle();
		window.MouseMove(Screen(13, 21));
		window.MouseDown(Screen(13, 21), MouseButton.Left);
		window.MouseMove(Screen(14, 22));
		window.MouseMove(Screen(15, 23));
		window.MouseUp(Screen(15, 23), MouseButton.Left);
		Assert.Equal((14, 23), (layer.Placements[1].X, layer.Placements[1].Y));
		Click(5, 21, MouseButton.Right);
		Assert.Equal(2, layer.Placements.Count);
		vm.UndoCommand.Execute(null);
		Assert.Equal(3, layer.Placements.Count);

		// ---- 7. save: library in tilesharp.project, placements in the map, terrain in the export
		await vm.SaveAllCommand.ExecuteAsync(null);
		var savedProject = ProjectFile.Read(File.ReadAllBytes(Path.Combine(root, Project.FileName)));
		var savedPond = StructureLibrary.For(savedProject).Find(pond.Id)!;
		Assert.Equal(pond.Corners, savedPond.Corners);
		using (var doc = JsonDocument.Parse(TileSharp.Core.Export.Exporter.WriteJson(tab.Map, project, vm.Session.Assets)))
		{
			var exported = doc.RootElement.GetProperty("layers").EnumerateArray().Single(l => l.GetProperty("type").GetString() == StructureLayer.Type);
			Assert.Equal(3, exported.GetProperty("placements").GetArrayLength());
			var pondJson = exported.GetProperty("structures").EnumerateArray().Single(s => s.GetProperty("id").GetString() == pond.Id);
			Assert.Equal("overworld", pondJson.GetProperty("terrainSet").GetString());
			Assert.Equal(15 * 11, pondJson.GetProperty("corners").GetArrayLength());
		}

		// ---- 8. bake into a terrain layer and a tile layer; the map looks the same
		var before = Render();
		await vm.CommandItems.Single(c => c.Command.Id == "tilesharp.structures.bake").RunCommand.ExecuteAsync(null);
		Assert.False(layer.Visible);
		var bakedTerrain = tab.Map.Layers.OfType<TerrainLayer>().Single(l => l.Name.EndsWith("terrain"));
		Assert.Contains(bakedTerrain.Corners, c => c == 4);
		Assert.IsType<TileLayer>(tab.ActiveLayer);
		Assert.Equal(before.Get(4 * 16 + 4, 21 * 16 + 4), Render().Get(4 * 16 + 4, 21 * 16 + 4));
		vm.UndoCommand.Execute(null);
		Assert.True(layer.Visible);

		window.Close();
		Directory.Delete(parent, true);
	}
}
