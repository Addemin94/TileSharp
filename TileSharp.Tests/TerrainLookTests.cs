using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Templates;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>How terrains look: edge shape, roughness, spread, rim, shadow, liquid bands, drawing order.</summary>
public class TerrainLookTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	/// <summary>A 6 x 6 map of grass with a 2 x 2 block of dirt corners in the middle, rendered.</summary>
	static Image32 Render(Action<TerrainSet> tweak, byte middle = 2)
	{
		var project = Project.CreateDefault("T"); // Grass, Dirt, Stone, Water (plain colours)
		var set = project.TerrainSets[0];
		tweak(set);
		var map = new MapDocument(6, 6) { TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", set.Id);
		Array.Fill(ground.Corners, (byte)1);
		for (int y = 2; y <= 4; y++)
			for (int x = 2; x <= 4; x++)
				ground.Corners[y * map.CornersW + x] = middle;
		map.Layers.Add(ground);
		return new MapRenderer(map, project, new AssetCache()).RenderMap();
	}

	static int Count(Image32 img, Rgba c)
	{
		int n = 0;
		for (int y = 0; y < img.Height; y++)
			for (int x = 0; x < img.Width; x++)
				if (img.Get(x, y) == c)
					n++;
		return n;
	}

	static readonly Rgba Dirt = new(138, 108, 70);

	[Fact]
	public void Edge_settings_change_the_look_and_the_defaults_keep_it()
	{
		var original = Render(_ => { });
		Assert.Equal(original.Pixels, Render(s => s.Terrains[1].Edge = TerrainEdge.Default).Pixels);

		// spread: more of the cell, or less
		int dirt = Count(original, Dirt);
		Assert.True(Count(Render(s => s.Terrains[1].Edge = TerrainEdge.Default with { Spread = 0.2f }), Dirt) > dirt * 1.2);
		Assert.True(Count(Render(s => s.Terrains[1].Edge = TerrainEdge.Default with { Spread = -0.2f }), Dirt) < dirt * 0.8);

		// smooth: no noise, so the shape is symmetric left to right
		var smooth = Render(s => s.Terrains[1].Edge = TerrainEdge.Default with { Shape = EdgeShape.Smooth });
		for (int y = 0; y < smooth.Height; y++)
			for (int x = 0; x < smooth.Width / 2; x++)
				Assert.Equal(smooth.Get(x, y) == Dirt, smooth.Get(smooth.Width - 1 - x, y) == Dirt);

		// blocky: square quarters, the dirt is exactly the 2 x 2 middle cells plus a quarter-cell border
		var blocky = Render(s => s.Terrains[1].Edge = TerrainEdge.Default with { Shape = EdgeShape.Blocky, RimWidth = 0 });
		Assert.Equal(48 * 48, Count(blocky, Dirt));
		Assert.Equal(Dirt, blocky.Get(24, 24));
		Assert.NotEqual(Dirt, blocky.Get(22, 40));

		// a shadow darkens a band just outside the edge
		var shadow = Render(s => s.Terrains[1].Edge = TerrainEdge.Default with { Shape = EdgeShape.Smooth, ShadowWidth = 0.2f, ShadowOpacity = 0.6f });
		var grass = new Rgba(76, 128, 64);
		Assert.True(Count(shadow, grass) < Count(smooth, grass) - 100);
	}

	[Fact]
	public void Drawing_order_decides_which_terrain_is_on_top_and_settings_are_saved()
	{
		// stone corners in a grass field: by default stone (later) draws over grass; with grass given priority it's the other way round
		var normal = Render(_ => { }, middle: 3);
		var flipped = Render(s => s.Terrains[0].Priority = 5, middle: 3);
		Assert.NotEqual(normal.Pixels, flipped.Pixels);

		var project = Project.CreateDefault("T");
		var water = project.TerrainSets[0].Terrains[3];
		water.Edge = new TerrainEdge(EdgeShape.Blocky, 0.5f, 3, 0.1f, 0.05f, 0.12f, 0.4f, 0.1f, 0.2f, 2);
		water.Priority = 7;
		water.Waves = false;
		var back = TerrainSetFile.Read(TerrainSetFile.Write(project.TerrainSets[0])).Terrains;
		Assert.Equal(water.Edge, back[3].Edge);
		Assert.Equal(7, back[3].Priority);
		Assert.False(back[3].Waves);
		// untouched terrains keep a tidy file: no edge settings written
		Assert.DoesNotContain("\"edge\"", System.Text.Encoding.UTF8.GetString(ProjectFile.Write(Project.CreateDefault("T"))));
	}

	/// <summary>
	/// The edge shapes as TileSharp drew them before terrains had look settings: the defaults must still give exactly
	/// these, so no existing map changes.
	/// </summary>
	static byte[] OriginalMask(TerrainStyle style, int mask, int variant, int t)
	{
		var tile = new byte[t * t];
		float tl = (mask & 8) != 0 ? 1 : 0, tr = (mask & 4) != 0 ? 1 : 0, br = (mask & 2) != 0 ? 1 : 0, bl = (mask & 1) != 0 ? 1 : 0;
		var rng = new Random(mask * 7919 + variant * 104729 + (int)style * 1299709 + t);
		for (int y = 0; y < t; y++)
		{
			float v = (y + 0.5f) / t;
			for (int x = 0; x < t; x++)
			{
				float u = (x + 0.5f) / t;
				float f = tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v;
				float fade = MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.PI * v);
				f += ((float)rng.NextDouble() - 0.5f) * 0.35f * fade;
				double r = rng.NextDouble();
				tile[y * t + x] = style == TerrainStyle.Animated
					? (byte)(f > 0.8f ? (r < 0.012 ? 4 : 3) : f > 0.5f ? (r < 0.006 ? 5 : 2) : f > 0.42f ? 1 : 0)
					: (byte)(f > 0.5f ? 2 : f > 0.43f ? 1 : 0);
			}
		}
		return tile;
	}

	[Fact]
	public void The_default_edges_are_the_original_ones()
	{
		Assert.Equal(0.35f, TerrainEdge.Default.Roughness);
		Assert.Equal(0.07f, TerrainEdge.Default.RimWidth);
		Assert.Equal(TerrainEdge.Default, new TerrainDef().Edge);
		foreach (var style in new[] { TerrainStyle.Texture, TerrainStyle.Animated })
			foreach (int ts in new[] { 16, 32 })
				for (int mask = 1; mask < 16; mask++)
					for (int variant = 0; variant < MaskTiles.Variants; variant++)
						Assert.Equal(OriginalMask(style, mask, variant, ts), MaskTiles.Get(style, mask, variant, ts, TerrainEdge.Default));
	}

	[AvaloniaFact]
	public async Task The_terrain_set_editor_previews_every_change()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-look-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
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
		var tab = (await vm.OpenTerrainSetAsync(vm.Session!.Project.TerrainSets[0]))!;
		await Settle();
		var dirt = tab.Terrains.Single(t => t.Name == "Dirt");
		tab.SelectedTerrain = dirt;
		await Settle();
		var preview = window.GetVisualDescendants().OfType<TerrainPreview>().Single(p => p.Name == "SetPreview");
		Assert.Equal(1, preview.BackgroundTerrain); // shown over grass
		var before = preview.Picture!.Pixels.ToArray();
		Assert.Contains("Draws over Grass", dirt.OrderText);

		// a shadow and blocky edges: the preview changes, the set is changed (and the maps re-render)
		dirt.ShadowWidth = 15;
		dirt.SetShapeCommand.Execute("Blocky");
		await Settle();
		Assert.Equal(EdgeShape.Blocky, project(vm).TerrainSets[0].Terrains[1].Edge.Shape);
		Assert.NotEqual(before, preview.Picture!.Pixels);
		Assert.True(tab.IsDirty);
		dirt.ResetEdgeCommand.Execute(null);
		Assert.True(dirt.IsDefaultEdge);

		// drawing order: dirt goes under grass
		tab.MoveDrawOrderCommand.Execute("down");
		Assert.Contains("Drawn under everything", tab.SelectedTerrain!.OrderText);
		Assert.True(project(vm).TerrainSets[0].Terrains[0].Priority > project(vm).TerrainSets[0].Terrains[1].Priority);
		tab.MoveDrawOrderCommand.Execute("up");
		Assert.All(project(vm).TerrainSets[0].Terrains, t => Assert.Equal(0, t.Priority)); // the set's own order again

		// animated terrains: water without waves; saving writes the set's own file
		var water = tab.Terrains.Single(t => t.Name == "Water");
		tab.SelectedTerrain = water;
		water.Waves = false;
		await Settle();
		Assert.False(project(vm).TerrainSets[0].Terrains[3].Waves);
		await vm.SaveCommand.ExecuteAsync(null);
		Assert.False(tab.IsDirty);
		Assert.Contains("\"waves\": false", File.ReadAllText(Path.Combine(parent, "Village", project(vm).TerrainSets[0].Path!)));

		static Project project(MainViewModel m) => m.Session!.Project;
	}
}
