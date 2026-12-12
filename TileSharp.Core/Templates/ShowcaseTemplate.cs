using System.Numerics;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Generation;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Structures;
using static TileSharp.Core.Templates.PixelArt;

namespace TileSharp.Core.Templates;

/// <summary>
/// The showcase: the starter's village plus a woodland and a dungeon laid out in a world, using every feature the
/// editor has as data, so each one can be looked at in a real project. The art is generated, like the starter's.
/// </summary>
public static partial class ProjectTemplates
{
	internal static (Project, List<ExportFile>) Showcase(string name)
	{
		var (project, files, village) = StarterContent(name);
		// the starter's images, decoded, for baking terrain sheets and cutting animation strips
		var assets = new AssetCache { Animations = project.SpriteSheet };
		foreach (var f in files.Where(f => f.Path.EndsWith(".png")))
			assets.Set(f.Path, Png.Decode(f.Data));
		void Image(string path, Image32 image)
		{
			files.Add(new(path, Png.Encode(image)));
			assets.Set(path, image);
		}

		var overworld = project.TerrainSets[0];
		var tiles = project.Tilesets[0];
		ShowcaseTerrains(project, overworld, Image, assets);
		var dungeon = DungeonSet(Image);
		project.TerrainSets.Add(dungeon);
		ShowcaseTiles(project, tiles, Image, assets);
		ShowcaseTypes(project);
		ShowcaseStructures(project);
		ShowcaseRules(project, overworld);
		ShowcaseExports(project);
		Image("art/backgrounds/clouds.png", Clouds().Image);

		ShowcaseVillage(village, project, name);
		var woodland = WoodlandMap(project);
		var lair = LairMap(project);
		foreach (var (path, map) in new[] { ("maps/village.tsmap", village), ("maps/woodland.tsmap", woodland), ("maps/wyrmlair.tsmap", lair) })
		{
			ObjectTemplates.RefreshOverrides(map, project);
			files.Add(new(path, MapFile.Write(map)));
		}

		// the three maps side by side: the village, the woodland east of it, the lair under it
		var world = new World { Name = "Overworld" };
		world.Maps.Add(new WorldMap { Path = "maps/village.tsmap", X = 0, Y = 0 });
		world.Maps.Add(new WorldMap { Path = "maps/woodland.tsmap", X = village.PixelWidth, Y = 0 });
		world.Maps.Add(new WorldMap { Path = "maps/wyrmlair.tsmap", X = 0, Y = village.PixelHeight });
		files.Add(new($"{WorldFile.Folder}/overworld{WorldFile.Extension}", WorldFile.Write(world)));

		files.InsertRange(0, ProjectFile.Files(project));
		return (project, files);
	}

	// ======================================================================== terrains

	/// <summary>Edge looks and priorities, an animated lava texture, a lake drawn with a surface, and a baked sheet of static tiles.</summary>
	static void ShowcaseTerrains(Project project, TerrainSet set, Action<string, Image32> image, AssetCache assets)
	{
		var cobble = set.Terrains[2];
		cobble.Edge = TerrainEdge.Default with { Shape = EdgeShape.Blocky, ShadowWidth = 0.2f, ShadowOpacity = 0.5f };
		cobble.Priority = 2;
		set.Terrains[1].Edge = TerrainEdge.Default with { Shape = EdgeShape.Organic, Roughness = 0.7f };

		// lava: the animated style over a texture with four frames (its sidecar times them)
		var lava = new PixelArt(64 * 4, 64);
		for (int f = 0; f < 4; f++)
			lava.Draw(LavaFrame(f), f * 64, 0);
		image("art/terrain/lava.png", lava.Image);
		project.SpriteSheets.Add(new SpriteSheet { Path = "art/terrain/lava.png", FrameWidth = 64, FrameHeight = 64, Durations = [220, 220, 220, 220] });
		set.Terrains.Add(new TerrainDef
		{
			Name = "Lava", Style = TerrainStyle.Animated, Texture = "art/terrain/lava.png", Color = C.Orange,
			Deep = C.Red0, Shallow = C.Orange, Shore = C.Grey1, Glint = C.Yellow, Solid = true,
		});

		// a lake drawn by a surface: drifting water, foam along the shore and sparkles out in the middle
		var surface = new Surface { Id = "lake", Name = "Lake", Color = C.Blue0 };
		image("surfaces/lake_water.png", LakeWater().Image);
		image("surfaces/lake_foam.png", LakeFoam().Image);
		var sparkle = new PixelArt(7 * 4, 7);
		for (int f = 0; f < 4; f++)
			sparkle.Draw(Sparkle(f), f * 7, 0);
		image("surfaces/lake_sparkle.png", sparkle.Image);
		project.SpriteSheets.Add(new SpriteSheet { Path = "surfaces/lake_sparkle.png", FrameWidth = 7, FrameHeight = 7, Durations = [120, 120, 120, 400] });
		surface.Layers.Add(new SurfaceLayer { Name = "Water", Image = "surfaces/lake_water.png", SpeedX = 4, SpeedY = 2 });
		surface.Layers.Add(new SurfaceLayer { Name = "Foam", Image = "surfaces/lake_foam.png", From = -3, To = 4, Opacity = 0.8f });
		surface.Layers.Add(new SurfaceLayer { Name = "Sparkles", Image = "surfaces/lake_sparkle.png", Layout = SurfaceLayout.Scatter, From = 10, Density = 0.08f });
		project.Surfaces.Add(surface);
		set.Terrains.Add(new TerrainDef
		{
			Name = "Lake", Color = C.Blue0, Surface = surface.Id, Solid = true,
		});
		project.ApplySurfaces();

		// dirt over grass baked into a sheet: its mixed patterns become static tiles, which look the same and can be
		// painted over in the pixel editor
		const byte dirt = 2, grass = 1;
		int ts = set.TileSize;
		var sheet = TerrainPainter.RenderSheet(set, dirt, grass, ts, assets, staticTiles: false);
		const string sheetPath = "terrains/overworld_dirt_grass.png";
		image(sheetPath, sheet);
		for (int slot = 0; slot < TerrainSheet.Layout.Length; slot++)
			if (TerrainSheet.Layout[slot] is not (0 or 15) and var mask)
				set.Tiles[TerrainCorners.Of(mask, dirt, grass)] = [new TileRef(sheetPath, slot % TerrainSheet.Columns * ts, slot / TerrainSheet.Columns * ts)];
	}

	/// <summary>An edge set: floor and walls drawn per side (a wall joins the walls beside it).</summary>
	static TerrainSet DungeonSet(Action<string, Image32> image)
	{
		var set = new TerrainSet { Id = "dungeon", Name = "Dungeon", Kind = TerrainSetKind.Edges };
		set.Terrains.Add(new TerrainDef { Name = "Floor", Color = C.Grey1 });
		set.Terrains.Add(new TerrainDef { Name = "Wall", Color = C.Grey2, Solid = true });
		var floor = new PixelArt(T * 4, T * 4);
		var wall = new PixelArt(T * 4, T * 4);
		for (int i = 0; i < CellSheet.EdgeLayout.Length; i++)
		{
			int mask = CellSheet.EdgeLayout[i], x = i % 4 * T, y = i / 4 * T;
			floor.Draw(DungeonFloor(i), x, y);
			wall.Draw(DungeonWall(mask), x, y);
			set.CellTiles[new CellPattern(1, (byte)mask)] = [new TileRef("art/terrain/dungeon_floor.png", x, y)];
			set.CellTiles[new CellPattern(2, (byte)mask)] = [new TileRef("art/terrain/dungeon_wall.png", x, y)];
		}
		image("art/terrain/dungeon_floor.png", floor.Image);
		image("art/terrain/dungeon_wall.png", wall.Image);
		return set;
	}

	// ======================================================================== tiles and libraries

	/// <summary>Tile classes, chances and properties, shaped collisions, the props as a tileset, extracted animations and stamps.</summary>
	static void ShowcaseTiles(Project project, Tileset tiles, Action<string, Image32> image, AssetCache assets)
	{
		foreach (var flower in new[] { StarterTiles.FlowersRed, StarterTiles.FlowersYellow, StarterTiles.FlowersBlue, StarterTiles.FlowersWhite })
			tiles.TileInfos[flower] = new TileInfo { Class = "Flower", Probability = 0.5f };
		var fence = new TileInfo { Class = "Fence" };
		fence.Properties.Set("breakable", PropertyType.Bool, "true");
		tiles.TileInfos[StarterTiles.Fence] = fence;
		var chest = new TileInfo { Class = "Treasure" };
		chest.Properties.Set("gold", PropertyType.Int, "40");
		tiles.TileInfos[StarterTiles.Chest] = chest;

		// collisions of several shapes, and a polygon
		tiles.Collisions[StarterTiles.Statue] = Collision.Of([new TileShape(ShapeKind.Box, 3, 10, 10, 6), new TileShape(ShapeKind.Circle, 4, 1, 8, 8)]);
		project.SpriteCollisions["art/props/rock.png"] = Collision.Of([TileShape.Polygon([new(2, 10), new(3, 5), new(8, 2), new(13, 4), new(15, 9), new(12, 11)])]);

		// the props library doubles as a tileset: its images can be painted and placed as tiles
		var props = project.SpriteLibraries[0];
		props.TileId("art/props/crate.png", add: true);
		props.TileId("art/props/barrel.png", add: true);
		props.TileInfos[props.TileId("art/props/crate.png", add: false)] = new TileInfo { Class = "Breakable" };

		// tile animations extracted to their own images, in a library of their own
		var animated = new SpriteLibrary { Id = "animated-tiles", Name = "Animated tiles", Folder = "tiles/animated" };
		var atlas = assets.Image(tiles.Image)!;
		foreach (var (tile, name) in new[] { (StarterTiles.Water, "water"), (StarterTiles.WallTorch, "torch"), (StarterTiles.Flag, "flag") })
		{
			if (!tiles.Animations.TryGetValue(tile, out var anim))
				continue;
			var path = $"tiles/animated/{name}.png";
			var (strip, sheet) = AnimatedTiles.Strip(tiles, atlas, anim, path);
			image(path, strip);
			project.SpriteSheets.Add(sheet);
			animated.TileId(path, add: true);
		}
		project.SpriteLibraries.Add(animated);

		// stamps kept for painting again
		uint V(int id) => TileLayer.Make(0, id);
		project.Stamps.Add(new SavedStamp
		{
			Name = "Flower bed", Width = 3, Height = 2, Tilesets = ["village"],
			Cells = [V(StarterTiles.FlowersRed), V(StarterTiles.FlowersYellow), V(StarterTiles.FlowersRed), V(StarterTiles.TallGrass), V(StarterTiles.FlowersWhite), V(StarterTiles.TallGrass2)],
		});
		project.Stamps.Add(new SavedStamp
		{
			Name = "Fence with gate", Width = 5, Height = 1, Tilesets = ["village"],
			Cells = [V(StarterTiles.FenceLeft), V(StarterTiles.Fence), V(StarterTiles.Gate), V(StarterTiles.Fence), V(StarterTiles.FenceRight)],
		});
	}

	// ======================================================================== properties, classes and templates

	static void ShowcaseTypes(Project project)
	{
		project.Enums.Add(new CustomEnum { Name = "Direction", Values = ["North", "East", "South", "West"] });
		project.Enums.Add(new CustomEnum { Name = "Element", Values = ["Fire", "Ice", "Poison"], Multiple = true });
		var stats = new ObjectClass { Name = "Stats", Color = new Rgba(120, 170, 240) };
		stats.Properties.Set("hp", PropertyType.Int, "10");
		stats.Properties.Set("speed", PropertyType.Float, "1.5");
		var enemy = new ObjectClass { Name = "Enemy", Color = new Rgba(230, 90, 120) };
		enemy.Properties.Set("aggressive", PropertyType.Bool, "true");
		enemy.Properties.Add(new Property { Name = "stats", Type = PropertyType.Class, TypeName = "Stats" });
		enemy.Properties.Add(new Property { Name = "weakness", Type = PropertyType.Enum, TypeName = "Element", Value = "Fire" });
		enemy.Properties.Set("drops", PropertyType.File, "art/props/chest.png");
		var treasure = new ObjectClass { Name = "Treasure", Color = C.Gold };
		treasure.Properties.Set("gold", PropertyType.Int, "25");
		treasure.Properties.Set("locked", PropertyType.Bool, "false");
		treasure.Properties.Set("key", PropertyType.Object, "");
		var route = new ObjectClass { Name = "Route", Color = new Rgba(120, 220, 160) };
		route.Properties.Set("loop", PropertyType.Bool, "true");
		route.Properties.Add(new Property { Name = "facing", Type = PropertyType.Enum, TypeName = "Direction", Value = "East" });
		project.ObjectClasses.AddRange([stats, enemy, treasure, route]);

		// templates: placed copies follow the template, except where they override it
		var slime = new MapObject { Kind = ObjectKind.Sprite, Sprite = "art/props/slime.png", Name = "Slime", Class = "Enemy" };
		var slimeStats = new Property { Name = "stats", Type = PropertyType.Class, TypeName = "Stats" };
		slimeStats.Members.Set("hp", PropertyType.Int, "12");
		slime.Properties.Add(slimeStats);
		project.Templates.Add(new ObjectTemplate { Id = "slime", Name = "Slime", Object = ObjectTemplates.TemplateOf(slime) });
		var chest = new MapObject { Kind = ObjectKind.Sprite, Sprite = "art/props/chest.png", Name = "Chest", Class = "Treasure" };
		chest.Properties.Set("gold", PropertyType.Int, "25");
		project.Templates.Add(new ObjectTemplate { Id = "chest", Name = "Chest", Object = ObjectTemplates.TemplateOf(chest) });
	}

	static MapObject Place(Project project, MapDocument map, ObjectLayer layer, string template, float x, float y)
	{
		var o = ObjectTemplates.Instantiate(project.Templates.First(t => t.Id == template), map, x, y);
		layer.Objects.Add(o);
		return o;
	}

	// ======================================================================== structures, automapping, generator

	static void ShowcaseStructures(Project project)
	{
		var library = StructureLibrary.For(project);
		// a thatched cottage, from the tileset
		var cottage = new Structure { Id = "cottage", Name = "Cottage" };
		cottage.Resize(4, 5);
		for (int r = 0; r < 3; r++)
			for (int x = 0; x < 4; x++)
				cottage[x, r] = cottage.MakeCell("village", StarterTiles.RoofPart(StarterTiles.RoofThatch, x == 0 ? 0 : x == 3 ? 2 : 1, r));
		int[] upper = [StarterTiles.PlankWall, StarterTiles.PlankWindowLit, StarterTiles.PlankWindowDark, StarterTiles.PlankWall];
		int[] lower = [StarterTiles.PlankBase, StarterTiles.PlankDoor, StarterTiles.PlankBaseWindow, StarterTiles.PlankBase];
		for (int x = 0; x < 4; x++)
		{
			cottage[x, 3] = cottage.MakeCell("village", upper[x]);
			cottage[x, 4] = cottage.MakeCell("village", lower[x]);
		}
		library.Structures.Add(cottage);
		// a pond: terrain, blended into whatever it's placed on, with a dock
		var pond = new Structure { Id = "pond", Name = "Pond", TerrainSetId = "overworld" };
		pond.Resize(6, 5);
		for (int y = 1; y <= 4; y++)
			for (int x = 1; x <= 5; x++)
				if (!((x is 1 or 5) && (y is 1 or 4)))
					pond.SetCorner(x, y, 4);
		pond[2, 0] = pond.MakeCell("village", StarterTiles.Reeds);
		pond[5, 3] = pond.MakeCell("village", StarterTiles.LilyPad);
		library.Structures.Add(pond);
		library.Save();
	}

	/// <summary>Automapping rules and the generator's settings, both kept with the project.</summary>
	static void ShowcaseRules(Project project, TerrainSet set)
	{
		SavedStamp One(int id) => new() { Width = 1, Height = 1, Tilesets = ["village"], Cells = [TileLayer.Make(0, id)] };
		project.AutoRules.Add(new AutoRule
		{
			Name = "Flowers along fences", Output = "Details", OutY = -1, Chance = 0.6f, Stamp = One(StarterTiles.FlowersYellow),
			When =
			[
				new AutoCondition { Layer = "Buildings", Match = AutoMatch.Tiles, Tileset = "village", Tiles = [StarterTiles.Fence, StarterTiles.FenceLeft, StarterTiles.FenceRight] },
				new AutoCondition { DY = -1, Layer = "Buildings", Match = AutoMatch.Empty },
				new AutoCondition { DY = -1, Layer = "Ground", Match = AutoMatch.Terrain, Terrain = 1 },
			],
		});
		project.AutoRules.Add(new AutoRule
		{
			Name = "Moss on stone walls (off)", Enabled = false, Output = "Details", Stamp = One(StarterTiles.StoneMossy),
			When = [new AutoCondition { Layer = "Buildings", Match = AutoMatch.Tiles, Tileset = "village", Tiles = [StarterTiles.StoneWall] }],
		});

		var generator = new GeneratorSettings
		{
			Name = "Valley", Width = 64, Height = 48, Seed = 2024, TerrainSetId = set.Id, FeatureSize = 14,
			Bands = [new TerrainBand(4, 0.16), new TerrainBand(1, 0.62), new TerrainBand(2, 0.12), new TerrainBand(3, 0.1)],
			Rules =
			[
				new StructureRule("cottage", 1, 4, 10, Where.NearWater, 6),
				new RoadRule(2, Width: 1),
				new ScatterRule(["art/props/tree.png", "art/props/pine.png"], 1, 0.05, 2, 0.6, Where.AwayFromRoads),
				new ScatterRule(["art/props/barrel.png", "art/props/crate.png"], 1, 0.3, 1, 0.2, Where.NearStructures, 2),
				new DetailRule("village", [StarterTiles.FlowersRed, StarterTiles.FlowersYellow, StarterTiles.TallGrass], 1, 0.06),
			],
		};
		project.PluginData[MapGenerator.DataKey] = generator.ToJson();
	}

	/// <summary>Every export format, and the options some of them have.</summary>
	static void ShowcaseExports(Project project)
	{
		var main = project.ExportProfiles.First(p => p.Id == "default");
		main.Steps.Add(new ExportStep { Kind = ExportKind.Thumbnail, Path = "export/{map}_thumb.png", Size = 160 });
		main.Steps.First(s => s.Kind == ExportKind.Collision).Options["resolution"] = "4";
		var every = new ExportProfile { Id = "every", Name = "Every format" };
		every.Steps.Add(new ExportStep { Kind = ExportKind.Tiled, Path = "export/every/{map}.tmj" });
		every.Steps.Add(new ExportStep { Kind = "tmx", Path = "export/every/{map}.tmx" });
		every.Steps.Add(new ExportStep { Kind = "lua", Path = "export/every/{map}.lua" });
		every.Steps.Add(new ExportStep { Kind = "csv", Path = "export/every/{map}.csv" });
		every.Steps.Add(new ExportStep { Kind = "godot", Path = "export/every/godot/{map}.tscn" });
		var grid = new ExportStep { Kind = ExportKind.Collision, Path = "export/every/{map}_shapes.json" };
		grid.Options["grid"] = "false";
		every.Steps.Add(grid);
		project.ExportProfiles.Add(every);
	}

	// ======================================================================== maps

	/// <summary>The starter's village, with a group, automapped details, typed properties and every kind of object.</summary>
	static void ShowcaseVillage(MapDocument map, Project project, string name)
	{
		var ground = (TerrainLayer)map.Layers.First(l => l.Name == "Ground");
		var buildings = (TileLayer)map.Layers.First(l => l.Name == "Buildings");
		var props = (ObjectLayer)map.Layers.First(l => l.Name == "Props");
		var markers = (ObjectLayer)map.Layers.First(l => l.Name == "Markers");
		ground.Locked = true;

		// the town in a group with a warm tint; the automapped details between its buildings and props
		var town = new GroupLayer { Name = "Town", Tint = new Rgba(255, 244, 228) };
		town.Properties.Set("district", PropertyType.String, "Old town");
		var details = map.NewTileLayer("Details");
		buildings.Parent = details.Parent = props.Parent = town;
		map.Layers.Clear();
		map.Layers.AddRange([ground, buildings, details, props, town, markers]);
		Automap.Run(map, project, project.AutoRules);

		// a property of every type
		map.Properties.Set("gravity", PropertyType.Float, "9.8");
		map.Properties.Set("ambient", PropertyType.Color, "#ffe9c4");
		map.Properties.Set("intro", PropertyType.File, "art/props/sign.png");
		map.Properties.Add(new Property { Name = "region", Type = PropertyType.Enum, TypeName = "Direction", Value = "North" });
		var spawn = new Property { Name = "spawn", Type = PropertyType.Class, TypeName = "Stats" };
		spawn.Members.Set("hp", PropertyType.Int, "30");
		map.Properties.Add(spawn);

		var story = new ObjectLayer { Name = "Story" };
		story.Properties.Set("spawnsOnLoad", PropertyType.Bool, "true");
		var welcome = map.NewObject(ObjectKind.Text, 13 * T, 9 * T);
		welcome.Name = "Welcome";
		welcome.Text = $"Welcome to {name}";
		(welcome.Width, welcome.Height, welcome.FontSize, welcome.Bold, welcome.Align, welcome.TextColor) = (14 * T, 16, 10, true, TextAlign.Center, C.Yellow);
		var meadow = map.NewObject(ObjectKind.Ellipse, 5 * T, 16 * T);
		(meadow.Name, meadow.Width, meadow.Height, meadow.Rotation) = ("Meadow", 7 * T, 3 * T, 12);
		var garden = map.NewObject(ObjectKind.Polygon, 12 * T, 6 * T);
		garden.Name = "Garden plot";
		garden.Points = [new(0, 0), new(3 * T, -4), new(3 * T + 6, 3 * T), new(-4, 3 * T)];
		// slimes from the template; the second is tougher, so its hp overrides the template's
		var slime = Place(project, map, story, "slime", 5 * T, 24 * T);
		var tough = Place(project, map, story, "slime", 8 * T, 26 * T);
		tough.Properties.First(p => p.Name == "stats").Members.Set("hp", PropertyType.Int, "20");
		var chest = Place(project, map, story, "chest", 35.5f * T, 7.6f * T);
		chest.Properties.Set("key", PropertyType.Object, slime.Id.ToString());
		var patrol = map.NewObject(ObjectKind.Polyline, 14 * T, 10 * T);
		(patrol.Name, patrol.Class) = ("Patrol", "Route");
		patrol.Points = [new(0, 0), new(12 * T, 0), new(12 * T, 10 * T), new(0, 10 * T), new(0, 2 * T)];
		patrol.Properties.Set("guard", PropertyType.Object, tough.Id.ToString());
		// tile objects: a statue from the tileset, and a crate from the props library used as a tileset, turned
		var statue = map.NewObject(ObjectKind.Tile, 14 * T, 20 * T);
		(statue.Name, statue.Tileset, statue.Tile, statue.Width, statue.Height) = ("Statue", "village", StarterTiles.Statue, T, T);
		var crate = map.NewObject(ObjectKind.Tile, 27.4f * T, 12 * T);
		var library = project.SpriteLibraries[0];
		(crate.Tileset, crate.Tile, crate.Width, crate.Height, crate.Rotation, crate.Flip) =
			(Tileset.LibraryPrefix + library.Id, library.TileId("art/props/crate.png", add: false), 16, 16, 20, true);
		story.Objects.AddRange([welcome, meadow, garden, patrol, statue, crate]);
		map.Layers.Add(story);

		// a hidden layer of notes
		var notes = new ObjectLayer { Name = "Notes", Visible = false, Opacity = 0.8f };
		var note = map.NewObject(ObjectKind.Text, 2 * T, 2 * T);
		(note.Text, note.Width, note.Height, note.FontSize) = ("Designer notes: hidden layers aren't drawn or exported as pictures.", 16 * T, 2 * T, 8);
		notes.Objects.Add(note);
		map.Layers.Add(notes);
	}

	/// <summary>A woodland that wraps east to west: a lake drawn by a surface, structures, and clouds drifting over it.</summary>
	static MapDocument WoodlandMap(Project project)
	{
		const int W = 32, H = 24;
		var map = new MapDocument(W, H, wrapX: true, wrapY: false) { Id = "woodland", Name = "Woodland", TileSize = T, Background = C.Green0 };
		map.Properties.Set("music", PropertyType.String, "forest_theme");
		var ground = map.NewTerrainLayer("Ground", "overworld");
		Array.Fill(ground.Corners, (byte)1);
		var stroke = new TerrainStroke(map, ground);
		for (int x = 0; x < W; x++)
			TerrainEditing.Paint(stroke, x, 20, 1, 2);
		for (int y = 0; y <= H; y++)
			for (int x = 0; x < W; x++)
			{
				double dx = (x - 15.5) / 6.5, dy = (y - 11.5) / 4.2;
				if (dx * dx + dy * dy <= 1)
					stroke.Set(x, y, 6);
			}
		map.Layers.Add(ground);

		var structures = new StructureLayer { Name = "Structures" };
		structures.Placements.Add(new Placement { StructureId = "cottage", X = 3, Y = 3 });
		structures.Placements.Add(new Placement { StructureId = "cottage", X = 25, Y = 13 });
		structures.Placements.Add(new Placement { StructureId = "pond", X = 24, Y = 2 });
		map.Layers.Add(structures);
		(int x, int y, int w, int h)[] taken = [(3, 3, 4, 5), (25, 13, 4, 5), (24, 2, 6, 5)];

		var trees = new ObjectLayer { Name = "Trees" };
		var rng = new Random(21);
		for (int i = 0; i < 400 && trees.Objects.Count < 40; i++)
		{
			int cx = rng.Next(W), cy = rng.Next(1, H);
			if (!IsOpenGrass(map, ground, cx, cy) || !IsOpenGrass(map, ground, cx, cy - 1)
			    || taken.Any(r => cx >= r.x - 1 && cx <= r.x + r.w && cy >= r.y - 1 && cy <= r.y + r.h + 1)
			    || trees.Objects.Any(o => Math.Abs(o.X - (cx + 0.5f) * T) < 20 && Math.Abs(o.Y - (cy + 1) * T) < 20))
				continue;
			var tree = map.NewObject(ObjectKind.Sprite, (cx + 0.5f) * T, (cy + 1) * T);
			tree.Sprite = rng.Next(2) == 0 ? "art/props/pine.png" : "art/props/tree.png";
			tree.Flip = rng.Next(2) == 0;
			trees.Objects.Add(tree);
		}
		map.Layers.Add(trees);

		// clouds above everything: repeating, faded, tinted and drifting faster than the ground as you pan
		map.Layers.Add(new ImageLayer
		{
			Name = "Clouds", Image = "art/backgrounds/clouds.png", RepeatX = true, RepeatY = true,
			Opacity = 0.35f, ParallaxX = 1.3f, ParallaxY = 1.3f, OffsetX = 24, Tint = new Rgba(225, 235, 255),
		});
		return map;
	}

	/// <summary>A dungeon of the edge set's floor and walls, a lava terrain layer over it, torches, enemies and loot.</summary>
	static MapDocument LairMap(Project project)
	{
		const int W = 24, H = 18;
		var map = new MapDocument(W, H) { Id = "wyrmlair", Name = "Wyrm's Lair", TileSize = T, Background = C.Ink };
		map.Properties.Set("dark", PropertyType.Bool, "true");
		map.Properties.Set("ambient", PropertyType.Color, "#3a4466");
		var rooms = map.NewTerrainLayer("Rooms", "dungeon");
		for (int y = 0; y < H; y++)
			for (int x = 0; x < W; x++)
			{
				bool wall = x == 0 || y == 0 || x == W - 1 || y == H - 1
				            || (x == 9 && y is not (8 or 9)) || (y == 10 && x > 9 && x is not (16 or 17));
				rooms.Corners[y * map.CornersW + x] = wall ? (byte)2 : (byte)1;
			}
		map.Layers.Add(rooms);

		// lava from the overworld set, on a layer of its own: corners left empty show the rooms below
		var lava = map.NewTerrainLayer("Lava", "overworld");
		for (int y = 0; y <= H; y++)
			for (int x = 0; x <= W; x++)
			{
				double dx = (x - 17) / 4.0, dy = (y - 14.5) / 2.2;
				if (dx * dx + dy * dy <= 1)
					lava.Corners[y * map.CornersW + x] = 5;
			}
		map.Layers.Add(lava);

		var furniture = map.NewTileLayer("Furniture");
		int set = furniture.LocalIndex("village");
		void Tile(int x, int y, int id, bool flip = false) => furniture.Cells[y * W + x] = TileLayer.Make(set, id, flipX: flip);
		foreach (int x in new[] { 3, 6, 13, 20 })
			Tile(x, 0, StarterTiles.WallTorch);
		for (int x = 2; x <= 4; x++)
			Tile(x, 1, StarterTiles.Bookshelf);
		Tile(6, 3, StarterTiles.Cauldron);
		Tile(7, 7, StarterTiles.Anvil);
		Tile(2, 15, StarterTiles.Pot);
		Tile(3, 15, StarterTiles.PotBroken, flip: true);
		Tile(4, 15, StarterTiles.Sacks);
		Tile(12, 4, StarterTiles.Statue);
		Tile(19, 4, StarterTiles.Grave);
		Tile(21, 4, StarterTiles.Grave, flip: true);
		map.Layers.Add(furniture);

		var creatures = new ObjectLayer { Name = "Creatures", DrawOrder = DrawOrder.Manual };
		var entrance = map.NewObject(ObjectKind.Point, 4 * T, 16 * T);
		entrance.Name = "entrance";
		entrance.Properties.Add(new Property { Name = "facing", Type = PropertyType.Enum, TypeName = "Direction", Value = "North" });
		creatures.Objects.Add(entrance);
		var loot = Place(project, map, creatures, "chest", 21.5f * T, 2.5f * T);
		loot.Properties.Set("gold", PropertyType.Int, "500");
		Place(project, map, creatures, "slime", 5 * T, 6 * T);
		Place(project, map, creatures, "slime", 14 * T, 6 * T);
		var guard = Place(project, map, creatures, "slime", 12 * T, 14 * T);
		guard.Properties.Add(new Property { Name = "weakness", Type = PropertyType.Enum, TypeName = "Element", Value = "Ice,Poison" });
		var boss = map.NewObject(ObjectKind.Rect, 10 * T, 11 * T);
		(boss.Name, boss.Width, boss.Height) = ("Boss room", 13 * T, 6 * T);
		boss.Properties.Set("treasure", PropertyType.Object, loot.Id.ToString());
		var title = map.NewObject(ObjectKind.Text, 10 * T, 1.2f * T);
		(title.Text, title.Width, title.Height, title.FontSize, title.Bold, title.TextColor) = ("The Wyrm's Lair", 8 * T, 16, 9, true, C.Rose);
		creatures.Objects.AddRange([boss, title]);
		map.Layers.Add(creatures);
		return map;
	}

	// ======================================================================== art

	/// <summary>Lava, tileable and looping over four frames: two waves of heat crossing each other.</summary>
	static PixelArt LavaFrame(int frame)
	{
		var a = new PixelArt(64, 64);
		double t = frame * Math.PI / 2;
		for (int y = 0; y < 64; y++)
			for (int x = 0; x < 64; x++)
			{
				double v = Math.Sin(x * Math.PI * 4 / 64 + t) + Math.Sin(y * Math.PI * 6 / 64 - t) + 0.6 * Math.Sin((x + y) * Math.PI * 2 / 64 + 2 * t);
				a.Px(x, y, v switch { < -1.2 => C.Red0, < 0.2 => C.Red1, < 1.4 => C.Orange, _ => C.Yellow });
			}
		return a;
	}

	static PixelArt LakeWater()
	{
		var a = new PixelArt(64, 64);
		for (int y = 0; y < 64; y++)
			for (int x = 0; x < 64; x++)
			{
				double v = Math.Sin(x * Math.PI * 2 / 64 + Math.Sin(y * Math.PI * 4 / 64)) + Math.Sin(y * Math.PI * 6 / 64);
				a.Px(x, y, v > 1.85 ? C.Blue1 : v < -1.75 ? C.Grey0 : C.Blue0);
			}
		return a;
	}

	static PixelArt LakeFoam()
	{
		var a = new PixelArt(64, 64);
		a.Speckle(new Random(31), 0, 0, 64, 64, 0.3, true, C.White, C.Grey4);
		return a;
	}

	static PixelArt Sparkle(int frame)
	{
		var a = new PixelArt(7, 7);
		int r = frame switch { 0 => 1, 1 => 2, 2 => 3, _ => 0 };
		if (r == 0)
			return a;
		for (int i = -r; i <= r; i++)
		{
			a.Px(3 + i, 3, i == 0 ? C.White : C.Blue2);
			a.Px(3, 3 + i, i == 0 ? C.White : C.Blue2);
		}
		return a;
	}

	static PixelArt Clouds()
	{
		var a = new PixelArt(128, 128);
		var soft = new Rgba(255, 255, 255, 150);
		var rng = new Random(5);
		for (int i = 0; i < 5; i++)
		{
			int cx = rng.Next(16, 112), cy = rng.Next(16, 112);
			for (int k = 0; k < 4; k++)
				a.Ellipse(cx + rng.Next(-10, 11), cy + rng.Next(-4, 5), rng.Next(8, 16), rng.Next(5, 9), soft);
		}
		return a;
	}

	static PixelArt DungeonFloor(int variant)
	{
		var a = new PixelArt(T, T);
		var rng = new Random(60 + variant);
		a.Rect(0, 0, T, T, C.Grey1);
		a.Speckle(rng, 0, 0, T, T, 0.18, false, C.Grey0, C.Grey2);
		a.Rect(0, 0, T, 1, C.Grey0);
		a.Rect(0, 0, 1, T, C.Grey0);
		if (variant % 3 == 0)
			a.Line(rng.Next(3, 7), rng.Next(3, 7), rng.Next(9, 13), rng.Next(9, 13), C.Grey0);
		return a;
	}

	/// <summary>A wall seen from above: its top, with a rim on every side it doesn't join another wall and a face to the south.</summary>
	static PixelArt DungeonWall(int mask)
	{
		var a = new PixelArt(T, T);
		a.Rect(0, 0, T, T, C.Grey2);
		for (int y = 3; y < T; y += 4)
		{
			a.Rect(0, y, T, 1, C.Grey1);
			for (int x = y % 8 == 3 ? 4 : 0; x < T; x += 8)
				a.Rect(x, y - 3, 1, 3, C.Grey1);
		}
		if ((mask & CellPattern.N) == 0)
			a.Rect(0, 0, T, 2, C.Grey3);
		if ((mask & CellPattern.W) == 0)
			a.Rect(0, 0, 2, T, C.Grey3);
		if ((mask & CellPattern.E) == 0)
			a.Rect(T - 2, 0, 2, T, C.Grey0);
		if ((mask & CellPattern.S) == 0)
		{
			a.Rect(0, T - 6, T, 6, C.Grey1);
			a.Rect(0, T - 6, T, 1, C.Grey3);
			a.Rect(0, T - 1, T, 1, C.Ink);
		}
		return a;
	}
}
