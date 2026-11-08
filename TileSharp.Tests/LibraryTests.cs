using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

/// <summary>
/// Image libraries as tilesets (still and animated images), animated tiles extracted from grid tilesets,
/// materials, and terrains made from any tile.
/// </summary>
public class LibraryTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Red = new(220, 20, 20), Blue = new(20, 20, 220), Green = new(20, 200, 20);

	static Image32 Solid(int w, int h, params Rgba[] frames)
	{
		var img = new Image32(w * frames.Length, h);
		for (int f = 0; f < frames.Length; f++)
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
					img.Set(f * w + x, y, frames[f]);
		return img;
	}

	/// <summary>A project with an image library of a still image (green) and an animated one (red, then blue).</summary>
	static (Project project, SpriteLibrary lib, AssetCache assets) Library()
	{
		var project = Project.CreateDefault("P");
		var lib = new SpriteLibrary { Id = "anim", Name = "Animated", Folder = "tiles/animated" };
		project.SpriteLibraries.Add(lib);
		project.SpriteSheets.Add(new SpriteSheet { Path = "tiles/animated/lamp.png", FrameWidth = 16, FrameHeight = 16, Durations = [100, 100] });
		var assets = new AssetCache();
		assets.Set("tiles/animated/bush.png", Solid(16, 16, Green));
		assets.Set("tiles/animated/lamp.png", Solid(16, 16, Red, Blue));
		return (project, lib, assets);
	}

	[Fact]
	public void Image_libraries_are_tilesets_with_stable_ids_and_animated_tiles()
	{
		var (project, lib, assets) = Library();
		int lamp = lib.TileId("tiles/animated/lamp.png", add: true), bush = lib.TileId("tiles/animated/bush.png", add: true);
		Assert.Equal((0, 1), (lamp, bush));
		Assert.Equal(1, lib.TileId("tiles/animated/bush.png", add: true)); // ids stay
		var set = project.Tileset(Tileset.LibraryPrefix + "anim")!;
		Assert.True(set.IsCollection);
		Assert.Same(set, project.Tileset("images:anim"));
		Assert.Equal(new TileSource("tiles/animated/lamp.png", 16, 0, 16, 16), set.Source(lamp, ProjectAssets(project, assets), 150));

		// a tile layer painting them: the lamp animates, the bush is still
		var map = new MapDocument(2, 1) { TileSize = 16 };
		var layer = map.NewTileLayer("Tiles");
		int local = layer.LocalIndex(set.Id);
		layer.Cells[0] = TileLayer.Make(local, lamp);
		layer.Cells[1] = TileLayer.Make(local, bush);
		map.Layers.Add(layer);
		var renderer = new MapRenderer(map, project, assets);
		var seen = new List<object>();
		var first = renderer.RenderMap(new RenderOptions { Time = 0, Animated = (k, _) => seen.Add(k) });
		var later = renderer.RenderMap(new RenderOptions { Time = 150 });
		Assert.Equal(Red, first.Get(8, 8));
		Assert.Equal(Blue, later.Get(8, 8));
		Assert.Equal(Green, later.Get(24, 8));
		Assert.Contains(project.SpriteSheet("tiles/animated/lamp.png")!, seen);

		// they block like their sprites
		project.SpriteCollisions["tiles/animated/lamp.png"] = Collision.Solid;
		var collision = CollisionMap.Build(map, project, assets, 1);
		Assert.True(collision[0, 0]);
		Assert.False(collision[1, 0]);

		// saved with the project
		var back = ProjectFile.Read(ProjectFile.Write(project));
		Assert.Equal(["lamp.png", "bush.png"], back.SpriteLibraries.Single(l => l.Id == "anim").Tiles);

		// exports: the JSON lists the images and their timing; Tiled gets an image collection that animates
		var json = Encoding.UTF8.GetString(Exporter.WriteJson(map, project, assets));
		Assert.Contains("\"kind\": \"images\"", json);
		Assert.Contains("\"durations\"", json);
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("export/m.tmj", map, project, assets, renderer).First().Data);
		Assert.Contains("\"animation\"", tiled);
		Assert.Contains("\"columns\": 0", tiled);
	}

	static IMapAssets ProjectAssets(Project project, AssetCache assets)
	{
		assets.Animations = project.SpriteSheet;
		return assets;
	}

	[Fact]
	public void Animated_grid_tiles_become_images_and_maps_follow()
	{
		var set = new Tileset { Id = "grid", Name = "Grid", Image = "grid.png", TileWidth = 16, TileHeight = 16 };
		var atlas = Solid(16, 16, Green, Red, Blue);
		set.Animations[1] = new TileAnimation();
		set.Animations[1].Frames.AddRange([new AnimationFrame(1, 120), new AnimationFrame(2, 80)]);
		var (strip, sheet) = AnimatedTiles.Strip(set, atlas, set.Animations[1], "tiles/animated/grid_1.png");
		Assert.Equal((32, 16), (strip.Width, strip.Height));
		Assert.Equal(Red, strip.Get(4, 4));
		Assert.Equal(Blue, strip.Get(20, 4));
		Assert.Equal([120, 80], sheet.Durations);

		var map = new MapDocument(3, 1);
		var layer = map.NewTileLayer("Tiles");
		int g = layer.LocalIndex("grid");
		layer.Cells[0] = TileLayer.Make(g, 1, flipX: true);
		layer.Cells[1] = TileLayer.Make(g, 0);
		map.Layers.Add(layer);
		var cmd = new RetargetTilesCommand(map, "grid", "images:anim", new Dictionary<int, int> { [1] = 5 });
		cmd.Do();
		Assert.Equal(1, cmd.Changed);
		Assert.Equal("images:anim", layer.Tilesets[TileLayer.SetOf(layer.Cells[0])]);
		Assert.Equal(5, TileLayer.TileOf(layer.Cells[0]));
		Assert.NotEqual(0u, layer.Cells[0] & TileLayer.FlipX);
		Assert.Equal(TileLayer.Make(g, 0), layer.Cells[1]); // a still tile stays
		cmd.Undo();
		Assert.Equal(TileLayer.Make(g, 1, flipX: true), layer.Cells[0]);
		Assert.Equal(["grid"], layer.Tilesets);
	}

	[AvaloniaFact]
	public async Task Extract_animated_tiles_and_make_terrains_from_tiles()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-lib-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		var root = Path.Combine(parent, "Village");
		async Task Settle()
		{
			for (int i = 0; i < 10; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var s = vm.Session!;
		var village = s.Project.Tilesets.Single(t => t.Id == "village");
		int animations = village.Animations.Count;
		Assert.True(animations > 0);
		var map = vm.ActiveTab!;
		var before = map.Editor.Renderer.RenderMap(new RenderOptions { Time = 0 });

		// ---- extract the village tileset's animated tiles: images with sidecars, the map switches to them
		Assert.Equal(animations, await vm.ExtractAnimatedTilesAsync(village, switchMaps: true));
		Assert.Empty(village.Animations);
		var lib = s.Project.SpriteLibraries.Single(l => l.Folder == MainViewModel.AnimatedTilesFolder);
		Assert.Equal(animations, lib.Tiles.Count);
		var first = lib.TileImage(0)!;
		Assert.True(File.Exists(Path.Combine(root, first)));
		Assert.True(File.Exists(Path.Combine(root, AnimationFile.PathFor(first))));
		var tiles = map.Map.LayersOf<TileLayer>().Single();
		Assert.Contains(Tileset.LibraryPrefix + lib.Id, tiles.Tilesets);
		// the map looks the same as before (at the same time)
		Assert.Equal(before.Pixels, map.Editor.Renderer.RenderMap(new RenderOptions { Time = 0 }).Pixels);
		// undo puts the map back on the grid tiles
		vm.UndoCommand.Execute(null);
		Assert.DoesNotContain(tiles.Cells, c => c != 0 && tiles.Tilesets[TileLayer.SetOf(c)].StartsWith(Tileset.LibraryPrefix));
		vm.RedoCommand.Execute(null);

		// ---- the palette paints them: the library is a tileset of images
		map.SelectLayer(tiles);
		await Settle();
		vm.Palette.SelectedTileset = vm.Palette.Tilesets.Single(t => t.Library == lib);
		await Settle();
		Assert.True(vm.Palette.IsCollection);
		Assert.Equal(animations, vm.Palette.LibraryTiles.Count);
		Assert.NotNull(vm.Palette.Stamp);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "160_library_tiles.png"));

		// ---- make a terrain (and a surface to draw on) from a grid tile
		vm.Palette.SelectedTileset = village;
		vm.Palette.TileSelection = new Avalonia.PixelRect(0, 0, 2, 2);
		await Settle();
		vm.MakeTerrainCommand.Execute(null);
		var dialog = Assert.IsType<MakeTerrainDialogViewModel>(vm.Dialogs[^1]);
		dialog.Name = "Wall";
		dialog.AsSurface = true;
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var set = s.Project.TerrainSets[0];
		var wall = set.Terrains[^1];
		Assert.Equal("Wall", wall.Name);
		Assert.StartsWith(MakeTerrainDialogViewModel.TexturesFolder, wall.Texture);
		Assert.Equal(32, Png.Decode(await File.ReadAllBytesAsync(Path.Combine(root, wall.Texture!))).Width);
		var surface = s.Project.Surface(wall.Surface)!;
		Assert.Same(surface, wall.SurfaceLook);
		Assert.Equal(wall.Texture, surface.Layers.Single().Image);
		var setTab = Assert.IsType<TerrainSetTabViewModel>(vm.ActiveDocument);
		Assert.Equal("Wall", setTab.SelectedTerrain?.Name);
		Assert.True(setTab.SelectedTerrain!.HasSurface);

		// switching terrains doesn't carry the wall's surface over to the next one
		setTab.SelectedTerrain = setTab.Terrains.Single(t => t.Name == "Water");
		await Settle();
		Assert.Null(set.Terrains.Single(t => t.Name == "Water").Surface);

		await vm.SaveAllCommand.ExecuteAsync(null);
		Assert.False(s.IsDirty);
		var again = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.NotNull(again.Project.SpriteSheet(first));
		Assert.NotNull(again.Project.TerrainSets[0].Terrains.Single(t => t.Name == "Wall").SurfaceLook);
	}
}
