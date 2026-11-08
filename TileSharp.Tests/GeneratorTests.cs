using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using TileSharp.Core.Generation;
using TileSharp.Core.Model;
using TileSharp.Core.Structures;
using TileSharp.Core.Templates;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;
using Avalonia.VisualTree;

namespace TileSharp.Tests;

/// <summary>The map generator: terrain bands, then rules (structures, roads, sprites, details) in order.</summary>
public class GeneratorTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	/// <summary>The starter project with a 3 x 5 house structure (red roof over stone walls) in its library.</summary>
	static Project StarterWithHouse()
	{
		var (project, _) = ProjectTemplates.Create("Gen", ProjectTemplate.Starter);
		var house = new Structure { Id = "house", Name = "House" };
		house.Resize(3, 5);
		int[] ids = [32, 33, 34, 48, 49, 50, 64, 65, 66, 0, 4, 0, 16, 20, 16];
		for (int i = 0; i < ids.Length; i++)
			house[i % 3, i / 3] = house.MakeCell("village", ids[i]);
		var lib = StructureLibrary.For(project);
		lib.Structures.Add(house);
		lib.Save();
		return project;
	}

	static GeneratorSettings Settings(Project project, params GenRule[] rules)
	{
		var set = project.TerrainSets[0];
		return new GeneratorSettings
		{
			Width = 60, Height = 44, Seed = 1234, TerrainSetId = set.Id, FeatureSize = 14,
			Bands = MapGenerator.DefaultBands(set), Rules = rules.ToList(),
		};
	}

	[Fact]
	public void Terrain_is_repeatable_follows_the_coverage_and_tiles_when_wrapping()
	{
		var project = StarterWithHouse();
		var s = Settings(project);
		var a = MapGenerator.Generate(s, project);
		var b = MapGenerator.Generate(s, project);
		var ground = a.Layers.OfType<TerrainLayer>().Single();
		Assert.Equal(ground.Corners, b.Layers.OfType<TerrainLayer>().Single().Corners);

		// the starter set is Grass, Dirt, Cobblestone, Water: water is the lowest band at about a fifth
		byte water = (byte)(project.TerrainSets[0].Terrains.FindIndex(t => t.Style == TerrainStyle.Animated) + 1);
		double share = ground.Corners.Count(c => c == water) / (double)ground.Corners.Length;
		Assert.InRange(share, 0.12, 0.28);
		Assert.NotEqual(ground.Corners, MapGenerator.Generate(new GeneratorSettings
		{
			Width = 60, Height = 44, Seed = 99, TerrainSetId = s.TerrainSetId, FeatureSize = 14, Bands = s.Bands,
		}, project).Layers.OfType<TerrainLayer>().Single().Corners);

		// the noise repeats exactly with its period, so wrapping maps have no seam
		var noise = new PeriodicNoise(5);
		Assert.Equal(noise.Sample(0.3, 1.7, 4, 3), noise.Sample(4.3, 4.7, 4, 3), 9);

		// an island keeps its edges under water
		var island = MapGenerator.Generate(new GeneratorSettings
		{
			Width = 40, Height = 40, Seed = 3, TerrainSetId = s.TerrainSetId, Shape = LandShape.Island, Bands = s.Bands,
		}, project);
		var ig = island.Layers.OfType<TerrainLayer>().Single();
		Assert.Equal(water, island.GetCorner(ig, 0, 0));
		Assert.Equal(water, island.GetCorner(ig, 40, 40));
		Assert.NotEqual(water, island.GetCorner(ig, 20, 20));
	}

	[Fact]
	public void Rules_place_structures_connect_them_with_roads_and_keep_props_where_they_belong()
	{
		var project = StarterWithHouse();
		var set = project.TerrainSets[0];
		byte grass = 1, dirt = 2;
		Assert.Equal(dirt, MapGenerator.DefaultRoadTerrain(set));
		var s = Settings(project,
			new StructureRule("house", grass, 4, 3, Where.AwayFromWater, 1),
			new RoadRule(dirt, 1, ConnectStructures: true, ThroughRoads: 1),
			new ScatterRule(["art/props/tree.png", "art/props/pine.png"], grass, 0.7, 14, 0.5, Where.AwayFromRoads, 1),
			new ScatterRule(["art/props/barrel.png"], 0, 0.8, 10, 0, Where.NearStructures, 1),
			new DetailRule("village", [Id(0, 7), Id(1, 7)], grass, 0.05, Where.AwayFromRoads, 0));
		var map = MapGenerator.Generate(s, project);
		Assert.Equal(["terrain", "tiles", StructureLayer.Type, "objects"], map.Layers.Select(l => l.TypeName));
		var ground = map.Layers.OfType<TerrainLayer>().Single();
		var structures = map.Layers.OfType<StructureLayer>().Single().Placements;
		var props = map.Layers.OfType<ObjectLayer>().Single().Objects;

		// houses: on grass, apart from each other, each with a road at its door
		Assert.InRange(structures.Count, 2, 4);
		foreach (var p in structures)
		{
			foreach (var q in structures.Where(q => q != p))
				Assert.True(Math.Abs(p.X - q.X) >= 3 + 3 || Math.Abs(p.Y - q.Y) >= 5 + 3, "houses keep their spacing");
			int doorX = p.X + 1, doorY = p.Y + 5;
			bool road = Enumerable.Range(0, 2).Any(dy => Enumerable.Range(0, 2).Any(dx => map.GetCorner(ground, doorX + dx, doorY + dy) == dirt));
			Assert.True(road, $"a road reaches the door of the house at {p.X},{p.Y}");
		}
		// a road crosses the map from edge to edge
		Assert.Contains(Enumerable.Range(0, map.Height + 1), y => map.GetCorner(ground, 0, y) == dirt);
		Assert.Contains(Enumerable.Range(0, map.Height + 1), y => map.GetCorner(ground, map.Width, y) == dirt);

		// trees on grass, not on roads; barrels near the houses
		var trees = props.Where(o => o.Sprite!.Contains("tree") || o.Sprite.Contains("pine")).ToList();
		Assert.True(trees.Count > 20, $"a woodland ({trees.Count} trees)");
		Assert.All(trees, o =>
		{
			int cx = (int)(o.X / 16), cy = (int)(o.Y / 16);
			for (int dy = 0; dy <= 1; dy++)
				for (int dx = 0; dx <= 1; dx++)
					Assert.Equal(grass, map.GetCorner(ground, cx + dx, cy + dy));
		});
		var barrels = props.Where(o => o.Sprite!.Contains("barrel")).ToList();
		Assert.NotEmpty(barrels);
		Assert.All(barrels, o =>
		{
			int cx = (int)(o.X / 16), cy = (int)(o.Y / 16);
			Assert.Contains(structures, p => cx >= p.X - 1 && cx <= p.X + 3 && cy >= p.Y - 1 && cy <= p.Y + 5);
		});
		Assert.Contains(map.Layers.OfType<TileLayer>().Single().Cells, c => c != 0);

		// the same settings round-trip through the project data
		var back = GeneratorSettings.FromJson(s.ToJson());
		Assert.Equal(s.Rules, back.Rules, new RuleComparer());
		Assert.Equal(s.Bands, back.Bands);
		Assert.Equal(map.Layers.OfType<TerrainLayer>().Single().Corners, MapGenerator.Generate(back, project).Layers.OfType<TerrainLayer>().Single().Corners);
	}

	[Fact]
	public void Big_maps_generate_quickly_and_render_an_overview()
	{
		// 2560 x 1440 cells: 3.7 million cells, 40960 x 23040 px
		var project = StarterWithHouse();
		var s = Settings(project,
			new StructureRule("house", 1, 60, 6, Where.AwayFromWater, 2),
			new RoadRule(2, 1, ConnectStructures: true, ThroughRoads: 2),
			new ScatterRule(["art/props/tree.png", "art/props/pine.png"], 1, 0.5, 16, 0.6, Where.AwayFromRoads, 1),
			new DetailRule("village", [Id(0, 7), Id(1, 7)], 1, 0.02));
		s.Width = 2560;
		s.Height = 1440;
		s.FeatureSize = 120;
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var map = MapGenerator.Generate(s, project);
		var generated = clock.Elapsed;
		Assert.Equal((2560, 1440), (map.Width, map.Height));
		Assert.True(map.Layers.OfType<StructureLayer>().Single().Placements.Count >= 40);
		Assert.True(map.Layers.OfType<ObjectLayer>().Single().Objects.Count > 50_000);
		Assert.Contains(map.Layers.OfType<TerrainLayer>().Single().Corners, c => c == 2); // roads

		// the overview: one pixel per cell, everything in it
		var assets = new Core.Rendering.AssetCache();
		var (_, files) = ProjectTemplates.Create("Gen", ProjectTemplate.Starter);
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Core.Imaging.Png.Decode(f.Data));
		clock.Restart();
		var overview = new Core.Rendering.MapRenderer(map, project, assets).RenderOverview();
		var rendered = clock.Elapsed;
		Assert.Equal((2560, 1440), (overview.Width, overview.Height));
		Assert.All(Enumerable.Range(0, 200), i => Assert.Equal(255, overview.Get(i * 97 % 2560, i * 31 % 1440).A));
		Console.WriteLine($"BIG: generated in {generated.TotalSeconds:0.0} s, overview in {rendered.TotalSeconds:0.00} s");
		Assert.True(generated < TimeSpan.FromSeconds(60), $"generated in {generated}");

		// and a newer request can stop it
		using var cancel = new CancellationTokenSource();
		cancel.Cancel();
		Assert.ThrowsAny<OperationCanceledException>(() => MapGenerator.Generate(s, project, cancel.Token));
	}

	static int Id(int col, int row) => row * 16 + col;

	/// <summary>Records holding lists compare those by reference; compare them by content.</summary>
	sealed class RuleComparer : IEqualityComparer<GenRule>
	{
		public bool Equals(GenRule? a, GenRule? b) => (a, b) switch
		{
			(ScatterRule x, ScatterRule y) => x.Sprites.SequenceEqual(y.Sprites) && x with { Sprites = y.Sprites } == y,
			(DetailRule x, DetailRule y) => x.Tiles.SequenceEqual(y.Tiles) && x with { Tiles = y.Tiles } == y,
			_ => Equals((object?)a, b),
		};

		public int GetHashCode(GenRule r) => r.GetType().GetHashCode();
	}

	// ------------------------------------------------------------------ the view

	static async Task Settle()
	{
		for (int i = 0; i < 6; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	[AvaloniaFact]
	public async Task The_generate_view_previews_creates_a_map_and_remembers_its_rules()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-gen-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var project = vm.Session!.Project;
		var house = new Structure { Id = "house", Name = "House" };
		house.Resize(3, 5);
		int[] ids = [32, 33, 34, 48, 49, 50, 64, 65, 66, 0, 4, 0, 16, 20, 16];
		for (int i = 0; i < ids.Length; i++)
			house[i % 3, i / 3] = house.MakeCell("village", ids[i]);
		StructureLibrary.For(project).Structures.Add(house);
		StructureLibrary.For(project).Save();

		await vm.OpenGeneratorCommand.ExecuteAsync(null);
		var gen = vm.ActiveGenerator!;
		Assert.True(vm.HasGenerator);
		// suggested rules from what the project has: the house, roads, woods, barrels near houses, bushes, rocks
		Assert.IsType<StructureRuleItem>(gen.Rules[0]);
		Assert.IsType<RoadRuleItem>(gen.Rules[1]);
		Assert.Contains(gen.Rules, r => r is SpriteRuleItem { Sprite.Name: "tree", MixWith.Name: "pine" });
		Assert.Contains(gen.Rules, r => r is SpriteRuleItem { Sprite.Name: "barrel", Where.Value: Where.NearStructures });
		gen.Seed = 2024;
		gen.Width = 50;
		gen.Height = 36;
		gen.Name = "Valley";
		for (int i = 0; i < 100 && (gen.IsBusy || gen.Generated?.Width != 50 || gen.PreviewBitmap == null); i++)
			await Settle();
		Assert.NotNull(gen.PreviewBitmap);
		Assert.Contains("structures", gen.PreviewText);
		Directory.CreateDirectory(Shots);
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "97_generator.png"));

		// look around the preview: it fits, the wheel zooms around the pointer, dragging pans
		var preview = window.GetVisualDescendants().OfType<Controls.GeneratorPreview>().Single();
		Assert.True(preview.ShowsDetail); // a small map shows the real rendering straight away
		double fitZoom = preview.Zoom;
		var middle = preview.TranslatePoint(new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2), window)!.Value;
		window.MouseMove(middle);
		window.MouseWheel(middle, new Vector(0, 3));
		Assert.Equal(fitZoom * Math.Pow(1.25, 3), preview.Zoom, 6);
		var before = preview.Center;
		window.MouseDown(middle, MouseButton.Left);
		window.MouseMove(middle + new Point(-120, -60));
		window.MouseUp(middle + new Point(-120, -60), MouseButton.Left);
		Assert.Equal(before.X + 120 / preview.Zoom, preview.Center.X, 3);
		Assert.Matches(@"^cell \d+, \d+$", gen.HoverText);
		for (int i = 0; i < 5; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Assert.True(preview.RenderedChunks > 0);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "97b_generator_zoomed.png"));
		// another seed, same size: the view stays where it was
		var view = (preview.Center, preview.Zoom);
		async Task Regenerate(int seed)
		{
			var old = gen.Generated;
			gen.Seed = seed;
			for (int i = 0; i < 100 && (gen.Generated == old || gen.IsBusy); i++)
				await Settle();
		}
		await Regenerate(2025);
		Assert.Equal(view, (preview.Center, preview.Zoom));
		await Regenerate(2024);

		// a world of 2560 x 1440 cells: the overview when zoomed out, the real thing where you zoom in
		gen.Width = 2560;
		gen.Height = 1440;
		for (int i = 0; i < 400 && (gen.Generated?.Width != 2560 || gen.IsBusy); i++)
			await Settle();
		Assert.Equal(2560, gen.Generated!.Width);
		Assert.False(preview.ShowsDetail);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "97c_generator_world.png"));
		preview.SetView(new Point(1280 * 16, 720 * 16), 1);
		for (int i = 0; i < 10; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Assert.True(preview.ShowsDetail);
		Assert.True(preview.RenderedChunks > 0);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "97d_generator_world_zoomed.png"));
		gen.Width = 50;
		gen.Height = 36;
		for (int i = 0; i < 400 && (gen.Generated?.Width != 50 || gen.IsBusy); i++)
			await Settle();

		// a rule switched off is left out
		gen.Rules[0].Enabled = false;
		Assert.DoesNotContain(gen.Settings().Rules, r => r is StructureRule);
		gen.Rules[0].Enabled = true;

		await gen.CreateCommand.ExecuteAsync(null);
		await Settle();
		var file = Path.Combine(parent, "Village", "maps", "valley.tsmap");
		Assert.True(File.Exists(file));
		var map = MapFile.Read(await File.ReadAllBytesAsync(file));
		Assert.Equal((50, 36), (map.Width, map.Height));
		Assert.Contains(map.Layers, l => l is StructureLayer { Placements.Count: > 0 });
		Assert.Equal("maps/valley.tsmap", vm.ActiveTab?.Path);
		// the rules are kept in the project for next time
		Assert.Contains(MapGenerator.DataKey, await File.ReadAllTextAsync(Path.Combine(parent, "Village", Project.FileName)));
		var saved = GeneratorSettings.FromJson(project.PluginData[MapGenerator.DataKey]);
		Assert.Equal(2024, saved.Seed);
		Assert.Contains(saved.Rules, r => r is RoadRule);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "98_generated_map.png"));
	}

	[AvaloniaFact]
	public async Task A_huge_map_opens_and_shows_an_overview_when_zoomed_out()
	{
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-big-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var project = vm.Session!.Project;
		var set = project.TerrainSets[0];
		var big = MapGenerator.Generate(new GeneratorSettings
		{
			Width = 2560, Height = 1440, Seed = 8, TerrainSetId = set.Id, FeatureSize = 120, Bands = MapGenerator.DefaultBands(set),
			Rules = [new RoadRule(2, 1, false, 2), new ScatterRule(["art/props/tree.png"], 1, 0.4, 16, 0.6, Where.AwayFromRoads, 1)],
		}, project);
		await vm.Session.Workspace.WriteAsync("maps/world.tsmap", MapFile.Write(big));
		await vm.RefreshMapsAsync();
		await vm.OpenMapAsync("maps/world.tsmap");
		await Settle();
		var canvas = window.GetVisualDescendants().OfType<Controls.MapCanvas>().First();
		canvas.FitMap();
		var clock = System.Diagnostics.Stopwatch.StartNew();
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Assert.True(canvas.ShowsOverview, "zoomed out on 3.7 million cells: one overview picture, not thousands of chunks");
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "99_big_map_overview.png"));
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"first frames took {clock.Elapsed}");

		// zoomed in, the real chunks again, and the cache stays bounded
		canvas.SetView(new Point(1280 * 16, 720 * 16), 1);
		await Settle();
		Assert.False(canvas.ShowsOverview);
		for (int i = 0; i < 10; i++)
		{
			canvas.SetView(new Point(2000 + i * 3000, 720 * 16), 1); // across the map, a screen or more at a time
			for (int k = 0; k < 4; k++)
			{
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		Assert.True(vm.ActiveTab!.Editor.CachedChunks <= MapEditor.MaxCachedChunks);
		for (int k = 0; k < 30; k++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "99b_big_map_zoomed.png"));
	}
}
