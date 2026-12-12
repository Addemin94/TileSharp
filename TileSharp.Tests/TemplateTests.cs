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

	[Fact]
	public void Showcase_template_uses_every_feature_and_its_maps_render_and_export()
	{
		var (project, files) = ProjectTemplates.Create("Showcase", ProjectTemplate.Showcase);
		var byPath = files.ToDictionary(f => f.Path, f => f.Data);
		var assets = new AssetCache { Animations = project.SpriteSheet };
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));

		// the project: terrain kinds and looks, surfaces, types, templates, stamps, rules, structures, the generator
		Assert.Contains(project.TerrainSets, s => s.Kind == TerrainSetKind.Edges && s.CellTiles.Count == 32);
		var overworld = project.TerrainSets[0];
		Assert.Contains(overworld.Terrains, t => t.Style == TerrainStyle.Animated && t.Texture != null && project.SpriteSheet(t.Texture) != null);
		Assert.Contains(overworld.Terrains, t => t.SurfaceLook != null);
		Assert.Contains(overworld.Terrains, t => t.Priority != 0 && t.Edge.Shape == EdgeShape.Blocky);
		Assert.NotEmpty(overworld.Tiles);
		Assert.Single(project.Surfaces);
		Assert.Equal(["Direction", "Element"], project.Enums.Select(e => e.Name));
		Assert.Equal(4, project.ObjectClasses.Count);
		Assert.Equal(2, project.Templates.Count);
		Assert.Equal(2, project.Stamps.Count);
		Assert.Equal(2, project.AutoRules.Count);
		Assert.Contains(project.Tilesets[0].TileInfos.Values, i => i.Class == "Flower" && i.Probability < 1);
		Assert.Contains(project.SpriteCollisions.Values, c => c.Shapes?.Any(s => s.Kind == ShapeKind.Polygon) == true);
		Assert.Contains(project.SpriteLibraries, l => l.Folder == "tiles/animated" && l.Tiles.Count == 3);
		Assert.NotEmpty(project.SpriteLibraries[0].Tiles);
		var saved = ProjectFile.Read(byPath[Project.FileName]);
		Assert.Equal(["cottage", "pond"], Core.Structures.StructureLibrary.For(saved).Structures.Select(s => s.Id));
		Assert.True(saved.PluginData.ContainsKey(Core.Generation.MapGenerator.DataKey));
		Assert.Equal(new[] { "collision", "csv", "godot", "image", "json", "lua", "thumbnail", "tiled", "tmx" },
			project.ExportProfiles.SelectMany(p => p.Steps).Select(s => s.Kind).Distinct().Order());

		// every image a setting points at exists
		var images = project.Tilesets.Select(t => t.Image)
			.Concat(project.TerrainSets.SelectMany(s => s.Terrains).Select(t => t.Texture).OfType<string>())
			.Concat(project.TerrainSets.SelectMany(s => s.Tiles.Values.Concat(s.CellTiles.Values)).SelectMany(v => v).Select(r => r.Image))
			.Concat(project.Surfaces.SelectMany(s => s.Layers).Select(l => l.Image).OfType<string>())
			.Concat(project.SpriteSheets.Select(s => s.Path));
		Assert.All(images, path => Assert.NotNull(assets.Image(path)));

		// three maps in a world, between them every layer type, object kind and property type
		var world = WorldFile.Read(byPath["worlds/overworld.tsworld"]);
		Assert.Equal(["maps/village.tsmap", "maps/woodland.tsmap", "maps/wyrmlair.tsmap"], world.Maps.Select(m => m.Path));
		var maps = world.Maps.Select(m => MapFile.Read(byPath[m.Path], project, out _)).ToList();
		var layers = maps.SelectMany(m => m.Layers).ToList();
		Assert.Equal(["group", "image", "objects", "terrain", "tiles", "tilesharp.structures"], layers.Select(l => l.TypeName).Distinct().Order());
		Assert.Contains(layers, l => l.HasParallax && l.Tint != null && l.Opacity < 1);
		Assert.Contains(layers, l => !l.Visible);
		Assert.Contains(layers, l => l.Locked);
		Assert.Contains(maps, m => m.WrapX && m.WrapY);
		Assert.Contains(maps, m => m.WrapX && !m.WrapY && m.Background != null);
		var objects = maps.SelectMany(m => m.AllObjects).ToList();
		Assert.Equal(Enum.GetValues<ObjectKind>().Order(), objects.Select(o => o.Kind).Distinct().Order());
		Assert.Contains(objects, o => o.Rotation != 0);
		Assert.Contains(objects, o => o.Template != null && o.Overrides.Count > 0);
		Assert.Contains(objects, o => o.Tileset?.StartsWith(Tileset.LibraryPrefix) == true);
		var properties = maps.SelectMany(m => m.Properties.Concat(m.Layers.SelectMany(l => l.Properties)).Concat(m.AllObjects.SelectMany(o => o.Properties)));
		Assert.Equal(Enum.GetValues<PropertyType>().Order(), properties.Select(p => p.Type).Distinct().Order());
		var village = maps[0];
		Assert.NotEmpty(village.LayersOf<TileLayer>().Single(l => l.Name == "Details").Cells.Where(c => c != 0)); // automapped

		// each map renders without holes where it has ground, and every profile exports it
		var shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
		Directory.CreateDirectory(shots);
		foreach (var (map, entry) in maps.Zip(world.Maps))
		{
			var image = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { IncludeObjects = true });
			Assert.All(Enumerable.Range(0, 60), i => Assert.Equal(255, image.Get(i * 7 % image.Width, i * 5 % image.Height).A));
			File.WriteAllBytes(Path.Combine(shots, $"52_showcase_{map.Id}.png"), Png.Encode(image));
			foreach (var profile in project.ExportProfiles)
				Assert.NotEmpty(Exporter.Run(profile, map, project, assets));
		}
	}
}
