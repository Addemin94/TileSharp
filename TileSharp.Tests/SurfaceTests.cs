using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Surfaces: looks built from your own drawn layers, placed by distance from the terrain's edge.</summary>
public class SurfaceTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Blue = new(20, 40, 200), Sand = new(230, 210, 120), Red = new(220, 20, 20), Green = new(20, 200, 20);

	static Image32 Solid(int w, int h, params Rgba[] frames)
	{
		var img = new Image32(w * frames.Length, h);
		for (int f = 0; f < frames.Length; f++)
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
					img.Set(f * w + x, y, frames[f]);
		return img;
	}

	/// <summary>
	/// An 8 x 8 grass map with a water lake (corners 2..6 inside), the water drawn with <paramref name="surface"/>.
	/// </summary>
	static (MapDocument map, Project project, AssetCache assets) Lake(Surface surface, EdgeShape shape = EdgeShape.Smooth)
	{
		var project = Project.CreateDefault("P");
		project.Surfaces.Add(surface);
		var water = project.TerrainSets[0].Terrains[3];
		water.Surface = surface.Id;
		water.Edge = TerrainEdge.Default with { Shape = shape };
		project.ApplySurfaces();
		var map = new MapDocument(8, 8) { TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", project.TerrainSets[0].Id);
		Array.Fill(ground.Corners, (byte)1);
		for (int y = 2; y <= 6; y++)
			for (int x = 2; x <= 6; x++)
				ground.Corners[y * map.CornersW + x] = 4;
		map.Layers.Add(ground);
		return (map, project, new AssetCache());
	}

	[Fact]
	public void Surfaces_are_files_and_terrains_link_to_them()
	{
		var surface = new Surface { Id = "pond", Name = "Pond" };
		surface.Layers.Add(new SurfaceLayer { Name = "Water", Image = "surfaces/pond_water.png" });
		surface.Layers.Add(new SurfaceLayer { Name = "Bubbles", Image = "surfaces/bubble.png", Layout = SurfaceLayout.Scatter, From = 3, Density = 0.2f, Opacity = 0.5f });
		surface.Layers.Add(new SurfaceLayer { Name = "Waves", Image = "surfaces/waves.png", From = 2, SpeedX = 6, SpeedY = -2, Visible = false });
		var back = SurfaceFile.Read(SurfaceFile.Write(surface), "surfaces/pond.tssurface");
		Assert.Equal(SurfaceFile.Write(surface), SurfaceFile.Write(back));
		Assert.Equal(SurfaceLayout.Scatter, back.Layers[1].Layout);
		Assert.Equal((6f, -2f, false), (back.Layers[2].SpeedX, back.Layers[2].SpeedY, back.Layers[2].Visible));

		var (_, project, _) = Lake(surface);
		var setText = System.Text.Encoding.UTF8.GetString(TerrainSetFile.Write(project.TerrainSets[0]));
		Assert.Contains("\"surface\": \"pond\"", setText);
		Assert.Contains(ProjectFile.Files(project), f => f.Path == "surfaces/pond.tssurface");
		Assert.Same(surface, project.TerrainSets[0].Terrains[3].SurfaceLook);
	}

	[Fact]
	public void Distances_from_the_edge_count_up_inside_and_down_outside()
	{
		foreach (var shape in Enum.GetValues<EdgeShape>())
		{
			// the top half of a cell holds the terrain
			var d = MaskTiles.Distances(MaskTiles.TopLeft | MaskTiles.TopRight, 0, 16, TerrainEdge.Default with { Shape = shape, Roughness = 0 });
			Assert.True(d[2 * 16 + 8] > d[6 * 16 + 8], shape.ToString()); // deeper further from the edge
			Assert.True(d[2 * 16 + 8] >= 0);
			Assert.True(d[13 * 16 + 8] < 0);
			Assert.True(d[13 * 16 + 8] < d[9 * 16 + 8]);
		}
	}

	[Fact]
	public void Layers_draw_by_distance_repeat_scatter_drift_and_animate()
	{
		var surface = new Surface { Id = "lake", Name = "Lake" };
		surface.Layers.Add(new SurfaceLayer { Name = "Body", Image = "body.png" });
		surface.Layers.Add(new SurfaceLayer { Name = "Beach", Image = "sand.png", From = -3, To = -1 });
		var (map, project, assets) = Lake(surface);
		assets.Set("body.png", Solid(8, 8, Blue));
		assets.Set("sand.png", Solid(8, 8, Sand));
		var img = new MapRenderer(map, project, assets).RenderMap();
		Assert.Equal(Blue, img.Get(64, 64)); // the middle of the lake
		var grass = img.Get(8, 8);
		Assert.NotEqual(Sand, grass);
		// on a row through the lake: grass, sand just outside the water, then water
		var row = Enumerable.Range(0, 128).Select(x => img.Get(x, 64)).ToList();
		int firstBlue = row.IndexOf(Blue);
		Assert.InRange(firstBlue, 24, 48);
		Assert.Equal(Sand, row[firstBlue - 1]);
		Assert.NotEqual(Sand, row[firstBlue - 5]);

		// an animated body: its frames play
		project.SpriteSheets.Add(new SpriteSheet { Path = "body.png", FrameWidth = 8, FrameHeight = 8, Durations = [100, 100] });
		assets.Set("body.png", Solid(8, 8, Blue, Red));
		var renderer = new MapRenderer(map, project, assets);
		Assert.Equal(Blue, renderer.RenderMap(new RenderOptions { Time = 0 }).Get(64, 64));
		Assert.Equal(Red, renderer.RenderMap(new RenderOptions { Time = 150 }).Get(64, 64));

		// a drifting layer: one dot moving right, 8 px a second
		project.SpriteSheets.Clear();
		var dot = new Image32(8, 8);
		dot.Set(0, 0, Green);
		assets.Set("dot.png", dot);
		surface.Layers.Add(new SurfaceLayer { Name = "Drift", Image = "dot.png", From = 4, SpeedX = 8 });
		bool GreenAt(Image32 i, int x) => i.Get(x, 64) == Green;
		var still = renderer.RenderMap(new RenderOptions { Time = 0 });
		var moved = renderer.RenderMap(new RenderOptions { Time = 250 });
		Assert.True(GreenAt(still, 64));
		Assert.True(GreenAt(moved, 66));
		Assert.False(GreenAt(moved, 64));

		// scattered copies: none at 0 %, some at 100 %
		surface.Layers.RemoveAt(2);
		var bubble = Solid(2, 2, Green);
		assets.Set("bubble.png", bubble);
		var scatter = new SurfaceLayer { Name = "Bubbles", Image = "bubble.png", Layout = SurfaceLayout.Scatter, From = 0, Density = 0 };
		surface.Layers.Add(scatter);
		int Greens(Image32 i) => Enumerable.Range(0, i.Width * i.Height).Count(k => i.Get(k % i.Width, k / i.Width) == Green);
		Assert.Equal(0, Greens(renderer.RenderMap()));
		scatter.Density = 1;
		Assert.True(Greens(renderer.RenderMap()) > 50);
	}

	[Fact]
	public void Static_tiles_animate_when_their_image_has_frames()
	{
		var project = Project.CreateDefault("P");
		var set = project.TerrainSets[0];
		set.Tiles[TerrainCorners.Of(TerrainCorners.Full, 4, 4)] = [new TileRef("sheet.png", 0, 0)];
		project.SpriteSheets.Add(new SpriteSheet { Path = "sheet.png", FrameWidth = 16, FrameHeight = 16, Durations = [100, 100] });
		var assets = new AssetCache();
		assets.Set("sheet.png", Solid(16, 16, Blue, Red));
		var map = new MapDocument(2, 2) { TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", set.Id);
		Array.Fill(ground.Corners, (byte)4);
		map.Layers.Add(ground);
		var r = new MapRenderer(map, project, assets);
		Assert.Equal(Blue, r.RenderMap(new RenderOptions { Time = 0 }).Get(8, 8));
		Assert.Equal(Red, r.RenderMap(new RenderOptions { Time = 150 }).Get(8, 8));
	}

	[AvaloniaFact]
	public async Task A_surface_is_drawn_layer_by_layer_and_used_by_a_terrain()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-surface-" + Guid.NewGuid().ToString("N")[..8]);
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
		var s = vm.Session!;
		var set = s.Project.TerrainSets[0];
		var setTab = (await vm.OpenTerrainSetAsync(set))!;
		var water = setTab.Terrains.Single(t => t.Name == "Water");
		setTab.SelectedTerrain = water;
		await Settle();

		// a new surface for the water: empty, nothing made for you
		await water.NewSurfaceCommand.ExecuteAsync(null);
		await Settle();
		var tab = Assert.IsType<SurfaceTabViewModel>(vm.ActiveDocument);
		var surface = tab.Surface;
		Assert.Empty(surface.Layers);
		Assert.Equal(surface.Id, set.Terrains.Single(t => t.Name == "Water").Surface);

		// a body and a beach; Draw makes a blank image and opens it in the pixel editor
		tab.AddLayerCommand.Execute("Body");
		var body = tab.SelectedLayer!;
		await body.DrawCommand.ExecuteAsync(null);
		await Settle();
		var image = Assert.IsType<ImageTabViewModel>(vm.ActiveDocument);
		Assert.Equal(body.Layer.Image, image.Path);
		Assert.True(image.Seamless); // a repeated layer tiles
		Assert.Equal("Surface layer", image.Kind);
		// "draw" it: a blue, then make it two frames
		var blue = Solid(16, 16, Blue);
		s.Assets.SetLive(image.Path, blue);
		await File.WriteAllBytesAsync(Path.Combine(root, image.Path), Png.Encode(blue));
		vm.ActiveDocument = tab;
		tab.AddLayerCommand.Execute("Beach");
		var beach = tab.SelectedLayer!;
		Assert.Equal((-3, -1), (beach.From, beach.To));
		await beach.DrawCommand.ExecuteAsync(null);
		s.Assets.SetLive(beach.Layer.Image!, Solid(8, 8, Sand));
		vm.ActiveDocument = tab;
		beach.From = -4;
		await Settle();
		Assert.Equal(["Beach", "Body"], tab.Layers.Select(l => l.Name)); // top first
		var map = vm.MapTabs.First();
		var picture = map.Editor.Renderer.RenderMap();
		Assert.Contains(Enumerable.Range(0, picture.Width * picture.Height), k => picture.Get(k % picture.Width, k / picture.Width) == Blue);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "170_surface_editor.png"));

		// undo: the beach went back to -3
		vm.UndoCommand.Execute(null);
		Assert.Equal(-3, surface.Layers.Single(l => l.Name == "Beach").From);

		// saved in its own file; the terrain set keeps just the link
		await vm.SaveAllCommand.ExecuteAsync(null);
		Assert.False(s.IsDirty);
		var saved = SurfaceFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, surface.Path!)));
		Assert.Equal(["Body", "Beach"], saved.Layers.Select(l => l.Name));
		var again = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.Equal(surface.Id, again.Project.TerrainSets[0].Terrains.Single(t => t.Name == "Water").SurfaceLook?.Id);

		// the terrain set editor: the water is drawn with it; its own look settings are hidden, its edge shape isn't
		await vm.OpenTerrainSetAsync(set);
		setTab.SelectedTerrain = setTab.Terrains.Single(t => t.Name == "Water");
		await Settle();
		Assert.False(setTab.SelectedTerrain!.OwnLook);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "171_terrain_uses_surface.png"));

		// deleting the surface: the water goes back to its own look
		var deleting = vm.DeleteSurfaceAsync(surface);
		await Settle();
		((ConfirmDialogViewModel)vm.Dialogs[^1]).AnswerCommand.Execute("0");
		Assert.True(await deleting);
		Assert.Null(set.Terrains.Single(t => t.Name == "Water").Surface);
		Assert.False(File.Exists(Path.Combine(root, surface.Path!)));
	}
}
