using System.Text.Json;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Tests;

public class CoreTests
{
	static Project TestProject()
	{
		var p = new Project { Name = "Test" };
		var set = new TerrainSet { Id = "basic", Name = "Basic" };
		set.Terrains.Add(new TerrainDef { Name = "Grass", Color = new Rgba(60, 120, 60) });
		set.Terrains.Add(new TerrainDef { Name = "Dirt", Color = new Rgba(140, 100, 60), Rim = new Rgba(90, 70, 40) });
		set.Terrains.Add(new TerrainDef { Name = "Water", Style = TerrainStyle.Animated });
		p.TerrainSets.Add(set);
		p.Tilesets.Add(new Tileset { Id = "tiles", Name = "Tiles", Image = "tiles.png", TileWidth = 16, TileHeight = 16 });
		return p;
	}

	/// <summary>An 8x8 map with one terrain layer filled with grass.</summary>
	static (MapDocument doc, TerrainLayer terrain) SmallMap(bool wrapX = true, bool wrapY = true)
	{
		var doc = new MapDocument(8, 8, wrapX, wrapY) { TileSize = 16 };
		var terrain = doc.NewTerrainLayer("Ground", "basic");
		Array.Fill(terrain.Corners, (byte)1);
		doc.Layers.Add(terrain);
		return (doc, terrain);
	}

	/// <summary>A 32x16 tileset (tile 0 red, tile 1 blue) and an 8x12 green tree sprite.</summary>
	static AssetCache Assets()
	{
		var assets = new AssetCache();
		var tiles = new Image32(32, 16);
		for (int y = 0; y < 16; y++)
			for (int x = 0; x < 32; x++)
				tiles.Set(x, y, x < 16 ? new Rgba(255, 0, 0) : new Rgba(0, 0, 255));
		tiles.Set(0, 0, new Rgba(255, 255, 0)); // marks tile 0's top-left, to check flips
		assets.Set("tiles.png", tiles);
		var tree = new Image32(8, 12);
		tree.Fill(new Rgba(0, 200, 0));
		assets.Set("sprites/tree.png", tree);
		return assets;
	}

	static MapRenderer Renderer(MapDocument doc, IMapAssets? assets = null) => new(doc, TestProject(), assets ?? new AssetCache());

	[Fact]
	public void Png_round_trips_rgba_and_rgb()
	{
		var img = new Image32(37, 21);
		var rng = new Random(1);
		rng.NextBytes(img.Pixels);
		var back = Png.Decode(Png.Encode(img));
		Assert.Equal(img.Pixels, back.Pixels);

		for (int i = 3; i < img.Pixels.Length; i += 4)
			img.Pixels[i] = 255;
		var rgb = Png.Decode(Png.Encode(img, alpha: false));
		Assert.Equal(img.Pixels, rgb.Pixels);
	}

	[Fact]
	public void Vertices_and_cells_wrap_per_axis()
	{
		var (doc, terrain) = SmallMap(wrapX: true, wrapY: false);
		Assert.Equal((8, 9), (doc.CornersW, doc.CornersH));
		Assert.True(doc.TryVertexIndex(-1, 3, out int i));
		Assert.Equal(3 * 8 + 7, i);                            // x wraps
		Assert.False(doc.TryVertexIndex(0, -1, out _));        // y has a hard edge
		Assert.True(doc.TryCellIndex(9, 2, out int c));
		Assert.Equal(2 * 8 + 1, c);
		Assert.False(doc.TryCellIndex(0, 8, out _));
		Assert.True(doc.HasCell(-5, 0));
		Assert.False(doc.HasCell(0, 8));
		Assert.Equal((5f, -10f), doc.WrapPosition(5 + 3 * 128, -10)); // only x is wrapped (map is 128 px wide)
		Assert.Equal(9 * 8, terrain.Corners.Length);
	}

	[Fact]
	public void Switching_wrap_keeps_the_map_looking_identical_and_undoes_exactly()
	{
		var (doc, terrain) = SmallMap();
		var stroke = new TerrainStroke(doc, terrain);
		TerrainEditing.Paint(stroke, 0, 4, 1, 3); // water across the left/right seam
		var before = Renderer(doc).RenderMap().Pixels;
		var original = (byte[])terrain.Corners.Clone();

		var undo = new UndoStack();
		undo.Execute(new WrapCommand(doc, false, true));
		Assert.Equal((9, 8), (doc.CornersW, doc.CornersH));
		Assert.Equal(doc.GetCorner(terrain, 0, 4), doc.GetCorner(terrain, 8, 4)); // the new edge column copies the opposite one
		Assert.Equal(before, Renderer(doc).RenderMap().Pixels);                    // same picture right after switching

		new TerrainStroke(doc, terrain).Set(8, 1, 2); // edit the new edge column, then wrap again: it's dropped...
		undo.Execute(new WrapCommand(doc, true, true));
		undo.Undo();                                  // ...but undo brings it back exactly
		Assert.Equal(2, doc.GetCorner(terrain, 8, 1));
		undo.Undo();
		Assert.True(doc.WrapX);
		Assert.Equal(original, terrain.Corners);
	}

	[Fact]
	public void Wrapping_maps_render_seamlessly_and_hard_edges_render_nothing()
	{
		var (doc, terrain) = SmallMap(wrapX: true, wrapY: false);
		var stroke = new TerrainStroke(doc, terrain);
		TerrainEditing.Paint(stroke, 0, 4, 2, 2);
		var map = Renderer(doc).RenderMap();
		var shifted = new Image32(doc.PixelWidth, doc.PixelHeight);
		Renderer(doc).Render(shifted, -3 * doc.PixelWidth, 0); // three map widths to the left
		Assert.Equal(map.Pixels, shifted.Pixels);

		var img = new Image32(16, 32);
		Renderer(doc).Render(img, 0, doc.PixelHeight - 16);
		Assert.Equal(255, img.Get(4, 4).A);   // last row of the map
		Assert.Equal(0, img.Get(4, 20).A);    // beyond the bottom edge: empty
	}

	[Fact]
	public void Unpainted_terrain_is_transparent_and_layers_composite_with_opacity()
	{
		var doc = new MapDocument(4, 4) { TileSize = 16 };
		var under = new ImageLayer { Name = "Under", Image = "bg.png", RepeatX = true, RepeatY = true };
		var terrain = doc.NewTerrainLayer("Ground", "basic");
		doc.Layers.Add(under);
		doc.Layers.Add(terrain);
		var assets = new AssetCache();
		var bg = new Image32(4, 4);
		bg.Fill(new Rgba(0, 0, 0));
		assets.Set("bg.png", bg);

		var img = Renderer(doc, assets).RenderMap();
		Assert.Equal(new Rgba(0, 0, 0), img.Get(30, 30)); // nothing painted: the image layer shows through

		Array.Fill(terrain.Corners, (byte)1);
		terrain.Opacity = 0.5f;
		img = Renderer(doc, assets).RenderMap();
		Assert.Equal(new Rgba(30, 60, 30), img.Get(30, 30)); // half-transparent grass over black

		terrain.Visible = false;
		Assert.Equal(new Rgba(0, 0, 0), Renderer(doc, assets).RenderMap().Get(30, 30));
	}

	[Fact]
	public void Brush_stroke_is_one_undo_step()
	{
		var (doc, terrain) = SmallMap();
		var undo = new UndoStack();
		var stroke = new TerrainStroke(doc, terrain);
		TerrainEditing.Paint(stroke, 0, 0, 1, 2);
		TerrainEditing.Paint(stroke, 1, 0, 1, 2); // overlapping dab
		undo.Record(stroke);
		Assert.Equal(2, doc.GetCorner(terrain, 7, 0)); // wrapped to the far side
		Assert.True(undo.IsDirty);
		undo.Undo();
		Assert.All(terrain.Corners, c => Assert.Equal(1, c));
		Assert.False(undo.IsDirty);
		undo.Redo();
		Assert.Equal(2, doc.GetCorner(terrain, 1, 0));
	}

	[Fact]
	public void Terrain_flood_fill_wraps_but_stops_at_other_terrain()
	{
		var (doc, terrain) = SmallMap(wrapX: true, wrapY: true);
		var wall = new TerrainStroke(doc, terrain);
		for (int y = 0; y < 8; y++)
			wall.Set(3, y, 2);                        // a vertical wall of dirt
		var fill = new TerrainStroke(doc, terrain);
		int n = TerrainEditing.FloodFill(doc, fill, 0, 0, 3);
		Assert.Equal(7 * 8, n);                       // everything but the wall, reached across the seam
		Assert.Equal(3, doc.GetCorner(terrain, 5, 5));
		Assert.Equal(2, doc.GetCorner(terrain, 3, 5));
	}

	[Fact]
	public void Tile_stamps_render_flip_wrap_and_undo()
	{
		var doc = new MapDocument(4, 4, wrapX: true) { TileSize = 16 };
		var layer = doc.NewTileLayer("Tiles");
		doc.Layers.Add(layer);
		int local = layer.LocalIndex("tiles");
		var stamp = TileStamp.FromTileset(local, 2, 0, 0, 2, 1); // red, blue
		var stroke = new TileStroke(doc, layer);
		Assert.Equal(2, TileEditing.Stamp(stroke, stamp, 3, 0));   // second tile wraps to column 0
		Assert.Equal(TileLayer.Make(local, 1), doc.GetTile(layer, 0, 0));

		var img = Renderer(doc, Assets()).RenderMap();
		Assert.Equal(new Rgba(0, 0, 255), img.Get(8, 8));          // blue at column 0
		Assert.Equal(new Rgba(255, 255, 0), img.Get(48, 0));       // red's marker at top-left of column 3
		Assert.Equal(0, img.Get(24, 8).A);                         // empty cell

		var flipped = stamp.Flipped(horizontal: true);             // blue, red (and each tile mirrored)
		Assert.Equal(2, TileEditing.Stamp(stroke, flipped, 1, 0)); // column 1 gets blue, column 2 red
		img = Renderer(doc, Assets()).RenderMap();
		Assert.Equal(new Rgba(255, 255, 0), img.Get(32 + 15, 0));  // marker mirrored to the top-right

		var undo = new UndoStack();
		undo.Record(stroke);
		undo.Undo();
		Assert.All(layer.Cells, c => Assert.Equal(0u, c));
	}

	[Fact]
	public void Tile_fill_repeats_the_stamp_pattern()
	{
		var doc = new MapDocument(4, 2) { TileSize = 16 };
		var layer = doc.NewTileLayer("Tiles");
		doc.Layers.Add(layer);
		var stamp = TileStamp.FromTileset(layer.LocalIndex("tiles"), 2, 0, 0, 2, 1);
		var stroke = new TileStroke(doc, layer);
		Assert.Equal(8, TileEditing.FloodFill(doc, stroke, 0, 0, stamp));
		Assert.Equal(new[] { 0, 1, 0, 1, 0, 1, 0, 1 }, layer.Cells.Select(TileLayer.TileOf).ToArray());
	}

	[Fact]
	public void Map_file_round_trips_every_layer_type()
	{
		var (doc, terrain) = SmallMap(wrapX: false, wrapY: true);
		new TerrainStroke(doc, terrain).Set(8, 3, 3);
		doc.Name = "Round trip";
		doc.Properties.Set("difficulty", PropertyType.Int, "3");
		var tiles = doc.NewTileLayer("Tiles");
		tiles.Cells[5] = TileLayer.Make(tiles.LocalIndex("tiles"), 7, flipY: true);
		tiles.Opacity = 0.5f;
		doc.Layers.Add(tiles);
		var objects = new ObjectLayer { Name = "Things", Locked = true };
		var tree = doc.NewObject(ObjectKind.Sprite, 10.5f, 20);
		tree.Sprite = "sprites/tree.png";
		tree.Flip = true;
		var zone = doc.NewObject(ObjectKind.Circle, 50, 60);
		zone.Name = "Camp";
		zone.Radius = 40;
		zone.Properties.Set("safe", PropertyType.Bool, "yes");
		objects.Objects.AddRange([tree, zone]);
		doc.Layers.Add(objects);
		doc.Layers.Add(new ImageLayer { Name = "Sky", Image = "sky.png", OffsetX = 3, RepeatY = true, Visible = false });

		var text = MapFile.ToText(doc);
		var back = MapFile.Read(MapFile.Write(doc));
		Assert.Equal(text, MapFile.ToText(back));
		Assert.Equal(4, back.Layers.Count);
		Assert.Equal(terrain.Corners, ((TerrainLayer)back.Layers[0]).Corners);
		Assert.Equal(tiles.Cells, ((TileLayer)back.Layers[1]).Cells);
		Assert.Equal("true", back.FindObject("Camp")!.Properties.Get("safe"));
		Assert.Equal(3, back.NextObjectId);
		Assert.False(back.WrapX);
	}

	[Fact]
	public void Version_1_maps_migrate_into_layers_and_a_project_terrain_set()
	{
		var v1 = """
		{ "format": "tilesharp-map", "version": 1, "id": "wilds", "name": "Wilds", "width": 2, "height": 2, "tileSize": 16,
		  "wrapX": true, "wrapY": true, "background": "maps/backgrounds/wilds.png", "spriteFolder": "assets/sprites/env",
		  "terrains": [ { "name": "Imported ground", "style": "transparent", "color": "#5a5a64" },
		                { "name": "Grass", "style": "texture", "color": "#336633", "texture": "assets/grass.png" } ],
		  "corners": "AAEBAA==",
		  "props": [ ["tree", 10, 20, 1] ], "landmarks": [ { "name": "Shrine", "x": 5, "y": 6, "r": 70 } ], "start": [16, 16] }
		""";
		var project = new Project();
		var doc = MapFile.Read(System.Text.Encoding.UTF8.GetBytes(v1), project, out bool changed);
		Assert.True(changed);
		Assert.Equal(["image", "terrain", "objects", "objects"], doc.Layers.Select(l => l.TypeName));
		var set = Assert.Single(project.TerrainSets);
		Assert.Equal("Grass", Assert.Single(set.Terrains).Name);
		Assert.Equal(new byte[] { 0, 1, 1, 0 }, ((TerrainLayer)doc.Layers[1]).Corners);
		var tree = doc.LayersOf<ObjectLayer>().First().Objects.Single();
		Assert.Equal(("assets/sprites/env/tree.png", true), (tree.Sprite, tree.Flip));
		Assert.Equal(70, doc.FindObject("Shrine")!.Radius);
		Assert.Equal(ObjectKind.Point, doc.FindObject("start")!.Kind);
		Assert.Equal("assets/sprites/env", Assert.Single(project.SpriteLibraries).Folder);

		// opening it again reuses the terrain set
		MapFile.Read(System.Text.Encoding.UTF8.GetBytes(v1), project, out changed);
		Assert.False(changed);
	}

	[Fact]
	public void Project_file_round_trips()
	{
		var p = Project.CreateDefault("Demo");
		p.Tilesets.Add(new Tileset { Id = "dungeon", Name = "Dungeon", Image = "art/dungeon.png", TileWidth = 16, TileHeight = 24, Margin = 1, Spacing = 2 });
		p.SpriteLibraries.Add(new SpriteLibrary { Id = "props", Name = "Props", Folder = "art/props" });
		p.ExportProfiles[0].Steps.Add(new ExportStep { Kind = ExportKind.Thumbnail, Path = "thumbs/{map}.png", Size = 128 });
		var bytes = ProjectFile.Write(p);
		var back = ProjectFile.Read(bytes);
		Assert.Equal(bytes, ProjectFile.Write(back));
		Assert.Equal(24, back.Tileset("dungeon")!.TileHeight);
		Assert.Equal(TerrainStyle.Animated, back.TerrainSets[0].Terrains[3].Style);
		Assert.Equal(128, back.ExportProfile("default")!.Steps[2].Size);
		Assert.Equal("dirt_path_2", Project.MakeId("Dirt path!", ["dirt_path"]));
		// plugin data survives a round trip untouched
		p.PluginData["acme.stuff"] = """{"things":[1,2,3]}""";
		var withData = ProjectFile.Read(ProjectFile.Write(p));
		Assert.Equal("[1,2,3]", JsonDocument.Parse(withData.PluginData["acme.stuff"]).RootElement.GetProperty("things").GetRawText());
	}

	[Fact]
	public void Export_profile_writes_png_json_thumbnail_and_tiled()
	{
		var (doc, _) = SmallMap(wrapX: true, wrapY: false);
		doc.Id = "meadow";
		doc.Properties.Set("music", PropertyType.String, "calm");
		var tiles = doc.NewTileLayer("Tiles");
		tiles.Cells[0] = TileLayer.Make(tiles.LocalIndex("tiles"), 1, flipX: true);
		doc.Layers.Add(tiles);
		var objects = new ObjectLayer { Name = "Objects" };
		var tree = doc.NewObject(ObjectKind.Sprite, 2, 30); // straddles the left/right seam
		tree.Sprite = "sprites/tree.png";
		var start = doc.NewObject(ObjectKind.Point, 64, 64);
		start.Name = "start";
		start.Properties.Set("tint", PropertyType.Color, "#ff000080");
		objects.Objects.AddRange([tree, start]);
		doc.Layers.Add(objects);

		var profile = new ExportProfile { Name = "All" };
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Image, Path = "out/{map}/ground.png" });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Image, Path = "out/{map}/full.png", IncludeObjects = true });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Thumbnail, Path = "out/{map}/thumb.png", Size = 32 });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Json, Path = "out/{map}/map.json" });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Tiled, Path = "tiled/{map}.tmj" });
		var files = Exporter.Run(profile, doc, TestProject(), Assets()).ToDictionary(f => f.Path, f => f.Data);

		var ground = Png.Decode(files["out/meadow/ground.png"]);
		var full = Png.Decode(files["out/meadow/full.png"]);
		Assert.Equal((128, 128), (ground.Width, ground.Height));
		Assert.NotEqual(new Rgba(0, 200, 0), ground.Get(126, 25));
		Assert.Equal(new Rgba(0, 200, 0), full.Get(126, 25)); // the tree's wrapped copy on the right edge
		Assert.Equal(32, Png.Decode(files["out/meadow/thumb.png"]).Width);

		using var json = JsonDocument.Parse(files["out/meadow/map.json"]);
		var r = json.RootElement;
		Assert.Equal(Exporter.JsonFormat, r.GetProperty("format").GetString());
		Assert.Equal("calm", r.GetProperty("properties").GetProperty("music").GetString());
		Assert.Equal(0x80000002u, r.GetProperty("layers")[1].GetProperty("data")[0].GetUInt32()); // gid 2, flipped
		var startJson = r.GetProperty("layers")[2].GetProperty("objects")[1];
		Assert.Equal(("start", "point"), (startJson.GetProperty("name").GetString(), startJson.GetProperty("kind").GetString()));

		using var tmj = JsonDocument.Parse(files["tiled/meadow.tmj"]);
		var t = tmj.RootElement;
		Assert.Equal("imagelayer", t.GetProperty("layers")[0].GetProperty("type").GetString());
		Assert.True(files.ContainsKey("tiled/meadow.ground.png"));
		Assert.Equal("../tiles.png", t.GetProperty("tilesets")[0].GetProperty("image").GetString());
		var tiledObjects = t.GetProperty("layers")[2].GetProperty("objects");
		Assert.Equal(3u, tiledObjects[0].GetProperty("gid").GetUInt32()); // sprites follow the 2 tiles
		Assert.Equal("#80ff0000", tiledObjects[1].GetProperty("properties")[0].GetProperty("value").GetString());
	}

	[Fact]
	public void Object_hit_test_prefers_shapes_then_front_sprites_and_wraps()
	{
		var (doc, _) = SmallMap();
		var layer = new ObjectLayer();
		var back = doc.NewObject(ObjectKind.Sprite, 20, 30);
		var front = doc.NewObject(ObjectKind.Sprite, 22, 34);
		var zone = doc.NewObject(ObjectKind.Circle, 100, 100);
		back.Sprite = front.Sprite = "sprites/tree.png";
		zone.Radius = 10;
		layer.Objects.AddRange([back, front, zone]);
		var size = (string _) => (8, 12);
		Assert.Same(front, ObjectEditing.HitTest(doc, [layer], 21, 28, size));
		Assert.Same(back, ObjectEditing.HitTest(doc, [layer], 18, 20, size));
		Assert.Same(zone, ObjectEditing.HitTest(doc, [layer], 100 - 128 * 2, 105, size)); // two maps to the left
		Assert.Null(ObjectEditing.HitTest(doc, [layer], 60, 60, size));
	}

	[Fact]
	public void Object_and_layer_commands_undo()
	{
		var (doc, terrain) = SmallMap();
		var undo = new UndoStack();
		var layer = new ObjectLayer { Name = "Objects" };
		undo.Execute(new AddLayerCommand(doc, layer, 1));
		var o = doc.NewObject(ObjectKind.Rect, 1, 2);
		undo.Execute(new AddObjectCommand(layer, o));
		var before = o.Clone();
		o.X = 50;
		o.Properties.Set("hp", PropertyType.Float, "1.5");
		undo.Record(new ObjectEditCommand("Move", o, before));
		undo.Execute(new MoveLayerCommand(doc, layer, 0));
		Assert.Same(layer, doc.Layers[0]);

		undo.Undo();
		Assert.Same(terrain, doc.Layers[0]);
		undo.Undo();
		Assert.Equal((1f, 0), (o.X, o.Properties.Count));
		undo.Undo();
		Assert.Empty(layer.Objects);
		undo.Undo();
		Assert.Single(doc.Layers);
	}

	[Fact]
	public void Resize_keeps_content_at_the_offset_and_undoes()
	{
		var (doc, terrain) = SmallMap(wrapX: false, wrapY: false);
		new TerrainStroke(doc, terrain).Set(0, 0, 3);
		var tiles = doc.NewTileLayer("Tiles");
		tiles.Cells[0] = TileLayer.Make(0, 1);
		doc.Layers.Add(tiles);
		var objects = new ObjectLayer();
		var o = doc.NewObject(ObjectKind.Point, 8, 8);
		objects.Objects.Add(o);
		doc.Layers.Add(objects);

		var undo = new UndoStack();
		undo.Execute(new ResizeCommand(doc, 10, 12, 2, 1));
		Assert.Equal((10, 12), (doc.Width, doc.Height));
		Assert.Equal(3, doc.GetCorner(terrain, 2, 1));
		Assert.Equal(TileLayer.Make(0, 1), doc.GetTile(tiles, 2, 1));
		Assert.Equal((40f, 24f), (o.X, o.Y));
		undo.Undo();
		Assert.Equal((8, 8), (doc.Width, doc.Height));
		Assert.Equal(3, doc.GetCorner(terrain, 0, 0));
		Assert.Equal((8f, 8f), (o.X, o.Y));
	}

	[Fact]
	public void Terrain_transitions_blend_over_a_full_base()
	{
		// one dirt vertex shared by four grass cells: dirt at the vertex, grass far from it, no gaps anywhere
		var (doc, terrain) = SmallMap();
		new TerrainStroke(doc, terrain).Set(4, 4, 2);
		var img = Renderer(doc).RenderMap();
		Assert.Equal(new Rgba(140, 100, 60), img.Get(64, 64));
		Assert.Equal(new Rgba(60, 120, 60), img.Get(8, 8));
		for (int y = 48; y < 80; y++)
			for (int x = 48; x < 80; x++)
				Assert.Equal(255, img.Get(x, y).A);
	}

	[Fact]
	public void Layers_of_missing_plugins_are_kept_verbatim()
	{
		var json = """
		{ "format": "tilesharp-map", "version": 2, "id": "m", "name": "M", "width": 2, "height": 2, "tileSize": 16,
		  "layers": [ { "type": "acme.lighting", "name": "Lights", "visible": true, "locked": false, "opacity": 1, "properties": [],
		                "lights": [ { "x": 5, "y": 7, "color": "#ffcc00" } ] } ] }
		""";
		var map = MapFile.Read(System.Text.Encoding.UTF8.GetBytes(json));
		var layer = Assert.IsType<TileSharp.Core.Plugins.UnknownLayer>(Assert.Single(map.Layers));
		Assert.Equal("acme.lighting", layer.TypeName);
		// rendering and exporting skip it; saving writes it back unchanged
		var image = new MapRenderer(map, TestProject(), new AssetCache()).RenderMap();
		Assert.Equal(0, image.Get(0, 0).A);
		using var saved = System.Text.Json.JsonDocument.Parse(MapFile.Write(map));
		var lights = saved.RootElement.GetProperty("layers")[0].GetProperty("lights")[0];
		Assert.Equal("#ffcc00", lights.GetProperty("color").GetString());
		// resizing doesn't break it either
		map.Resize(4, 4);
		Assert.Single(map.Layers);
	}
}
