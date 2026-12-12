using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using static TileSharp.Core.Templates.PixelArt;

namespace TileSharp.Core.Templates;

/// <summary>Ids of the built-in project templates (plugins add their own, see <see cref="Plugins.IProjectTemplate"/>).</summary>
public static class ProjectTemplate
{
	public const string Empty = "empty";
	public const string Starter = "starter";
	public const string Showcase = "showcase";
}

/// <summary>
/// Creates new projects. Everything is returned as files (project-relative path + bytes),
/// so the caller decides where they go (desktop folder, browser folder handle, tests).
/// The starter art is generated here, so it is original and free to use.
/// </summary>
public static partial class ProjectTemplates
{
	/// <summary>Creates a project from a registered template (built-in or from a plugin).</summary>
	public static (Project project, List<ExportFile> files) Create(string name, string templateId) =>
		(Plugins.Registry.Template(templateId) ?? throw new ArgumentException($"No project template '{templateId}'")).Create(name);

	// ======================================================================== starter

	const int T = 16;

	internal static (Project, List<ExportFile>) Starter(string name)
	{
		var (project, files, village) = StarterContent(name);
		files.Add(new("maps/village.tsmap", MapFile.Write(village)));
		files.InsertRange(0, ProjectFile.Files(project));
		return (project, files);
	}

	/// <summary>The starter's project, art and village map, before they're written (the showcase builds on them).</summary>
	static (Project project, List<ExportFile> files, MapDocument village) StarterContent(string name)
	{
		var files = new List<ExportFile>();
		var project = new Project { Name = name, MapsFolder = "maps" };

		// ---- terrains
		var set = new TerrainSet { Id = "overworld", Name = "Overworld" };
		files.Add(new("art/terrain/grass.png", GrassTexture().Png()));
		files.Add(new("art/terrain/dirt.png", DirtTexture().Png()));
		files.Add(new("art/terrain/cobble.png", CobbleTexture().Png()));
		set.Terrains.Add(new TerrainDef { Name = "Grass", Texture = "art/terrain/grass.png", Color = C.Green2 });
		set.Terrains.Add(new TerrainDef { Name = "Dirt", Texture = "art/terrain/dirt.png", Color = C.Brown2, Rim = C.Brown1 });
		set.Terrains.Add(new TerrainDef { Name = "Cobblestone", Texture = "art/terrain/cobble.png", Color = C.Grey3, Rim = C.Grey1 });
		set.Terrains.Add(new TerrainDef
		{
			Name = "Water", Style = TerrainStyle.Animated, Color = C.Blue1,
			Deep = C.Blue0, Shallow = C.Blue1, Shore = C.Sand, Glint = C.Blue2, Solid = true,
		});
		project.TerrainSets.Add(set);

		// ---- tileset: walls, roofs, floors, nature, furniture, set pieces and animations
		var tiles = new Tileset { Id = "village", Name = "Village", Image = "art/tiles/village.png", TileWidth = T, TileHeight = T };
		files.Add(new(tiles.Image, StarterTiles.Sheet().Png()));
		foreach (var (tile, frames, duration) in StarterTiles.Animations())
		{
			var anim = new TileAnimation();
			foreach (int f in frames)
				anim.Frames.Add(new AnimationFrame(f, duration));
			tiles.Animations[tile] = anim;
		}
		foreach (var (tile, collision) in StarterTiles.Collisions())
			tiles.Collisions[tile] = collision;
		project.Tilesets.Add(tiles);

		// ---- props
		project.SpriteLibraries.Add(new SpriteLibrary { Id = "props", Name = "Props", Folder = "art/props" });
		void Prop(string file, PixelArt art) => files.Add(new($"art/props/{file}.png", art.Png()));
		Prop("tree", Tree());
		Prop("pine", Pine());
		Prop("bush", Bush());
		Prop("rock", Rock());
		Prop("chest", Chest());
		Prop("sign", Sign());
		Prop("barrel", Barrel());
		Prop("crate", Crate());
		Prop("lamp", Sheet(Lamp, 12, 24, 4));
		Prop("campfire", Sheet(Campfire, 16, 16, 4));
		Prop("slime", Sheet(Slime, 16, 16, 4));
		project.SpriteSheets.Add(new SpriteSheet { Path = "art/props/lamp.png", FrameWidth = 12, FrameHeight = 24, Durations = [160, 120, 180, 120] });
		project.SpriteSheets.Add(new SpriteSheet { Path = "art/props/campfire.png", FrameWidth = 16, FrameHeight = 16, Durations = [100, 100, 100, 100] });
		project.SpriteSheets.Add(new SpriteSheet { Path = "art/props/slime.png", FrameWidth = 16, FrameHeight = 16, Durations = [180, 120, 180, 120] });
		// what blocks: trunks, footprints and posts (you walk behind treetops and lamp heads); the slime is an enemy, not a wall
		void Blocks(string file, CollisionKind kind, float x, float y, float w, float h) => project.SpriteCollisions[$"art/props/{file}.png"] = new Collision(kind, x, y, w, h);
		Blocks("tree", CollisionKind.Box, 12, 30, 9, 9);
		Blocks("pine", CollisionKind.Box, 8, 32, 8, 8);
		Blocks("bush", CollisionKind.Circle, 3, 3, 14, 11);
		Blocks("rock", CollisionKind.Box, 2, 3, 12, 9);
		Blocks("chest", CollisionKind.Box, 1, 3, 14, 11);
		Blocks("sign", CollisionKind.Box, 6, 10, 4, 7);
		Blocks("barrel", CollisionKind.Box, 1, 6, 10, 10);
		Blocks("crate", CollisionKind.Box, 1, 4, 14, 12);
		Blocks("lamp", CollisionKind.Box, 4, 18, 4, 6);
		Blocks("campfire", CollisionKind.Circle, 2, 6, 12, 10);

		// ---- export + sample map
		var profile = new ExportProfile { Id = "default", Name = "PNG + JSON" };
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Image, Path = "export/{map}.png", IncludeObjects = true });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Json, Path = "export/{map}.json" });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Collision, Path = "export/{map}_collision.json" });
		project.ExportProfiles.Add(profile);
		var tiled = new ExportProfile { Id = "tiled", Name = "Tiled" };
		tiled.Steps.Add(new ExportStep { Kind = ExportKind.Tiled, Path = "export/tiled/{map}.tmj" });
		project.ExportProfiles.Add(tiled);
		project.DefaultExportProfile = "default";

		return (project, files, VillageMap(project));
	}

	// ======================================================================== terrain textures (64 x 64, tileable)

	static PixelArt GrassTexture()
	{
		var a = new PixelArt(64, 64);
		var rng = new Random(11);
		a.Rect(0, 0, 64, 64, C.Green2);
		a.Speckle(rng, 0, 0, 64, 64, 0.12, false, C.Green1, C.Green3);
		// little blades
		for (int i = 0; i < 40; i++)
		{
			int x = rng.Next(64), y = rng.Next(64);
			a.Px(x, y, C.Green3);
			a.Px(x, (y + 1) % 64, C.Green1);
		}
		return a;
	}

	static PixelArt DirtTexture()
	{
		var a = new PixelArt(64, 64);
		var rng = new Random(12);
		a.Rect(0, 0, 64, 64, C.Brown2);
		a.Speckle(rng, 0, 0, 64, 64, 0.16, false, C.Brown1, C.Brown3);
		for (int i = 0; i < 18; i++)
		{
			int x = rng.Next(64), y = rng.Next(64);
			a.Px(x, y, C.Grey3);
			a.Px((x + 1) % 64, y, C.Grey2);
		}
		return a;
	}

	static PixelArt CobbleTexture()
	{
		var a = new PixelArt(64, 64);
		var rng = new Random(13);
		a.Rect(0, 0, 64, 64, C.Grey1);
		// rounded stones on an 8 px grid, offset every other row
		for (int row = 0; row < 8; row++)
			for (int col = 0; col < 8; col++)
			{
				int ox = col * 8 + (row % 2) * 4, oy = row * 8;
				var tone = rng.Next(3) switch { 0 => C.Grey2, 1 => C.Grey3, _ => C.Grey3 };
				for (int y = 1; y < 7; y++)
					for (int x = 1; x < 7; x++)
						if (!((x == 1 || x == 6) && (y == 1 || y == 6)))
							a.Px((ox + x) % 64, oy + y, tone);
				a.Px((ox + 2) % 64, oy + 2, C.Grey4);
			}
		return a;
	}

	// ======================================================================== props

	static PixelArt Tree()
	{
		var a = new PixelArt(32, 40);
		a.Rect(14, 26, 5, 13, C.Brown1);
		a.Rect(14, 26, 2, 13, C.Brown2);
		a.Rect(12, 37, 9, 2, C.Brown1);
		a.Ellipse(16, 17, 14, 12, C.Green1);
		a.Ellipse(15, 14, 12, 10, C.Green2);
		a.Ellipse(12, 10, 6, 5, C.Green3);
		a.Speckle(new Random(41), 3, 4, 26, 24, 0.06, false, C.Green1, C.Green3);
		a.Outline();
		return a;
	}

	static PixelArt Pine()
	{
		var a = new PixelArt(24, 40);
		a.Rect(10, 32, 4, 7, C.Brown1);
		for (int tier = 0; tier < 3; tier++)
		{
			int top = 2 + tier * 9, h = 14;
			for (int y = 0; y < h; y++)
			{
				int half = 2 + y * (6 + tier * 2) / h;
				a.Rect(12 - half, top + y, half * 2, 1, y < 3 ? C.Green3 : C.Green1);
				a.Rect(12 - half, top + y, half, 1, y < 3 ? C.Green3 : C.Green2);
			}
		}
		a.Outline();
		return a;
	}

	static PixelArt Bush()
	{
		var a = new PixelArt(20, 14);
		a.Ellipse(10, 8, 9, 6, C.Green1);
		a.Ellipse(8, 7, 6, 4.5, C.Green2);
		a.Ellipse(6, 5, 3, 2, C.Green3);
		a.Px(13, 6, C.Red1);
		a.Px(5, 9, C.Red1);
		a.Px(11, 10, C.Red1);
		a.Outline();
		return a;
	}

	static PixelArt Rock()
	{
		var a = new PixelArt(16, 12);
		a.Ellipse(8, 7, 7, 5, C.Grey2);
		a.Ellipse(7, 6, 5, 3.5, C.Grey3);
		a.Px(5, 4, C.Grey4);
		a.Px(6, 4, C.Grey4);
		a.Outline();
		return a;
	}

	static PixelArt Chest()
	{
		var a = new PixelArt(16, 14);
		a.Rect(1, 5, 14, 8, C.Brown1);
		a.Rect(1, 2, 14, 4, C.Brown2);
		a.Rect(1, 2, 14, 1, C.Brown3);
		a.Rect(1, 6, 14, 1, C.Gold);
		a.Rect(7, 5, 2, 3, C.Gold);
		a.Px(7, 6, C.Brown0);
		a.Outline();
		return a;
	}

	static PixelArt Sign()
	{
		var a = new PixelArt(16, 18);
		a.Rect(7, 9, 2, 8, C.Brown1);
		a.Rect(1, 2, 14, 8, C.Brown2);
		a.Rect(1, 2, 14, 1, C.Brown3);
		a.Rect(3, 4, 9, 1, C.Brown0);
		a.Rect(3, 6, 6, 1, C.Brown0);
		a.Outline();
		return a;
	}

	static PixelArt Barrel()
	{
		var a = new PixelArt(12, 16);
		a.Rect(1, 1, 10, 14, C.Brown1);
		a.Rect(2, 1, 4, 14, C.Brown2);
		a.Rect(1, 3, 10, 1, C.Grey2);
		a.Rect(1, 11, 10, 1, C.Grey2);
		a.Rect(2, 0, 8, 1, C.Brown3);
		a.Outline();
		return a;
	}

	static PixelArt Crate()
	{
		var a = new PixelArt(16, 16);
		a.Rect(1, 1, 14, 14, C.Brown2);
		a.Rect(1, 1, 14, 2, C.Brown3);
		a.Line(2, 3, 13, 14, C.Brown1);
		a.Line(13, 3, 2, 14, C.Brown1);
		a.Rect(1, 13, 14, 2, C.Brown1);
		a.Outline(C.Brown0);
		return a;
	}

	/// <summary>Frames side by side, drawn by <paramref name="frame"/>.</summary>
	static PixelArt Sheet(Func<int, PixelArt> frame, int w, int h, int count)
	{
		var sheet = new PixelArt(w * count, h);
		for (int i = 0; i < count; i++)
			sheet.Draw(frame(i), i * w, 0);
		return sheet;
	}

	static PixelArt Lamp(int frame)
	{
		var a = new PixelArt(12, 24);
		a.Rect(5, 10, 2, 13, C.Grey1);
		a.Rect(3, 22, 6, 2, C.Grey1);
		a.Rect(3, 3, 6, 7, C.Grey0);
		a.Rect(4, 4, 4, 5, frame % 2 == 0 ? C.Yellow : C.Gold);
		a.Px(frame == 2 ? 5 : 6, frame == 1 ? 6 : 5, C.White);
		a.Rect(2, 2, 8, 1, C.Grey1);
		a.Outline();
		return a;
	}

	static PixelArt Campfire(int frame)
	{
		var a = new PixelArt(16, 16);
		a.Line(2, 14, 13, 11, C.Brown1);
		a.Line(2, 11, 13, 14, C.Brown2);
		int h = 7 + (frame % 2 == 0 ? 1 : -1);
		double sway = frame switch { 1 => -1, 3 => 1, _ => 0 };
		a.Ellipse(8 + sway * 0.5, 12 - h / 2.0, 4, h / 2.0, C.Red1);
		a.Ellipse(8 + sway, 12 - h / 2.0 + 1, 2.5, h / 2.0 - 1.5, C.Orange);
		a.Ellipse(8 + sway, 11, 1.2, 1.6, C.Yellow);
		if (frame % 2 == 1)
			a.Px(9 - (int)sway, 2, C.Gold);
		a.Outline();
		return a;
	}

	static PixelArt Slime(int frame)
	{
		// squash and stretch
		var a = new PixelArt(16, 16);
		double h = frame switch { 0 => 9, 1 => 10, 2 => 8, _ => 10 };
		double w = frame switch { 0 => 6.5, 1 => 6, 2 => 7.2, _ => 6 };
		a.Ellipse(8, 15 - h / 2, w, h / 2, C.Green2);
		a.Ellipse(7, 15 - h / 2 - 1, w - 2, h / 2 - 2, C.Green3);
		int eyeY = (int)(15 - h / 2) - 1;
		a.Px(6, eyeY, C.Ink);
		a.Px(10, eyeY, C.Ink);
		a.Px(5, eyeY - 2, C.White);
		a.Outline();
		return a;
	}

	// ======================================================================== sample map

	static MapDocument VillageMap(Project project)
	{
		const int W = 40, H = 30;
		// wraps both ways: the crossroads runs off every edge and the forest ring meets itself at the seam
		var map = new MapDocument(W, H, wrapX: true, wrapY: true) { Id = "village", Name = "Village", TileSize = T };
		map.Properties.Set("music", PropertyType.String, "village_theme");
		map.Properties.Set("difficulty", PropertyType.Int, "1");

		// ---- ground: grass, a crossroads of dirt, a cobbled square and a pond
		var ground = map.NewTerrainLayer("Ground", "overworld");
		Array.Fill(ground.Corners, (byte)1);
		var stroke = new TerrainStroke(map, ground);
		for (int x = 0; x <= W; x++)
			TerrainEditing.Paint(stroke, x, 15, 1, 2);
		for (int y = 0; y <= H; y++)
			TerrainEditing.Paint(stroke, 20, y, 1, 2);
		for (int y = 11; y <= 19; y++)
			for (int x = 15; x <= 25; x++)
				stroke.Set(x, y, 3);
		for (int y = 0; y <= H; y++)
			for (int x = 0; x <= W; x++)
			{
				double dx = (x - 31.5) / 5.5, dy = (y - 23.5) / 3.8;
				if (dx * dx + dy * dy <= 1)
					stroke.Set(x, y, 4);
			}
		map.Layers.Add(ground);

		// ---- buildings and details from the tileset
		var tiles = map.NewTileLayer("Buildings");
		int set = tiles.LocalIndex("village");
		void Tile(int x, int y, int id)
		{
			if (map.TryCellIndex(x, y, out int i))
				tiles.Cells[i] = TileLayer.Make(set, id);
		}
		void Block(int x0, int y0, int first, int w = 3, int h = 3)
		{
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
					Tile(x0 + x, y0 + y, first + y * StarterTiles.Columns + x);
		}
		// a house: a 3-row roof (ridge, slope, eave) over an upper and a lower wall course
		void House(int x0, int y0, int w, int roof, int[] upper, int[] lower, bool dormer)
		{
			int block = roof switch { 0 => StarterTiles.RoofRed, 1 => StarterTiles.RoofSlate, 2 => StarterTiles.RoofThatch, _ => StarterTiles.RoofMoss };
			for (int r = 0; r < 3; r++)
				for (int x = 0; x < w; x++)
					Tile(x0 + x, y0 + r, StarterTiles.RoofPart(block, x == 0 ? 0 : x == w - 1 ? 2 : 1, r));
			Tile(x0 + w - 2, y0, StarterTiles.RoofExtra(roof, 0));
			if (dormer)
				Tile(x0 + w / 2, y0 + 1, StarterTiles.RoofExtra(roof, 1));
			for (int x = 0; x < w; x++)
			{
				Tile(x0 + x, y0 + 3, upper[x % upper.Length]);
				Tile(x0 + x, y0 + 4, lower[x % lower.Length]);
			}
		}

		// a stone house with a red roof: lit windows, torches either side of the door
		House(5, 4, 6, 0, [StarterTiles.StoneWall, StarterTiles.StoneWindowLit, StarterTiles.StoneWall2, StarterTiles.StoneMossy, StarterTiles.StoneWindowLit, StarterTiles.StoneWall],
			[StarterTiles.StoneBase, StarterTiles.StoneBaseGrate, StarterTiles.StoneBase2, StarterTiles.StoneBaseMossy, StarterTiles.StoneBase, StarterTiles.StoneBaseBarrel], dormer: true);
		Tile(7, 8, StarterTiles.StoneDoor);
		Tile(6, 7, StarterTiles.WallTorch);
		Tile(8, 7, StarterTiles.WallTorch);
		Tile(9, 7, StarterTiles.StoneBanner);
		// a timber-framed house with a slate roof
		House(27, 3, 5, 1, [StarterTiles.TimberWall, StarterTiles.TimberWindowLit, StarterTiles.TimberCross, StarterTiles.TimberWindowDark, StarterTiles.TimberWall],
			[StarterTiles.TimberBase, StarterTiles.TimberBaseWindow, StarterTiles.TimberDoor, StarterTiles.TimberBaseCross, StarterTiles.TimberBase], dormer: true);
		// a plank cottage with a thatched roof
		House(12, 21, 4, 2, [StarterTiles.PlankWall, StarterTiles.PlankWindowLit, StarterTiles.PlankWindowDark, StarterTiles.PlankWall],
			[StarterTiles.PlankBase, StarterTiles.PlankDoor, StarterTiles.PlankBaseWindow, StarterTiles.PlankBase], dormer: false);
		Tile(16, 25, StarterTiles.Woodpile);
		Tile(11, 25, StarterTiles.Haystack);

		// the square: a fountain with a spout, a market stall, flags, braziers and benches
		Block(19, 14, StarterTiles.Basin);
		Tile(20, 15, StarterTiles.Spout);
		Block(16, 11, StarterTiles.Stall);
		Tile(15, 12, StarterTiles.Crate);
		Tile(15, 13, StarterTiles.Barrel);
		Tile(22, 11, StarterTiles.Flag);
		Tile(24, 11, StarterTiles.Flag);
		Tile(16, 18, StarterTiles.Brazier);
		Tile(24, 18, StarterTiles.Brazier);
		Tile(17, 15, StarterTiles.Bench);
		Tile(23, 15, StarterTiles.Bench);
		Tile(23, 13, StarterTiles.Signpost);

		// a fence with a gate south of the stone house, a garden beside it
		for (int x = 3; x <= 14; x++)
			Tile(x, 12, x == 3 ? StarterTiles.FenceLeft : x == 14 ? StarterTiles.FenceRight : x == 8 ? StarterTiles.Gate : StarterTiles.Fence);
		Block(12, 6, StarterTiles.Garden);
		Tile(11, 9, StarterTiles.Bucket);
		// a hedge and a well by the timber house
		for (int x = 26; x <= 32; x++)
			if (x != 29)
				Tile(x, 9, x is 26 or 30 ? StarterTiles.HedgeLeft : x is 28 or 32 ? StarterTiles.HedgeRight : StarterTiles.Hedge);
		Block(33, 5, StarterTiles.Well, 2, 2);
		// a dock, lily pads and reeds on the pond
		Block(30, 19, StarterTiles.Dock);
		foreach (var (x, y) in new[] { (28, 24), (35, 23), (33, 26), (27, 23) })
			Tile(x, y, StarterTiles.LilyPad);
		foreach (var (x, y) in new[] { (26, 21), (37, 22), (36, 26), (28, 27) })
			Tile(x, y, StarterTiles.Reeds);
		// stumps and a log at the forest's edge
		Tile(3, 17, StarterTiles.Stump);
		Tile(37, 18, StarterTiles.Log);
		Tile(2, 9, StarterTiles.Log);

		// flowers, grasses, ferns, mushrooms and pebbles on open grass; some flowers sway
		var rng = new Random(7);
		int[] nature =
		[
			StarterTiles.FlowersRed, StarterTiles.FlowersYellow, StarterTiles.FlowersBlue, StarterTiles.FlowersWhite,
			StarterTiles.TallGrass, StarterTiles.TallGrass2, StarterTiles.Fern, StarterTiles.MushroomRed, StarterTiles.MushroomBrown,
			StarterTiles.Pebbles, StarterTiles.SmallRock, StarterTiles.FlowerSway,
		];
		for (int i = 0; i < 90; i++)
		{
			int x = rng.Next(W), y = rng.Next(H);
			if (!IsOpenGrass(map, ground, x, y) || map.GetTile(tiles, x, y) != 0)
				continue;
			Tile(x, y, nature[rng.Next(nature.Length)]);
		}
		map.Layers.Add(tiles);

		// ---- props
		var props = new ObjectLayer { Name = "Props" };
		// a sprite standing at (x, y) needs open grass and no tiles under its whole footprint
		bool Clear(double x, double y, int widthCells, int heightCells)
		{
			int cx = (int)(x / T), cy = (int)(y / T);
			for (int ty = cy - heightCells; ty <= cy; ty++)
				for (int tx = cx - widthCells / 2; tx <= cx + widthCells / 2; tx++)
					if (!IsOpenGrass(map, ground, tx, ty) || map.GetTile(tiles, tx, ty) != 0)
						return false;
			return true;
		}
		var taken = new List<(double x, double y, double r)>();
		bool Free(double x, double y, double r) => taken.All(t => (t.x - x) * (t.x - x) + (t.y - y) * (t.y - y) > (t.r + r) * (t.r + r));
		void Place(string sprite, double x, double y, double r, bool flip = false)
		{
			var o = map.NewObject(ObjectKind.Sprite, (float)x, (float)y);
			o.Sprite = $"art/props/{sprite}.png";
			o.Flip = flip;
			props.Objects.Add(o);
			taken.Add((x, y, r));
		}
		// a ring of trees around the village
		for (int i = 0; i < 400 && props.Objects.Count < 46; i++)
		{
			double x = rng.Next(W * T), y = rng.Next(H * T);
			bool nearEdge = x < 72 || y < 72 || x > W * T - 72 || y > H * T - 56;
			if (!nearEdge || !Clear(x, y, 2, 2) || !Free(x, y, 14))
				continue;
			Place(rng.Next(3) == 0 ? "pine" : "tree", x, y, 14, rng.Next(2) == 0);
		}
		// scattered bushes and rocks
		for (int i = 0; i < 300 && props.Objects.Count < 72; i++)
		{
			double x = rng.Next(W * T), y = rng.Next(H * T);
			if (!Clear(x, y, 1, 1) || !Free(x, y, 10))
				continue;
			Place(rng.Next(3) == 0 ? "rock" : "bush", x, y, 10, rng.Next(2) == 0);
		}
		// village life
		Place("chest", 13 * T, 11.6 * T, 8);
		Place("barrel", 5.3 * T, 11.4 * T, 6);
		Place("barrel", 6.1 * T, 11.7 * T, 6);
		Place("crate", 26 * T, 10.8 * T, 8);
		Place("crate", 26.4 * T, 11.6 * T, 8);
		foreach (var lx in new[] { 15.5, 24.5 })
		{
			Place("lamp", lx * T, 11.2 * T, 6);
			Place("lamp", lx * T, 19.6 * T, 6);
		}
		Place("campfire", 9 * T, 20 * T, 10);
		Place("slime", 28 * T, 20.6 * T, 8);
		Place("slime", 34.5 * T, 20.2 * T, 8, flip: true);
		map.Layers.Add(props);

		// ---- markers for the game
		var markers = new ObjectLayer { Name = "Markers" };
		var start = map.NewObject(ObjectKind.Point, 20 * T, 18.5f * T);
		start.Name = "start";
		var square = map.NewObject(ObjectKind.Circle, 20 * T, 15 * T);
		square.Name = "Village square";
		square.Radius = 5 * T;
		var pond = map.NewObject(ObjectKind.Circle, 31.5f * T, 23.5f * T);
		pond.Name = "Pond";
		pond.Radius = 5 * T;
		pond.Properties.Set("fishing", PropertyType.Bool, "true");
		var spawn = map.NewObject(ObjectKind.Rect, 2 * T, 21 * T);
		spawn.Name = "Spawn zone";
		spawn.Width = 8 * T;
		spawn.Height = 6 * T;
		spawn.Properties.Set("enemy", PropertyType.String, "slime");
		spawn.Properties.Set("count", PropertyType.Int, "3");
		markers.Objects.AddRange([start, square, pond, spawn]);
		map.Layers.Add(markers);
		return map;
	}

	/// <summary>All four corners of a cell are grass.</summary>
	static bool IsOpenGrass(MapDocument map, TerrainLayer ground, int cx, int cy) =>
		map.HasCell(cx, cy) && map.GetCorner(ground, cx, cy) == 1 && map.GetCorner(ground, cx + 1, cy) == 1
		&& map.GetCorner(ground, cx, cy + 1) == 1 && map.GetCorner(ground, cx + 1, cy + 1) == 1;
}
