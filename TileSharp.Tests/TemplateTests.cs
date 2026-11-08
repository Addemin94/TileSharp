using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Templates;

namespace TileSharp.Tests;

public class TemplateTests
{
	[Fact]
	public void Empty_template_is_a_project_file_and_a_terrain_set()
	{
		var (project, files) = ProjectTemplates.Create("Blank", ProjectTemplate.Empty);
		Assert.Equal([Project.FileName, "terrains/basic.tsterrain"], files.Select(f => f.Path));
		Assert.Equal("Blank", ProjectFile.Read(files[0].Data).Name);
		Assert.Equal(4, TerrainSetFile.Read(files[1].Data).Terrains.Count);
		Assert.NotEmpty(project.ExportProfiles);
	}

	[Fact]
	public void Starter_template_has_art_animations_and_a_sample_map_that_renders()
	{
		var (project, files) = ProjectTemplates.Create("My Game", ProjectTemplate.Starter);
		var byPath = files.ToDictionary(f => f.Path, f => f.Data);
		Assert.Equal("My Game", ProjectFile.Read(byPath[Project.FileName]).Name);
		var tileset = project.Tilesets.Single();
		Assert.Equal(9, tileset.Animations.Count);
		var sheetImage = Png.Decode(byPath[tileset.Image]);
		Assert.Equal((256, 224), (sheetImage.Width, sheetImage.Height)); // 16 x 14 tiles
		int tileCount = tileset.Columns(sheetImage.Width) * tileset.Rows(sheetImage.Height);
		Assert.All(tileset.Animations, kv =>
		{
			Assert.InRange(kv.Key, 0, tileCount - 1);
			Assert.All(kv.Value.Frames, f => Assert.InRange(f.TileId, 0, tileCount - 1));
		});
		Assert.Equal(3, project.SpriteSheets.Count);

		// every image a project setting points at exists and decodes
		var assets = new AssetCache();
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));
		foreach (var path in project.Tilesets.Select(t => t.Image)
			         .Concat(project.TerrainSets.SelectMany(s => s.Terrains).Select(t => t.Texture).OfType<string>())
			         .Concat(project.SpriteSheets.Select(s => s.Path)))
			Assert.NotNull(assets.Image(path));
		var sheet = project.SpriteSheet("art/props/slime.png")!;
		Assert.Equal(sheet.FrameWidth * sheet.FrameCount, assets.Image(sheet.Path)!.Width);

		// the sample map uses all of it and every sprite it places exists
		var map = MapFile.Read(byPath["maps/village.tsmap"]);
		Assert.Equal(["terrain", "tiles", "objects", "objects"], map.Layers.Select(l => l.TypeName));
		Assert.All(map.AllObjects.Where(o => o.Kind == ObjectKind.Sprite), o => Assert.NotNull(assets.Image(o.Sprite!)));
		Assert.NotNull(map.FindObject("start"));
		Assert.True(map.WrapX && map.WrapY); // the sample is seamless
		Assert.Contains(map.AllObjects, o => o.Sprite == "art/props/campfire.png");
		Assert.True(map.AllObjects.Count(o => o.Kind == ObjectKind.Sprite) > 40);

		var image = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { IncludeObjects = true });
		Assert.Equal((640, 480), (image.Width, image.Height));
		Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(255, image.Get(i * 6 % 640, i * 4 % 480).A)); // no holes
		// rendered one map-width to the left, it looks the same: the edges meet
		var shifted = new Image32(640, 480);
		new MapRenderer(map, project, assets).Render(shifted, -640, -480, new RenderOptions { IncludeObjects = true });
		Assert.Equal(image.Pixels, shifted.Pixels);

		// the pond is animated: its waves move, the shore doesn't, and the renderer reports it
		var pond = new Image32(96, 64);
		var later = new Image32(96, 64);
		var seen = new List<(object key, int frame)>();
		var renderer = new MapRenderer(map, project, assets);
		renderer.Render(pond, 31 * 16 - 48, 23 * 16 - 32, new RenderOptions { Time = 0, Animated = (k, f) => seen.Add((k, f)) });
		renderer.Render(later, 31 * 16 - 48, 23 * 16 - 32, new RenderOptions { Time = 3 * WaveAnimation.FrameMs });
		Assert.Contains(seen, s => s.key == WaveAnimation.Instance && s.frame == 0);
		Assert.NotEqual(pond.Pixels, later.Pixels);
		var again = new Image32(96, 64);
		renderer.Render(again, 31 * 16 - 48, 23 * 16 - 32, new RenderOptions { Time = WaveAnimation.Frames * WaveAnimation.FrameMs });
		Assert.Equal(pond.Pixels, again.Pixels); // the loop comes back round

		if (Environment.GetEnvironmentVariable("TILESHARP_SHOTS") is { } shots)
		{
			Directory.CreateDirectory(shots);
			File.WriteAllBytes(Path.Combine(shots, "50_starter_village.png"), Png.Encode(image));
			File.WriteAllBytes(Path.Combine(shots, "51_starter_tiles.png"), byPath["art/tiles/village.png"]);
		}
	}
}
