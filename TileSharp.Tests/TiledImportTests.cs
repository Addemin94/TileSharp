using System.IO.Compression;
using System.Text;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;
using TileSharp.Core.Templates;

namespace TileSharp.Tests;

/// <summary>Reading Tiled maps and tilesets.</summary>
public class TiledImportTests
{
	[Fact]
	public void A_map_exported_for_Tiled_comes_back_the_same()
	{
		var (project, files) = ProjectTemplates.Create("Round", ProjectTemplate.Starter);
		var assets = new AssetCache();
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));
		var map = MapFile.Read(files.Single(f => f.Path == "maps/village.tsmap").Data, project, out _);
		// a group with an offset and a tint, to see them come back
		var buildings = map.Layers.OfType<TileLayer>().Single();
		var group = new GroupLayer { Name = "Town", OffsetX = 4, Tint = new Rgba(255, 220, 200) };
		Core.Editing.LayerTree.Wrap(map, buildings, group);
		var exported = TiledExport.Write("export/tiled/village.tmj", map, project, assets, new MapRenderer(map, project, assets));
		var all = exported.ToDictionary(f => f.Path, f => f.Data);
		foreach (var f in files)
			all.TryAdd(f.Path, f.Data);
		var target = new Project();
		var ctx = new ImportContext
		{
			Project = target, MapsFolder = "maps",
			ReadFile = rel => all.TryGetValue(Path.GetFullPath(Path.Combine("/p/export/tiled", rel))["/p/".Length..].Replace('\\', '/'), out var d) ? d : null,
		};
		var back = TiledImport.Import(all["export/tiled/village.tmj"], "village.tmj", ctx);

		Assert.Equal((map.Width, map.Height, map.TileSize), (back.Width, back.Height, back.TileSize));
		Assert.Empty(ctx.Warnings.Where(w => w.Contains("not found")));
		// tiles: the same tile of the same image in every cell, flips and all
		var tiles = back.Layers.OfType<TileLayer>().Single(l => l.Name == "Buildings");
		string Cell(Project p, TileLayer l, uint c) => c == 0 ? "" : $"{System.IO.Path.GetFileName(p.Tileset(l.Tilesets[TileLayer.SetOf(c)])!.Image)}:{TileLayer.TileOf(c)}:{TileLayer.FlagsOf(c)}";
		Assert.Equal(buildings.Cells.Select(c => Cell(project, buildings, c)), tiles.Cells.Select(c => Cell(target, tiles, c)));
		var town = Assert.IsType<GroupLayer>(tiles.Parent);
		Assert.Equal(("Town", 4, new Rgba(255, 220, 200)), (town.Name, town.OffsetX, town.Tint));
		// objects: shapes stay shapes; sprites come back as tiles of the exported sprite sheet
		var markers = back.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Markers");
		var original = map.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Markers");
		Assert.Equal(original.Objects.Select(o => (o.Name, o.Kind)), markers.Objects.Select(o => (o.Name, o.Kind)));
		var props = back.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Props");
		Assert.Equal(map.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Props").Objects.Count, props.Objects.Count);
		// a tree stands where it stood (Tiled's bottom-left anchor turned back into the bottom middle)
		var tree = map.Layers.OfType<ObjectLayer>().Single(l => l.Name == "Props").Objects.First(o => o.Sprite?.Contains("tree") == true);
		Assert.Contains(props.Objects, o => Math.Abs(o.X - tree.X) < 0.6 && Math.Abs(o.Y - tree.Y) < 0.6);
		// terrain came as a baked picture, the tilesets' tile info with them
		Assert.Contains(back.Layers, l => l is ImageLayer { Image: not null } && l.Name == "Ground");
		Assert.NotEmpty(target.Tilesets);
		Assert.Equal(map.Properties.Get("music"), back.Properties.Get("music"));
	}

	[Fact]
	public void A_hand_written_TMX_with_external_tileset_and_every_object_kind()
	{
		static string Zlib(uint[] cells)
		{
			var raw = cells.SelectMany(BitConverter.GetBytes).ToArray();
			using var ms = new MemoryStream();
			using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
				z.Write(raw);
			return Convert.ToBase64String(ms.ToArray());
		}
		var tsx = """
			<?xml version="1.0" encoding="UTF-8"?>
			<tileset name="dungeon" tilewidth="8" tileheight="8" tilecount="4" columns="2">
			 <image source="dungeon.png" width="16" height="16"/>
			 <tile id="1" type="Wall" probability="0.5">
			  <properties><property name="hp" type="int" value="3"/></properties>
			  <objectgroup><object id="1" x="0" y="0"><polygon points="0,0 8,0 0,8"/></object></objectgroup>
			 </tile>
			 <tile id="2"><animation><frame tileid="2" duration="200"/><frame tileid="3" duration="200"/></animation></tile>
			</tileset>
			""";
		var tmx = $"""
			<?xml version="1.0" encoding="UTF-8"?>
			<map version="1.10" orientation="orthogonal" renderorder="right-down" width="3" height="2" tilewidth="8" tileheight="8" infinite="0" backgroundcolor="#336699">
			 <properties>
			  <property name="title" value="Crypt"/>
			  <property name="dark" type="bool" value="true"/>
			  <property name="tint" type="color" value="#80ff0000"/>
			 </properties>
			 <tileset firstgid="1" source="sets/dungeon.tsx"/>
			 <layer id="1" name="Floor" width="3" height="2">
			  <data encoding="csv">1,2,0,
			4,2147483650,3</data>
			 </layer>
			 <group id="2" name="Upper" offsetx="2" offsety="-1" tintcolor="#ff00ff00" parallaxx="0.5">
			  <layer id="3" name="Deco" width="3" height="2" opacity="0.5">
			   <data encoding="base64" compression="zlib">{Zlib([0, 0, 2 | 0x20000000u, 1, 0, 0])}</data>
			  </layer>
			 </group>
			 <objectgroup id="4" name="Things" draworder="index">
			  <object id="5" name="door" type="Door" x="8" y="16" width="8" height="8" gid="2"/>
			  <object id="6" name="pit" x="2" y="2" width="6" height="4"><ellipse/></object>
			  <object id="7" name="path" x="1" y="1"><polyline points="0,0 5,0 5,5"/></object>
			  <object id="8" name="room" x="0" y="0"><polygon points="0,0 8,0 8,8"/></object>
			  <object id="9" name="spawn" x="4" y="4"><point/></object>
			  <object id="10" name="sign" x="0" y="0" width="20" height="8"><text pixelsize="10" color="#ffffffff" bold="1" halign="center">Hi</text></object>
			  <object id="11" name="zone" x="1" y="2" width="3" height="4" rotation="45"><properties><property name="target" type="object" value="5"/></properties></object>
			 </objectgroup>
			</map>
			""";
		var png = new Image32(16, 16);
		png.Fill(new Rgba(200, 100, 50));
		var neighbours = new Dictionary<string, byte[]>
		{
			["sets/dungeon.tsx"] = Encoding.UTF8.GetBytes(tsx.Trim()),
			["sets/dungeon.png"] = Png.Encode(png),
		};
		var project = new Project();
		var ctx = new ImportContext { Project = project, MapsFolder = "maps", ReadFile = rel => neighbours.TryGetValue(rel, out var d) ? d : null };
		var map = TiledImport.Import(Encoding.UTF8.GetBytes(tmx.Trim()), "crypt.tmx", ctx);

		Assert.Equal((3, 2, 8), (map.Width, map.Height, map.TileSize));
		Assert.Equal(new Rgba(0x33, 0x66, 0x99), map.Background);
		Assert.Equal(("Crypt", "true", "#ff000080"), (map.Properties.Get("title"), map.Properties.Get("dark"), map.Properties.Get("tint")));
		var set = Assert.Single(project.Tilesets);
		Assert.Equal(("dungeon", 8, "art/imported/dungeon.png"), (set.Name, set.TileWidth, set.Image));
		Assert.Contains(ctx.Files, f => f.Path == "art/imported/dungeon.png");
		Assert.Equal(("Wall", 0.5f, "3"), (set.InfoOf(1)!.Class, set.InfoOf(1)!.Probability, set.InfoOf(1)!.Properties.Get("hp")));
		Assert.Equal(ShapeKind.Polygon, set.CollisionOf(1).Parts(8, 8).Single().Kind);
		Assert.Equal([2, 3], set.Animations[2].Frames.Select(f => f.TileId));

		var floor = map.Layers.OfType<TileLayer>().Single(l => l.Name == "Floor");
		Assert.Equal([0, 1, -1, 3, 1, 2], floor.Cells.Select(c => c == 0 ? -1 : TileLayer.TileOf(c)));
		Assert.Equal(TileLayer.FlipX, TileLayer.FlagsOf(floor.Cells[4]));
		var deco = map.Layers.OfType<TileLayer>().Single(l => l.Name == "Deco");
		Assert.Equal(TileLayer.FlipD, TileLayer.FlagsOf(deco.Cells[2]));
		Assert.Equal(0.5f, deco.Opacity);
		var upper = Assert.IsType<GroupLayer>(deco.Parent);
		Assert.Equal((2, -1, 0.5f, new Rgba(0, 255, 0)), (upper.OffsetX, upper.OffsetY, upper.ParallaxX, upper.Tint));
		Assert.True(map.Layers.IndexOf(deco) < map.Layers.IndexOf(upper));

		var things = map.Layers.OfType<ObjectLayer>().Single();
		Assert.Equal(DrawOrder.Manual, things.DrawOrder);
		MapObject O(string name) => things.Objects.Single(o => o.Name == name);
		Assert.Equal((ObjectKind.Tile, "dungeon", 1, "Door", 12f, 16f), (O("door").Kind, O("door").Tileset, O("door").Tile, O("door").Class, O("door").X, O("door").Y));
		Assert.Equal((ObjectKind.Ellipse, 6f, 4f), (O("pit").Kind, O("pit").Width, O("pit").Height));
		Assert.Equal((ObjectKind.Polyline, 3), (O("path").Kind, O("path").Points.Count));
		Assert.Equal(ObjectKind.Polygon, O("room").Kind);
		Assert.Equal(ObjectKind.Point, O("spawn").Kind);
		Assert.Equal((ObjectKind.Text, "Hi", 10, true, TextAlign.Center), (O("sign").Kind, O("sign").Text, O("sign").FontSize, O("sign").Bold, O("sign").Align));
		Assert.Equal((ObjectKind.Rect, 45f, PropertyType.Object, "5"), (O("zone").Kind, O("zone").Rotation, O("zone").Properties.Find("target")!.Type, O("zone").Properties.Get("target")));
		Assert.Equal(12, map.NextObjectId);

		// a tileset on its own
		var p2 = new Project();
		var ctx2 = new ImportContext { Project = p2, MapsFolder = "maps", ReadFile = rel => neighbours.TryGetValue("sets/" + rel, out var d) ? d : null };
		var alone = TiledImport.ImportTileset(neighbours["sets/dungeon.tsx"], "dungeon.tsx", ctx2);
		Assert.Same(alone, p2.Tilesets.Single());
		Assert.Equal("Wall", alone.InfoOf(1)!.Class);
	}
}
