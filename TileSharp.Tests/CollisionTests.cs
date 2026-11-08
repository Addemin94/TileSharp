using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;
using TileSharp.Core.Collisions;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Templates;

namespace TileSharp.Tests;

/// <summary>Collision: shapes on tiles, sprites and terrains, the collision map built from them, and its export.</summary>
public class CollisionTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	static (Project project, MapDocument map, AssetCache assets) Starter()
	{
		var (project, files) = ProjectTemplates.Create("Col", ProjectTemplate.Starter);
		var assets = new AssetCache();
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));
		var map = MapFile.Read(files.Single(f => f.Path == "maps/village.tsmap").Data);
		return (project, map, assets);
	}

	[Fact]
	public void Shapes_are_saved_with_the_project()
	{
		var (project, _, _) = Starter();
		var back = ProjectFile.Read(ProjectFile.Write(project));
		var terrains = TerrainSetFile.Read(TerrainSetFile.Write(project.TerrainSets[0])).Terrains; // terrain sets have their own files
		Assert.True(terrains.Single(t => t.Name == "Water").Solid);
		Assert.False(terrains.Single(t => t.Name == "Grass").Solid);
		Assert.Equal(project.Tilesets[0].Collisions.Count, back.Tilesets[0].Collisions.Count);
		Assert.Equal(new Collision(CollisionKind.Box, 0, 5, 16, 9), back.Tilesets[0].CollisionOf(6 * 16 + 1)); // a fence
		Assert.Equal(CollisionKind.Solid, back.Tilesets[0].CollisionOf(0).Kind);                      // a wall
		Assert.Equal(new Collision(CollisionKind.Box, 12, 30, 9, 9), back.SpriteCollision("art/props/tree.png"));
		Assert.Equal(Collision.None, back.SpriteCollision("art/props/slime.png"));
		Assert.Equal(new Collision(CollisionKind.Box, 5, 10, 10, 5), Collision.Footprint(20, 15));
	}

	[Fact]
	public void The_collision_map_comes_from_terrains_tiles_and_sprites()
	{
		var (project, map, assets) = Starter();
		var cm = CollisionMap.Build(map, project, assets, 2);
		Assert.Equal((80, 60), (cm.Width, cm.Height));
		bool At(double wx, double wy) => cm[(int)(wx / cm.Step), (int)(wy / cm.Step)];

		// the pond is water: blocked in the middle, walkable on the grass beside it
		Assert.True(At(31.5 * 16, 23.5 * 16));
		Assert.False(At(20 * 16, 26 * 16));
		// the stone house's walls block; the cobbled square doesn't (except the fountain)
		Assert.True(At(6 * 16 + 8, 7 * 16 + 8));
		Assert.False(At(17 * 16 + 8, 17 * 16 + 8));
		Assert.True(At(20 * 16 + 8, 15 * 16 + 8));
		// the dock is walkable although the pond under it isn't
		Assert.False(At(31 * 16 + 8, 20 * 16 + 8));  // on the dock (cells 30-32, rows 19-21)
		Assert.True(At(31 * 16 + 8, 23 * 16 + 8));   // the water past its end
		// a fence blocks across its rails, not above them
		Assert.True(At(5 * 16 + 8, 12 * 16 + 9));
		Assert.False(At(5 * 16 + 8, 12 * 16 + 2));
		// every tree blocks at its trunk, and is listed with its exact shape
		var trees = map.AllObjects.Where(o => o.Sprite == "art/props/tree.png").ToList();
		Assert.NotEmpty(trees);
		// (the trunk is a 9 x 9 box at the tree's foot: at 8 px sub-cells, one of them inside it blocks)
		bool AnyIn(double x, double y, double w, double h)
		{
			for (double py = y; py < y + h; py += 1)
				for (double px = x; px < x + w; px += 1)
					if (At(px, py))
						return true;
			return false;
		}
		Assert.All(trees, t => Assert.True(AnyIn(t.Flip ? t.X - 5 : t.X - 4, t.Y - 10, 9, 9), $"tree at {t.X},{t.Y}"));
		// tiny shapes still block: every lamp post (4 x 6 px) marks the cell it stands in
		Assert.All(map.AllObjects.Where(o => o.Sprite == "art/props/lamp.png"), l => Assert.True(AnyIn(l.X - 2, l.Y - 6, 4, 6)));
		Assert.Equal(map.AllObjects.Count(o => o.Sprite != null && project.SpriteCollision(o.Sprite).Blocks), cm.Shapes.Count);
		// the slime (no collision) leaves its spot walkable
		var slime = map.AllObjects.First(o => o.Sprite == "art/props/slime.png");
		Assert.DoesNotContain(cm.Shapes, s => s.Source.Contains("slime"));

		// merged into rectangles that cover exactly the blocked sub-cells
		var rects = cm.Rects();
		Assert.Equal(cm.SolidCount, rects.Sum(r => r.w * r.h));
		Assert.True(rects.Count < cm.SolidCount / 3, $"{rects.Count} rects for {cm.SolidCount} cells");

		// an area of it matches the whole map's
		var part = CollisionMap.Build(map, project, assets, 2, 10, 5, 20, 15);
		for (int y = 0; y < part.Height; y++)
			for (int x = 0; x < part.Width; x++)
				Assert.Equal(cm[x + 20, y + 10], part[x, y]);
		// and wrapping maps wrap: an area left of the map is its right edge
		var wrapped = CollisionMap.Build(map, project, assets, 2, -10, 0, 10, 30);
		for (int y = 0; y < wrapped.Height; y++)
			for (int x = 0; x < wrapped.Width; x++)
				Assert.Equal(cm[x + 60, y], wrapped[x, y]);

		if (Environment.GetEnvironmentVariable("TILESHARP_SHOTS") != null)
		{
			var img = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { IncludeObjects = true });
			foreach (var (x, y, w, h) in cm.WorldRects())
				for (int py = (int)y; py < y + h; py++)
					for (int px = (int)x; px < x + w; px++)
						img.Blend(px, py, new Rgba(255, 40, 60, 110));
			Directory.CreateDirectory(Shots);
			File.WriteAllBytes(Path.Combine(Shots, "110_collision_map.png"), Png.Encode(img));
		}
	}

	[Fact]
	public void The_collision_export_lists_rects_shapes_and_the_grid()
	{
		var (project, map, assets) = Starter();
		var step = new ExportStep { Kind = ExportKind.Collision, Path = "export/{map}_collision.json" };
		step.Options["resolution"] = "1";
		var profile = new ExportProfile();
		profile.Steps.Add(step);
		var files = Exporter.Run(profile, map, project, assets).ToList();
		var json = JsonDocument.Parse(files.Single(f => f.Path == "export/village_collision.json").Data).RootElement;
		Assert.Equal("tilesharp-collision", json.GetProperty("format").GetString());
		Assert.Equal(16, json.GetProperty("step").GetDouble());
		var grid = json.GetProperty("grid").EnumerateArray().Select(r => r.GetString()!).ToList();
		Assert.Equal(30, grid.Count);
		Assert.All(grid, r => Assert.Equal(40, r.Length));
		Assert.NotEmpty(json.GetProperty("rects").EnumerateArray());
		Assert.Contains(json.GetProperty("shapes").EnumerateArray(), s => s.GetProperty("sprite").GetString() == "art/props/tree.png");

		// and the Tiled export gets a Collision object group
		var tiled = TiledExport.Write("out/v.tmj", map, project, assets, new MapRenderer(map, project, assets)).First(f => f.Path.EndsWith(".tmj"));
		var layers = JsonDocument.Parse(tiled.Data).RootElement.GetProperty("layers").EnumerateArray().ToList();
		Assert.Contains(layers, l => l.GetProperty("name").GetString() == "Collision" && l.GetProperty("objects").GetArrayLength() > 0);
	}

	static async Task Settle()
	{
		for (int i = 0; i < 6; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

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

	[AvaloniaFact]
	public async Task Collision_mode_edits_tiles_sprites_and_terrains_and_shows_the_result()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-collision-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var project = vm.Session!.Project;
		var tileset = project.Tilesets[0];
		string ProjectFileText() => File.ReadAllText(Path.Combine(parent, "Village", Project.FileName));

		// Alt+C turns collision mode on: the map shows what blocks
		window.KeyPress(Key.C, RawInputModifiers.Alt, PhysicalKey.C, null);
		await Settle();
		Assert.True(vm.ShowCollision);
		var tab = vm.ActiveTab!;
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Buildings"));
		await vm.Session.Assets.EnsureAsync(["art/tiles/village.png"]);
		vm.Palette.Rebuild();
		vm.Palette.SelectedTileset = tileset;
		await Settle();

		// a fence tile: its box shows in the editor
		int fence = 6 * 16 + 1;
		vm.Palette.TileSelection = new PixelRect(1, 6, 1, 1);
		await Settle();
		Assert.True(vm.Palette.HasCollisionTarget);
		Assert.Equal(tileset.CollisionOf(fence), vm.Palette.CollisionShape);
		Assert.Contains("box 16 × 9", vm.Palette.CollisionText);
		Shot(window, "111_collision_mode");

		// cleared, then drawn again by dragging on the editor (a box over the lower half)
		await vm.Palette.SetCollisionCommand.ExecuteAsync("none");
		Assert.Equal(Collision.None, tileset.CollisionOf(fence));
		var editor = window.GetVisualDescendants().OfType<CollisionEditor>().Single();
		Point At(double px, double py)
		{
			// the tile is fitted at a whole-number zoom, centred
			double scale = Math.Max(1, Math.Floor(Math.Min((editor.Bounds.Width - 16) / 16, (editor.Bounds.Height - 16) / 16)));
			double ox = Math.Round((editor.Bounds.Width - 16 * scale) / 2), oy = Math.Round((editor.Bounds.Height - 16 * scale) / 2);
			return editor.TranslatePoint(new Point(ox + px * scale, oy + py * scale), window)!.Value;
		}
		window.MouseMove(At(0.2, 8.2));
		window.MouseDown(At(0.2, 8.2), MouseButton.Left);
		window.MouseMove(At(10, 12));
		window.MouseMove(At(15.8, 15.8));
		window.MouseUp(At(15.8, 15.8), MouseButton.Left);
		await Settle();
		Assert.Equal(new Collision(CollisionKind.Box, 0, 8, 16, 8), tileset.CollisionOf(fence));
		Assert.Contains("\"97\"", ProjectFileText()); // saved straight away

		// several tiles at once: four flower tiles become solid, then walkable again
		vm.Palette.TileSelection = new PixelRect(0, 7, 4, 1);
		await vm.Palette.SetCollisionCommand.ExecuteAsync("solid");
		Assert.All(Enumerable.Range(7 * 16, 4), id => Assert.Equal(CollisionKind.Solid, tileset.CollisionOf(id).Kind));
		await vm.Palette.SetCollisionCommand.ExecuteAsync("none");
		Assert.All(Enumerable.Range(7 * 16, 4), id => Assert.Equal(CollisionKind.None, tileset.CollisionOf(id).Kind));

		// a sprite: the tree gets a footprint
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Props"));
		vm.SetToolCommand.Execute("Sprite");
		await Settle();
		vm.Palette.SelectedSprite = vm.Palette.Sprites.Single(x => x.Name == "tree");
		await Settle();
		Assert.Contains("tree: box 9 × 9", vm.Palette.CollisionText);
		await vm.Palette.SetCollisionCommand.ExecuteAsync("footprint");
		Assert.Equal(Collision.Footprint(32, 40), project.SpriteCollision("art/props/tree.png"));
		Shot(window, "112_collision_sprite");

		// a terrain: grass blocks too now, and the map's collision follows
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Ground"));
		await Settle();
		var grass = vm.Palette.Terrains.Single(t => t.Name == "Grass");
		Assert.False(grass.Solid);
		var before = CollisionMap.Build(tab.Map, project, vm.Session.Assets, 1).SolidCount;
		await vm.Palette.ToggleTerrainSolidCommand.ExecuteAsync(grass);
		Assert.True(project.TerrainSets[0].Terrains.Single(t => t.Name == "Grass").Solid);
		Assert.True(vm.Palette.Terrains.Single(t => t.Name == "Grass").Solid);
		Assert.True(CollisionMap.Build(tab.Map, project, vm.Session.Assets, 1).SolidCount > before * 2);
		Assert.Contains("\"solid\": true", File.ReadAllText(Path.Combine(parent, "Village", project.TerrainSets[0].Path!)));
		await vm.Palette.ToggleTerrainSolidCommand.ExecuteAsync(vm.Palette.Terrains.Single(t => t.Name == "Grass"));

		// and off again
		window.KeyPress(Key.C, RawInputModifiers.Alt, PhysicalKey.C, null);
		await Settle();
		Assert.False(vm.ShowCollision);
		Assert.False(vm.Palette.HasCollisionTarget);
	}
}
