using System.Text;
using System.Xml;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;
using TileSharp.Core.Templates;

namespace TileSharp.Tests;

/// <summary>TMX, Lua, CSV and Godot exports.</summary>
public class ExportFormatTests
{
	static (Project project, MapDocument map, AssetCache assets, List<ExportFile> files) Starter()
	{
		var (project, files) = ProjectTemplates.Create("Formats", ProjectTemplate.Starter);
		var assets = new AssetCache();
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));
		var map = MapFile.Read(files.Single(f => f.Path == "maps/village.tsmap").Data, project, out _);
		return (project, map, assets, files);
	}

	static ExportContext Context(MapDocument map, Project project, AssetCache assets, string path, string kind) => new()
	{
		Map = map, Project = project, Assets = assets, Path = path, Step = new ExportStep { Kind = kind, Path = path },
		Renderer = new MapRenderer(map, project, assets),
	};

	[Fact]
	public void TMX_reads_back_the_same_map()
	{
		var (project, map, assets, files) = Starter();
		var exporter = Registry.Exporters.Single(e => e.Id == "tmx");
		var written = exporter.Export(Context(map, project, assets, "export/tiled/village.tmx", "tmx")).ToList();
		var tmx = written[0];
		Assert.Equal("export/tiled/village.tmx", tmx.Path);
		var xml = new XmlDocument();
		xml.Load(new MemoryStream(tmx.Data));
		Assert.Equal("map", xml.DocumentElement!.Name);
		Assert.NotNull(xml.SelectSingleNode("/map/layer/data[@encoding='csv']"));
		Assert.NotNull(xml.SelectSingleNode("/map/tileset/image[@width]"));

		var all = written.ToDictionary(f => f.Path, f => f.Data);
		foreach (var f in files)
			all.TryAdd(f.Path, f.Data);
		var target = new Project();
		var ctx = new ImportContext
		{
			Project = target, MapsFolder = "maps",
			ReadFile = rel => all.TryGetValue(Path.GetFullPath(Path.Combine("/p/export/tiled", rel))["/p/".Length..].Replace('\\', '/'), out var d) ? d : null,
		};
		var back = TiledImport.Import(tmx.Data, "village.tmx", ctx);
		var a = map.Layers.OfType<TileLayer>().Single();
		var b = back.Layers.OfType<TileLayer>().Single();
		Assert.Equal(a.Cells.Select(c => c == 0 ? -1 : TileLayer.TileOf(c)), b.Cells.Select(c => c == 0 ? -1 : TileLayer.TileOf(c)));
		// the export adds a hidden Collision group of rectangles; the map's own objects are all there
		Assert.Equal(map.AllObjects.Count(), back.LayersOf<ObjectLayer>().Where(l => l.Name != "Collision").Sum(l => l.Objects.Count));
		Assert.Equal(map.Properties.Get("music"), back.Properties.Get("music"));
	}

	[Fact]
	public void Lua_and_CSV()
	{
		var (project, map, assets, _) = Starter();
		var lua = Encoding.UTF8.GetString(Registry.Exporters.Single(e => e.Id == "lua").Export(Context(map, project, assets, "export/village.lua", "lua")).First().Data);
		Assert.StartsWith("return {", lua);
		Assert.Contains("orientation = \"orthogonal\"", lua);
		Assert.Contains("layers = {", lua);
		Assert.Equal(lua.Count(c => c == '{'), lua.Count(c => c == '}'));

		var csv = Registry.Exporters.Single(e => e.Id == "csv").Export(Context(map, project, assets, "export/village.csv", "csv")).ToList();
		Assert.Equal(["export/village.buildings.csv", "export/village.ground.csv"], csv.Select(f => f.Path).Order());
		var rows = Encoding.UTF8.GetString(csv.Single(f => f.Path.EndsWith("buildings.csv")).Data).TrimEnd('\n').Split('\n');
		Assert.Equal(map.Height, rows.Length);
		Assert.All(rows, r => Assert.Equal(map.Width, r.Split(',').Length));
		// the same gids as the JSON export
		var buildings = map.Layers.OfType<TileLayer>().Single();
		int i = Array.FindIndex(buildings.Cells, c => c != 0);
		using var json = System.Text.Json.JsonDocument.Parse(Exporter.WriteJson(map, project, assets));
		var data = json.RootElement.GetProperty("layers").EnumerateArray().Single(l => l.GetProperty("name").GetString() == "Buildings").GetProperty("data");
		Assert.Equal(data[i].GetRawText(), rows[i / map.Width].Split(',')[i % map.Width]);
	}

	[Fact]
	public void A_Godot_scene_with_tile_map_layers_a_tileset_and_nodes()
	{
		var (project, map, assets, _) = Starter();
		map.Layers.OfType<ObjectLayer>().First(l => l.Name == "Markers").Objects[0].Properties.Set("spawn", PropertyType.Bool, "true");
		var files = Registry.Exporters.Single(e => e.Id == "godot").Export(Context(map, project, assets, "export/godot/village.tscn", "godot")).ToList();
		var scene = Encoding.UTF8.GetString(files[0].Data);
		Assert.StartsWith("[gd_scene", scene);
		Assert.Contains("type=\"TileMapLayer\"", scene);
		Assert.Contains("path=\"res://export/godot/village_tileset.tres\"", scene);
		Assert.Contains("type=\"Marker2D\"", scene);
		Assert.Contains("metadata/spawn = true", scene);
		Assert.Contains("type=\"Sprite2D\"", scene);
		Assert.Contains("metadata/music = \"village_theme\"", scene);
		// the tile data: a 2-byte header, then 12 bytes per tile
		var buildings = map.Layers.OfType<TileLayer>().Single();
		var line = scene.Split('\n').First(l => l.StartsWith("tile_map_data"));
		int bytes = line.Split(',').Length;
		Assert.Equal(2 + 12 * buildings.Cells.Count(c => c != 0), bytes);

		var tileset = Encoding.UTF8.GetString(files.Single(f => f.Path.EndsWith("_tileset.tres")).Data);
		Assert.StartsWith("[gd_resource type=\"TileSet\"", tileset);
		Assert.Contains("TileSetAtlasSource", tileset);
		Assert.Contains($"tile_size = Vector2i({map.TileSize}, {map.TileSize})", tileset);
		Assert.Contains(files, f => f.Path == "export/godot/village.ground.png");
	}
}
