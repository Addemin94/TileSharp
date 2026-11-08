using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using static TileSharp.Core.Templates.PixelArt;

namespace TileSharp.Core.Templates;

/// <summary>
/// The starter project's tileset: 16 x 14 tiles of 16 px, generated so it's original and free to use.
/// Lit from the top-left, outlined in dark ink, laid out in groups: walls (upper and lower courses),
/// 3 x 3 roof blocks, floors and paths, fences and hedges, nature, furniture, animated tiles and 3 x 3
/// set pieces (fountain basin, cliff, market stall, dock, garden).
/// </summary>
internal static class StarterTiles
{
	const int T = 16;
	public const int Columns = 16, Rows = 14;

	static int Id(int col, int row) => row * Columns + col;

	// ---- row 0: upper wall courses (windows), row 1: lower courses (doors, plinth)
	public static readonly int StoneWall = Id(0, 0), StoneWall2 = Id(1, 0), StoneMossy = Id(2, 0), StoneCracked = Id(3, 0),
		StoneWindowLit = Id(4, 0), StoneWindowDark = Id(5, 0), TimberWall = Id(6, 0), TimberCross = Id(7, 0),
		TimberWindowLit = Id(8, 0), TimberWindowDark = Id(9, 0), PlankWall = Id(10, 0), PlankWindowLit = Id(11, 0),
		PlankWindowDark = Id(12, 0), StoneShopSign = Id(13, 0), StoneVent = Id(14, 0), StoneBanner = Id(15, 0);
	public static readonly int StoneBase = Id(0, 1), StoneBase2 = Id(1, 1), StoneBaseMossy = Id(2, 1), StoneBaseCracked = Id(3, 1),
		StoneDoor = Id(4, 1), StoneDoorOpen = Id(5, 1), TimberBase = Id(6, 1), TimberBaseCross = Id(7, 1),
		TimberDoor = Id(8, 1), TimberBaseWindow = Id(9, 1), PlankBase = Id(10, 1), PlankDoor = Id(11, 1),
		PlankBaseWindow = Id(12, 1), StoneBaseBarrel = Id(13, 1), StoneBaseGrate = Id(14, 1), StoneBaseSteps = Id(15, 1);

	// ---- rows 2-4: roofs as 3 x 3 blocks (ridge / slope / eave, left / middle / right), then extras per roof
	public static readonly int RoofRed = Id(0, 2), RoofSlate = Id(3, 2), RoofThatch = Id(6, 2), RoofMoss = Id(9, 2);
	/// <summary>Extras column per roof (red, slate, thatch, moss): ridge with chimney, slope with dormer, slope with chimney.</summary>
	public static int RoofExtra(int roof, int kind) => Id(12 + roof, 2 + kind);
	public static int RoofPart(int block, int col, int row) => block + row * Columns + col;

	// ---- row 5: floors and paths
	public static readonly int WoodFloor = Id(0, 5), WoodFloorDark = Id(1, 5), StoneFloor = Id(2, 5), CheckerFloor = Id(3, 5),
		Rug = Id(4, 5), BrickPath = Id(5, 5), CobblePath = Id(6, 5), SandPath = Id(7, 5), StoneStairs = Id(8, 5), WoodStairs = Id(9, 5),
		Ladder = Id(10, 5), BridgeH = Id(11, 5), BridgeV = Id(12, 5), Hole = Id(13, 5), Grate = Id(14, 5), Trapdoor = Id(15, 5);

	// ---- row 6: fences, low walls, hedges, well (2 x 2), stump, log
	public static readonly int FenceLeft = Id(0, 6), Fence = Id(1, 6), FenceRight = Id(2, 6), FencePost = Id(3, 6), FenceV = Id(4, 6),
		Gate = Id(5, 6), LowWallLeft = Id(6, 6), LowWall = Id(7, 6), LowWallRight = Id(8, 6), HedgeLeft = Id(9, 6), Hedge = Id(10, 6),
		HedgeRight = Id(11, 6), Well = Id(12, 6), Stump = Id(14, 6), Log = Id(15, 6);

	// ---- row 7: nature
	public static readonly int FlowersRed = Id(0, 7), FlowersYellow = Id(1, 7), FlowersBlue = Id(2, 7), FlowersWhite = Id(3, 7),
		TallGrass = Id(4, 7), TallGrass2 = Id(5, 7), Fern = Id(6, 7), MushroomRed = Id(7, 7), MushroomBrown = Id(8, 7), Pebbles = Id(9, 7),
		SmallRock = Id(10, 7), LilyPad = Id(11, 7) /* 12-13: the well's bottom half */, Reeds = Id(14, 7), Haystack = Id(15, 7);

	// ---- row 8: furniture and props
	public static readonly int Crate = Id(0, 8), Barrel = Id(1, 8), Sacks = Id(2, 8), Pot = Id(3, 8), PotBroken = Id(4, 8), Chest = Id(5, 8),
		Table = Id(6, 8), Chair = Id(7, 8), Bookshelf = Id(8, 8), Anvil = Id(9, 8), Cauldron = Id(10, 8), Signpost = Id(11, 8),
		Bench = Id(12, 8), Woodpile = Id(13, 8), Grave = Id(14, 8), Bucket = Id(15, 8);

	// ---- rows 9-10: animations, four frames each
	public static readonly int Water = Id(0, 9), Waterfall = Id(4, 9), Lava = Id(8, 9), WallTorch = Id(12, 9);
	public static readonly int Spout = Id(0, 10), Flag = Id(4, 10), FlowerSway = Id(8, 10), Brazier = Id(12, 10);

	// ---- rows 11-13: set pieces as 3 x 3 blocks
	public static readonly int Basin = Id(0, 11), Cliff = Id(3, 11), Stall = Id(6, 11), Dock = Id(9, 11), Garden = Id(12, 11);
	public static readonly int Cave = Id(15, 11), CliffStairs = Id(15, 12), Statue = Id(15, 13);

	/// <summary>The animations: (first tile, frame duration). Each runs over its four tiles; the basin's middle shows the water.</summary>
	public static IEnumerable<(int tile, int[] frames, int duration)> Animations()
	{
		int[] Four(int first) => [first, first + 1, first + 2, first + 3];
		yield return (Water, Four(Water), 220);
		yield return (Waterfall, Four(Waterfall), 110);
		yield return (Lava, Four(Lava), 300);
		yield return (WallTorch, Four(WallTorch), 110);
		yield return (Spout, Four(Spout), 120);
		yield return (Flag, Four(Flag), 150);
		yield return (FlowerSway, Four(FlowerSway), 320);
		yield return (Brazier, Four(Brazier), 100);
		yield return (Basin + Columns + 1, Four(Water), 220);
	}

	// ======================================================================== collision

	/// <summary>What blocks movement, per tile: walls and roofs whole, props by their shape; floors, paths and bridges walkable.</summary>
	public static Dictionary<int, Collision> Collisions()
	{
		var c = new Dictionary<int, Collision>();
		var solid = Collision.Solid;
		Collision Box(float x, float y, float w, float h) => new(CollisionKind.Box, x, y, w, h);
		Collision Circle(float x, float y, float w, float h) => new(CollisionKind.Circle, x, y, w, h);
		void Range(int first, int count, Collision k)
		{
			for (int i = 0; i < count; i++)
				c[first + i] = k;
		}
		// buildings: both wall courses, the four roof blocks and their extras
		Range(Id(0, 0), 32, solid);
		for (int row = 2; row <= 4; row++)
			Range(Id(0, row), 16, solid);
		// paths and floors stay walkable; a hole doesn't; bridges cross water
		c[Hole] = solid;
		c[BridgeH] = new Collision(CollisionKind.Walkable);
		c[BridgeV] = new Collision(CollisionKind.Walkable);
		// fences, low walls, hedges, the well, stumps and logs
		c[FenceLeft] = Box(6, 5, 10, 9);
		c[Fence] = Box(0, 5, 16, 9);
		c[FenceRight] = Box(0, 5, 10, 9);
		c[FencePost] = Box(6, 2, 4, 14);
		c[FenceV] = Box(5, 0, 7, 16);
		c[LowWallLeft] = Box(2, 5, 14, 11);
		c[LowWall] = Box(0, 5, 16, 11);
		c[LowWallRight] = Box(0, 5, 14, 11);
		c[HedgeLeft] = Box(1, 3, 15, 12);
		c[Hedge] = Box(0, 3, 16, 12);
		c[HedgeRight] = Box(0, 3, 15, 12);
		foreach (int w in new[] { Well, Well + 1, Well + Columns, Well + Columns + 1 })
			c[w] = solid;
		c[Stump] = Box(3, 6, 10, 8);
		c[Log] = Box(1, 6, 14, 7);
		// nature: only the solid bits
		c[SmallRock] = Box(2, 6, 12, 8);
		c[Haystack] = Circle(1, 3, 14, 12);
		// furniture and props
		c[Crate] = Box(1, 2, 14, 13);
		c[Barrel] = Box(3, 2, 10, 13);
		c[Sacks] = Box(1, 5, 14, 10);
		c[Pot] = Circle(2, 4, 12, 12);
		c[Chest] = Box(1, 3, 14, 12);
		c[Table] = Box(1, 4, 14, 11);
		c[Bookshelf] = solid;
		c[Anvil] = Box(0, 5, 14, 9);
		c[Cauldron] = Circle(1, 3, 14, 13);
		c[Signpost] = Box(6, 4, 4, 12);
		c[Woodpile] = Box(1, 2, 15, 13);
		c[Grave] = Box(4, 4, 8, 10);
		// animations (every frame, as maps use the first): water, waterfall and lava block; so do the walls with torches
		foreach (int first in new[] { Water, Waterfall, Lava, WallTorch, Spout })
			Range(first, 4, solid);
		Range(Flag, 4, Box(2, 0, 3, 16));
		Range(Brazier, 4, Circle(3, 6, 10, 10));
		// set pieces: the fountain and the cliff block, the stall's counter; docks and gardens are walkable
		for (int r = 0; r < 3; r++)
			for (int col = 0; col < 3; col++)
			{
				c[Basin + r * Columns + col] = solid;
				c[Cliff + r * Columns + col] = r == 0 ? Box(0, 7, 16, 9) : solid;
				if (r > 0)
					c[Stall + r * Columns + col] = r == 1 ? Box(0, 8, 16, 8) : solid;
				c[Dock + r * Columns + col] = new Collision(CollisionKind.Walkable);
			}
		c[Statue] = Box(3, 2, 10, 14);
		return c;
	}

	// ======================================================================== the sheet

	public static PixelArt Sheet()
	{
		var sheet = new PixelArt(Columns * T, Rows * T);
		void Put(int id, PixelArt tile) => sheet.Draw(tile, id % Columns * T, id / Columns * T);
		void Block(int first, Func<int, int, PixelArt> part)
		{
			for (int r = 0; r < 3; r++)
				for (int c = 0; c < 3; c++)
					Put(first + r * Columns + c, part(c, r));
		}

		// walls
		Put(StoneWall, StoneWallTile(1));
		Put(StoneWall2, StoneWallTile(2));
		Put(StoneMossy, StoneWallTile(3, mossy: true));
		Put(StoneCracked, StoneWallTile(4, cracked: true));
		Put(StoneWindowLit, Window(StoneWallTile(5), lit: true));
		Put(StoneWindowDark, Window(StoneWallTile(6), lit: false));
		Put(TimberWall, TimberTile(TimberKind.Plain, lower: false));
		Put(TimberCross, TimberTile(TimberKind.Cross, lower: false));
		Put(TimberWindowLit, TimberTile(TimberKind.WindowLit, lower: false));
		Put(TimberWindowDark, TimberTile(TimberKind.WindowDark, lower: false));
		Put(PlankWall, PlankTile(lower: false));
		Put(PlankWindowLit, Window(PlankTile(lower: false), lit: true));
		Put(PlankWindowDark, Window(PlankTile(lower: false), lit: false));
		Put(StoneShopSign, ShopSign(StoneWallTile(7)));
		Put(StoneVent, Vent(StoneWallTile(8)));
		Put(StoneBanner, Banner(StoneWallTile(9)));
		Put(StoneBase, Plinth(StoneWallTile(10)));
		Put(StoneBase2, Plinth(StoneWallTile(11)));
		Put(StoneBaseMossy, Plinth(StoneWallTile(12, mossy: true), mossy: true));
		Put(StoneBaseCracked, Plinth(StoneWallTile(13, cracked: true)));
		Put(StoneDoor, Door(Plinth(StoneWallTile(14)), open: false, stoneFrame: true));
		Put(StoneDoorOpen, Door(Plinth(StoneWallTile(15)), open: true, stoneFrame: true));
		Put(TimberBase, TimberTile(TimberKind.Plain, lower: true));
		Put(TimberBaseCross, TimberTile(TimberKind.Cross, lower: true));
		Put(TimberDoor, Door(TimberTile(TimberKind.Plain, lower: true), open: false, stoneFrame: false));
		Put(TimberBaseWindow, TimberTile(TimberKind.WindowLit, lower: true));
		Put(PlankBase, PlankTile(lower: true));
		Put(PlankDoor, Door(PlankTile(lower: true), open: false, stoneFrame: false));
		Put(PlankBaseWindow, Window(PlankTile(lower: true), lit: false, low: true));
		Put(StoneBaseBarrel, Overlay(Plinth(StoneWallTile(16)), BarrelTile()));
		Put(StoneBaseGrate, CellarGrate(Plinth(StoneWallTile(17))));
		Put(StoneBaseSteps, DoorSteps(Plinth(StoneWallTile(18))));

		// roofs
		var roofs = new[] { RedRoof, SlateRoof, ThatchRoof, MossRoof };
		var blocks = new[] { RoofRed, RoofSlate, RoofThatch, RoofMoss };
		for (int i = 0; i < 4; i++)
		{
			var ramp = roofs[i];
			Block(blocks[i], (c, r) => RoofTile(ramp, c, r));
			Put(RoofExtra(i, 0), Chimney(RoofTile(ramp, 1, 0), onRidge: true));
			Put(RoofExtra(i, 1), Dormer(RoofTile(ramp, 1, 1), ramp));
			Put(RoofExtra(i, 2), Chimney(RoofTile(ramp, 1, 1), onRidge: false));
		}

		// floors and paths
		Put(WoodFloor, WoodFloorTile(C.Brown2, C.Brown1, C.Brown3, C.Brown0));
		Put(WoodFloorDark, WoodFloorTile(C.Brown1, C.Brown0, C.Brown2, C.Ink));
		Put(StoneFloor, StoneFloorTile());
		Put(CheckerFloor, CheckerTile());
		Put(Rug, RugTile());
		Put(BrickPath, BrickPathTile());
		Put(CobblePath, CobblePathTile());
		Put(SandPath, SandTile());
		Put(StoneStairs, StairsTile(C.Grey1, C.Grey2, C.Grey3, C.Grey4));
		Put(WoodStairs, StairsTile(C.Brown0, C.Brown1, C.Brown2, C.Brown3));
		Put(Ladder, LadderTile());
		Put(BridgeH, BridgeTile(horizontal: true));
		Put(BridgeV, BridgeTile(horizontal: false));
		Put(Hole, HoleTile());
		Put(Grate, GrateTile());
		Put(Trapdoor, TrapdoorTile());

		// fences, walls, hedges, well
		Put(FenceLeft, FenceTile(FenceRails.Right));
		Put(Fence, FenceTile(FenceRails.Both));
		Put(FenceRight, FenceTile(FenceRails.Left));
		Put(FencePost, FenceTile(FenceRails.None));
		Put(FenceV, FenceVTile());
		Put(Gate, GateTile());
		Put(LowWallLeft, LowWallTile(0));
		Put(LowWall, LowWallTile(1));
		Put(LowWallRight, LowWallTile(2));
		Put(HedgeLeft, HedgeTile(0));
		Put(Hedge, HedgeTile(1));
		Put(HedgeRight, HedgeTile(2));
		var well = WellArt();
		Put(Well, well.Cut(0, 0, T, T));
		Put(Well + 1, well.Cut(T, 0, T, T));
		Put(Well + Columns, well.Cut(0, T, T, T));
		Put(Well + Columns + 1, well.Cut(T, T, T, T));
		Put(Stump, StumpTile());
		Put(Log, LogTile());

		// nature
		Put(FlowersRed, FlowersTile(C.Red1, C.Rose, 21));
		Put(FlowersYellow, FlowersTile(C.Gold, C.Yellow, 22));
		Put(FlowersBlue, FlowersTile(C.Blue1, C.Blue2, 23));
		Put(FlowersWhite, FlowersTile(C.Grey4, C.White, 24));
		Put(TallGrass, TallGrassTile(25));
		Put(TallGrass2, TallGrassTile(26));
		Put(Fern, FernTile());
		Put(MushroomRed, MushroomTile(red: true));
		Put(MushroomBrown, MushroomTile(red: false));
		Put(Pebbles, PebblesTile());
		Put(SmallRock, SmallRockTile());
		Put(LilyPad, LilyPadTile());
		Put(Reeds, ReedsArt());
		Put(Haystack, HaystackTile());

		// furniture and props
		Put(Crate, CrateTile());
		Put(Barrel, BarrelTile());
		Put(Sacks, SacksTile());
		Put(Pot, PotTile(broken: false));
		Put(PotBroken, PotTile(broken: true));
		Put(Chest, ChestTile());
		Put(Table, TableTile());
		Put(Chair, ChairTile());
		Put(Bookshelf, BookshelfTile());
		Put(Anvil, AnvilTile());
		Put(Cauldron, CauldronTile());
		Put(Signpost, SignpostTile());
		Put(Bench, BenchTile());
		Put(Woodpile, WoodpileTile());
		Put(Grave, GraveTile());
		Put(Bucket, BucketTile());

		// animations
		for (int f = 0; f < 4; f++)
		{
			Put(Water + f, WaterTile(f));
			Put(Waterfall + f, WaterfallTile(f));
			Put(Lava + f, LavaTile(f));
			Put(WallTorch + f, TorchTile(StoneWallTile(19), f));
			Put(Spout + f, SpoutTile(f));
			Put(Flag + f, FlagTile(f));
			Put(FlowerSway + f, FlowerSwayTile(f));
			Put(Brazier + f, BrazierTile(f));
		}

		// set pieces
		Block(Basin, BasinTile);
		Block(Cliff, CliffTile);
		Block(Stall, StallTile);
		Block(Dock, DockTile);
		Block(Garden, GardenTile);
		Put(Cave, CaveTile());
		Put(CliffStairs, CliffStairsTile());
		Put(Statue, StatueTile());
		return sheet;
	}

	static PixelArt New() => new(T, T);

	static PixelArt Overlay(PixelArt under, PixelArt over)
	{
		under.Draw(over, 0, 0);
		return under;
	}

	// ======================================================================== walls

	/// <summary>Stone blocks in four courses, half-offset, each lit on top; tiles left to right.</summary>
	static PixelArt StoneWallTile(int seed, bool mossy = false, bool cracked = false)
	{
		var a = New();
		var rng = new Random(seed * 31 + 7);
		a.Rect(0, 0, T, T, C.Grey1);
		for (int row = 0; row < 4; row++)
			for (int col = -1; col < 2; col++)
			{
				int x = col * 8 + (row % 2) * 4, y = row * 4;
				var (fill, light) = rng.Next(5) switch
				{
					0 => (C.Grey3, C.Grey4),
					1 => (C.Grey2, C.Grey4),
					_ => (C.Grey2, C.Grey3),
				};
				a.Rect(x, y, 7, 3, fill);
				a.Rect(x, y, 6, 1, light);
				a.Px(x + 6, y + 2, C.Grey1);
				if (rng.Next(3) == 0)
					a.Px(x + 2 + rng.Next(3), y + 1 + rng.Next(2), C.Grey1);
			}
		if (mossy)
		{
			for (int i = 0; i < 26; i++)
			{
				int x = rng.Next(T), y = 9 + rng.Next(7) - (i % 5 == 0 ? rng.Next(8) : 0);
				a.Px(x, y, i % 3 == 0 ? C.Green3 : C.Green2);
				if (i % 2 == 0)
					a.Px(x, y + 1, C.Green1);
			}
		}
		if (cracked)
		{
			a.Line(6, 1, 8, 5, C.Grey0);
			a.Line(8, 5, 7, 9, C.Grey0);
			a.Line(7, 9, 9, 13, C.Grey0);
			a.Px(9, 5, C.Grey3);
		}
		return a;
	}

	/// <summary>The lower course: a stone plinth along the bottom with a dark contact line.</summary>
	static PixelArt Plinth(PixelArt a, bool mossy = false)
	{
		a.Rect(0, 12, T, 4, C.Grey2);
		a.Rect(0, 12, T, 1, C.Grey4);
		a.Rect(0, 13, T, 1, C.Grey3);
		a.Rect(0, 15, T, 1, C.Grey0);
		a.Px(7, 13, C.Grey1);
		a.Px(7, 14, C.Grey1);
		a.Px(15, 13, C.Grey1);
		a.Px(15, 14, C.Grey1);
		if (mossy)
			for (int x = 0; x < T; x += 3)
				a.Px(x + (x / 3) % 2, 14, C.Green2);
		return a;
	}

	static PixelArt Window(PixelArt a, bool lit, bool low = false)
	{
		int top = low ? 3 : 2;
		a.Box(3, top, 10, 9, C.Brown1, C.Brown2, C.Brown0);
		if (lit)
		{
			a.Rect(4, top + 1, 8, 7, C.Gold);
			a.Rect(4, top + 1, 8, 3, C.Yellow);
			a.Px(5, top + 2, C.White);
		}
		else
		{
			a.Rect(4, top + 1, 8, 7, C.Grey0);
			a.Rect(4, top + 1, 8, 2, C.Blue0);
			a.Line(5, top + 5, 8, top + 2, C.Blue1);
			a.Px(10, top + 2, C.Grey3);
		}
		a.Rect(7, top + 1, 2, 7, C.Brown1);
		a.Rect(4, top + 4, 8, 1, C.Brown1);
		a.Rect(2, top + 9, 12, 2, C.Brown2);
		a.Rect(2, top + 9, 12, 1, C.Brown3);
		a.Rect(3, top + 10, 11, 1, C.Brown1);
		return a;
	}

	static PixelArt Door(PixelArt a, bool open, bool stoneFrame)
	{
		if (stoneFrame)
		{
			a.Rect(2, 1, 12, 14, C.Grey3);
			a.Rect(2, 1, 12, 1, C.Grey4);
			a.Rect(13, 1, 1, 14, C.Grey2);
		}
		else
		{
			a.Rect(2, 1, 12, 14, C.Brown1);
			a.Rect(2, 1, 12, 1, C.Brown2);
		}
		if (open)
		{
			a.Rect(4, 3, 8, 12, C.Ink);
			a.Rect(4, 12, 8, 3, C.Brown0);
			a.Rect(4, 3, 2, 12, C.Brown2);
			a.Px(5, 9, C.Gold);
		}
		else
		{
			a.Rect(4, 3, 8, 12, C.Brown1);
			for (int x = 4; x < 12; x += 3)
				a.Rect(x, 3, 2, 12, C.Brown2);
			a.Rect(4, 3, 1, 12, C.Brown3);
			a.Rect(4, 6, 8, 1, C.Brown0);
			a.Rect(4, 11, 8, 1, C.Brown0);
			a.Px(10, 9, C.Gold);
			a.Px(10, 10, C.Brown0);
		}
		// rounded top
		a.Px(4, 3, stoneFrame ? C.Grey3 : C.Brown1);
		a.Px(11, 3, stoneFrame ? C.Grey3 : C.Brown1);
		a.Rect(3, 15, 10, 1, C.Grey1);
		return a;
	}

	enum TimberKind { Plain, Cross, WindowLit, WindowDark }

	/// <summary>Tudor-style plaster between dark beams; every tile has a post on its left so walls repeat.</summary>
	static PixelArt TimberTile(TimberKind kind, bool lower)
	{
		var a = New();
		var rng = new Random(41 + (int)kind + (lower ? 9 : 0));
		a.Rect(0, 0, T, T, C.Sand);
		a.Speckle(rng, 2, 2, 14, 12, 0.08, false, C.Skin, C.Clay);
		void Beam(int x0, int y0, int x1, int y1)
		{
			a.Line(x0, y0, x1, y1, C.Brown1);
			a.Line(x0 + 1, y0, x1 + 1, y1, C.Brown1);
		}
		if (kind == TimberKind.Cross)
		{
			Beam(2, 2, 13, lower ? 11 : 15);
			Beam(13, 2, 2, lower ? 11 : 15);
		}
		if (kind is TimberKind.WindowLit or TimberKind.WindowDark)
		{
			a.Box(4, 3, 9, 8, C.Brown1, C.Brown2, C.Brown0);
			a.Rect(5, 4, 7, 6, kind == TimberKind.WindowLit ? C.Gold : C.Grey0);
			a.Rect(5, 4, 7, 2, kind == TimberKind.WindowLit ? C.Yellow : C.Blue0);
			a.Rect(8, 4, 1, 6, C.Brown1);
			a.Rect(5, 7, 7, 1, C.Brown1);
			a.Rect(3, 11, 11, 1, C.Brown2);
		}
		// posts and beams
		a.Rect(0, 0, 2, T, C.Brown1);
		a.Rect(0, 0, 1, T, C.Brown0);
		a.Rect(0, 0, T, 2, C.Brown1);
		a.Rect(0, 2, T, 1, C.Brown0);
		if (lower)
		{
			a.Rect(0, 11, T, 2, C.Brown1);
			a.Rect(0, 11, T, 1, C.Brown2);
			Plinth(a);
		}
		return a;
	}

	/// <summary>Horizontal boards with nail heads.</summary>
	static PixelArt PlankTile(bool lower)
	{
		var a = New();
		for (int row = 0; row < 4; row++)
		{
			int y = row * 4;
			var fill = row % 2 == 0 ? C.Brown2 : C.Tan;
			a.Rect(0, y, T, 3, fill);
			a.Rect(0, y, T, 1, C.Brown3);
			a.Rect(0, y + 3, T, 1, C.Brown1);
			int joint = row % 2 == 0 ? 10 : 4;
			a.Rect(joint, y, 1, 3, C.Brown1);
			a.Px(joint - 1, y + 1, C.Grey2);
			a.Px(joint + 2, y + 1, C.Grey2);
		}
		if (lower)
			Plinth(a);
		return a;
	}

	static PixelArt ShopSign(PixelArt a)
	{
		a.Rect(2, 2, 12, 1, C.Grey0);
		a.Line(4, 3, 4, 4, C.Grey0);
		a.Line(11, 3, 11, 4, C.Grey0);
		a.Box(2, 5, 12, 8, C.Brown2, C.Brown3, C.Brown0);
		// a little potion on the sign
		a.Rect(7, 7, 2, 1, C.Grey3);
		a.Ellipse(8, 10, 2.4, 2, C.Pink);
		a.Px(7, 9, C.Rose);
		return a;
	}

	static PixelArt Vent(PixelArt a)
	{
		a.Box(4, 4, 8, 8, C.Grey0, C.Grey2, C.Ink);
		for (int y = 6; y < 11; y += 2)
			a.Rect(5, y, 6, 1, C.Grey2);
		return a;
	}

	static PixelArt Banner(PixelArt a)
	{
		a.Rect(3, 1, 10, 1, C.Brown1);
		a.Rect(4, 2, 8, 11, C.Red0);
		a.Rect(5, 2, 6, 11, C.Red1);
		a.Px(4, 13, C.Red0);
		a.Px(11, 13, C.Red0);
		a.Rect(5, 13, 2, 1, C.Red1);
		a.Rect(9, 13, 2, 1, C.Red1);
		a.Ellipse(8, 7, 2, 2, C.Gold);
		a.Px(8, 7, C.Yellow);
		return a;
	}

	static PixelArt CellarGrate(PixelArt a)
	{
		a.Box(3, 8, 10, 6, C.Ink, C.Grey1, C.Ink);
		for (int x = 4; x < 12; x += 2)
			a.Rect(x, 9, 1, 4, C.Grey2);
		return a;
	}

	static PixelArt DoorSteps(PixelArt a)
	{
		a.Rect(1, 10, 14, 3, C.Grey3);
		a.Rect(1, 10, 14, 1, C.Grey4);
		a.Rect(0, 13, T, 3, C.Grey2);
		a.Rect(0, 13, T, 1, C.Grey4);
		a.Rect(0, 15, T, 1, C.Grey0);
		return a;
	}

	// ======================================================================== roofs

	/// <summary>Shade ramp for a roof: outline, shadow, base, light.</summary>
	readonly record struct Ramp(Rgba Dark, Rgba Shadow, Rgba Base, Rgba Light, bool Straw = false);

	static readonly Ramp RedRoof = new(C.Brown0, C.Red0, C.Red1, C.Rose);
	static readonly Ramp SlateRoof = new(C.Ink, C.Grey0, C.Grey1, C.Grey2);
	static readonly Ramp ThatchRoof = new(C.Brown1, C.Brown2, C.Brown3, C.Sand, Straw: true);
	static readonly Ramp MossRoof = new(C.Green0, C.Green1, C.Green2, C.Green3);

	/// <summary>One piece of a 3 x 3 roof block: column 0 / 1 / 2 is the left gable, middle, right gable; row 0 / 1 / 2 is the ridge, slope, eave.</summary>
	static PixelArt RoofTile(Ramp r, int col, int row)
	{
		var a = New();
		var rng = new Random(57 + col * 3 + row);
		a.Rect(0, 0, T, T, r.Shadow);
		if (r.Straw)
		{
			// thatch: layered bands of straw, strands drawn top to bottom
			for (int band = 0; band < 4; band++)
			{
				int y = band * 4;
				a.Rect(0, y, T, 4, r.Base);
				for (int x = 0; x < T; x++)
				{
					if (rng.Next(3) == 0)
						a.Line(x, y, x, y + 2, r.Light);
					else if (rng.Next(4) == 0)
						a.Line(x, y + 1, x, y + 3, r.Shadow);
				}
				a.Rect(0, y + 3, T, 1, r.Shadow);
			}
		}
		else
		{
			// shingles in half-offset courses, each with a lit top-left and a shadowed lower edge
			for (int course = 0; course < 4; course++)
				for (int c = -1; c < 3; c++)
				{
					int x = c * 6 + (course % 2) * 3, y = course * 4;
					var fill = rng.Next(4) == 0 ? r.Light : r.Base;
					a.Rect(x, y, 5, 3, fill);
					a.Rect(x, y, 3, 1, r.Light);
					a.Rect(x, y + 3, 6, 1, r.Shadow);
					a.Px(x + 5, y + 1, r.Shadow);
				}
		}
		if (row == 0)
		{
			// ridge cap
			a.Rect(0, 0, T, 4, r.Shadow);
			a.Rect(0, 0, T, 1, r.Light);
			a.Rect(0, 1, T, 2, r.Base);
			a.Rect(0, 3, T, 1, r.Dark);
			for (int x = 3; x < T; x += 6)
				a.Px(x, 1, r.Dark);
		}
		if (row == 2)
		{
			// eave: the roof's edge and a wooden fascia board casting a shadow
			a.Rect(0, 11, T, 1, r.Dark);
			a.Rect(0, 12, T, 3, C.Brown1);
			a.Rect(0, 12, T, 1, C.Brown2);
			a.Rect(0, 15, T, 1, C.Ink);
		}
		if (col == 0)
		{
			a.Rect(0, 0, 2, T, C.Brown1);
			a.Rect(0, 0, 1, T, C.Brown0);
			a.Rect(1, 0, 1, T, C.Brown2);
		}
		if (col == 2)
		{
			a.Rect(14, 0, 2, T, C.Brown1);
			a.Rect(15, 0, 1, T, C.Brown0);
		}
		return a;
	}

	static PixelArt Chimney(PixelArt a, bool onRidge)
	{
		int top = onRidge ? 0 : 2;
		a.Rect(5, top + 2, 6, 14 - top, C.Rust);
		a.Rect(5, top + 2, 1, 14 - top, C.Tan);
		a.Rect(10, top + 2, 1, 14 - top, C.Brown1);
		for (int y = top + 5; y < 15; y += 3)
			a.Rect(5, y, 6, 1, C.Brown1);
		a.Box(4, top, 8, 3, C.Grey2, C.Grey4, C.Grey0);
		a.Rect(6, top, 4, 1, C.Ink);
		a.Rect(5, 15, 6, 1, C.Ink);
		return a;
	}

	static PixelArt Dormer(PixelArt a, Ramp r)
	{
		// a little gabled window poking out of the slope
		for (int y = 0; y < 5; y++)
			a.Rect(8 - y - 1, 2 + y, 2 * y + 2, 1, y == 0 ? r.Light : r.Base);
		a.Line(7 - 5, 7, 7, 2, r.Dark);
		a.Line(8, 2, 13, 7, r.Dark);
		a.Box(4, 7, 8, 7, C.Brown2, C.Brown3, C.Brown0);
		a.Rect(5, 8, 6, 5, C.Gold);
		a.Rect(5, 8, 6, 2, C.Yellow);
		a.Rect(7, 8, 2, 5, C.Brown1);
		a.Rect(4, 14, 8, 1, C.Ink);
		return a;
	}

	// ======================================================================== floors and paths

	static PixelArt WoodFloorTile(Rgba fill, Rgba seam, Rgba light, Rgba dark)
	{
		var a = New();
		for (int row = 0; row < 4; row++)
		{
			int y = row * 4;
			a.Rect(0, y, T, 3, fill);
			a.Rect(0, y, T, 1, light);
			a.Rect(0, y + 3, T, 1, seam);
			int joint = (row * 7 + 3) % T;
			a.Rect(joint, y, 1, 3, seam);
			a.Px((joint + 6) % T, y + 1, seam);
			a.Px((joint + 11) % T, y + 2, dark);
		}
		return a;
	}

	static PixelArt StoneFloorTile()
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Grey1);
		a.Box(0, 0, 8, 8, C.Grey3, C.Grey4, C.Grey2);
		a.Box(8, 0, 8, 8, C.Grey2, C.Grey3, C.Grey1);
		a.Box(0, 8, 8, 8, C.Grey2, C.Grey3, C.Grey1);
		a.Box(8, 8, 8, 8, C.Grey3, C.Grey4, C.Grey2);
		a.Px(3, 4, C.Grey2);
		a.Px(12, 11, C.Grey2);
		return a;
	}

	static PixelArt CheckerTile()
	{
		var a = New();
		for (int y = 0; y < 2; y++)
			for (int x = 0; x < 2; x++)
				if ((x + y) % 2 == 0)
					a.Box(x * 8, y * 8, 8, 8, C.Grey4, C.White, C.Grey3);
				else
					a.Box(x * 8, y * 8, 8, 8, C.Grey1, C.Grey2, C.Grey0);
		return a;
	}

	static PixelArt RugTile()
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Red0);
		a.Rect(1, 1, 14, 14, C.Gold);
		a.Rect(2, 2, 12, 12, C.Red0);
		for (int i = 0; i < 5; i++)
		{
			a.Rect(8 - i, 3 + i, 2 * i, 1, C.Red1);
			a.Rect(8 - i, 12 - i, 2 * i, 1, C.Red1);
		}
		a.Rect(7, 7, 2, 2, C.Gold);
		return a;
	}

	static PixelArt BrickPathTile()
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Brown1);
		for (int row = 0; row < 4; row++)
			for (int col = -1; col < 2; col++)
			{
				int x = col * 8 + (row % 2) * 4, y = row * 4;
				a.Rect(x, y, 7, 3, (row + col) % 3 == 0 ? C.Tan : C.Rust);
				a.Rect(x, y, 6, 1, C.Clay);
			}
		return a;
	}

	static PixelArt CobblePathTile()
	{
		var a = New();
		var rng = new Random(61);
		a.Rect(0, 0, T, T, C.Brown1);
		foreach (var (x, y, w, h) in new[] { (1, 1, 6, 5), (8, 0, 7, 5), (0, 7, 5, 4), (6, 6, 6, 5), (12, 6, 4, 5), (2, 12, 6, 4), (9, 12, 6, 4) })
		{
			var tone = rng.Next(2) == 0 ? C.Grey2 : C.Grey3;
			a.Ellipse(x + w / 2.0, y + h / 2.0, w / 2.0, h / 2.0, tone);
			a.Px(x + 1, y + 1, C.Grey4);
		}
		return a;
	}

	static PixelArt SandTile()
	{
		var a = New();
		var rng = new Random(62);
		a.Rect(0, 0, T, T, C.Sand);
		a.Speckle(rng, 0, 0, T, T, 0.12, true, C.Skin, C.Brown3);
		a.Px(4, 9, C.Clay);
		a.Px(11, 3, C.Clay);
		return a;
	}

	static PixelArt StairsTile(Rgba outline, Rgba shadow, Rgba fill, Rgba light)
	{
		var a = New();
		for (int i = 0; i < 4; i++)
		{
			int y = i * 4;
			a.Rect(0, y, T, 4, fill);
			a.Rect(0, y, T, 1, light);
			a.Rect(0, y + 3, T, 1, shadow);
		}
		a.Rect(0, 0, 1, T, outline);
		a.Rect(15, 0, 1, T, outline);
		return a;
	}

	static PixelArt LadderTile()
	{
		var a = New();
		a.Rect(3, 0, 2, T, C.Brown1);
		a.Rect(11, 0, 2, T, C.Brown1);
		a.Rect(3, 0, 1, T, C.Brown2);
		a.Rect(11, 0, 1, T, C.Brown2);
		for (int y = 2; y < T; y += 4)
		{
			a.Rect(5, y, 6, 2, C.Brown2);
			a.Rect(5, y, 6, 1, C.Brown3);
		}
		return a;
	}

	static PixelArt BridgeTile(bool horizontal)
	{
		var a = New();
		for (int i = 0; i < T; i += 4)
		{
			if (horizontal)
			{
				a.Rect(i, 2, 3, 12, C.Brown2);
				a.Rect(i, 2, 1, 12, C.Brown3);
				a.Px(i + 1, 4, C.Brown0);
				a.Px(i + 1, 11, C.Brown0);
			}
			else
			{
				a.Rect(2, i, 12, 3, C.Brown2);
				a.Rect(2, i, 12, 1, C.Brown3);
				a.Px(4, i + 1, C.Brown0);
				a.Px(11, i + 1, C.Brown0);
			}
		}
		// rope rails
		if (horizontal)
		{
			a.Rect(0, 1, T, 1, C.Brown1);
			a.Rect(0, 14, T, 1, C.Brown1);
		}
		else
		{
			a.Rect(1, 0, 1, T, C.Brown1);
			a.Rect(14, 0, 1, T, C.Brown1);
		}
		return a;
	}

	static PixelArt HoleTile()
	{
		var a = New();
		a.Ellipse(8, 8.5, 7, 6.5, C.Brown0);
		a.Ellipse(8, 9, 6, 5.5, C.Ink);
		a.Rect(3, 4, 10, 1, C.Brown1);
		a.Px(5, 3, C.Brown2);
		return a;
	}

	static PixelArt GrateTile()
	{
		var a = New();
		a.Box(1, 1, 14, 14, C.Ink, C.Grey2, C.Grey0);
		for (int x = 3; x < 14; x += 3)
			a.Rect(x, 2, 1, 12, C.Grey2);
		for (int y = 4; y < 14; y += 5)
			a.Rect(2, y, 12, 1, C.Grey1);
		return a;
	}

	static PixelArt TrapdoorTile()
	{
		var a = WoodFloorTile(C.Brown2, C.Brown1, C.Brown3, C.Brown0);
		a.Box(2, 2, 12, 12, C.Brown1, C.Brown2, C.Brown0);
		a.Rect(2, 5, 12, 1, C.Grey1);
		a.Rect(2, 10, 12, 1, C.Grey1);
		a.Ellipse(8, 8, 1.6, 1.6, C.Grey3);
		return a;
	}

	// ======================================================================== fences, walls, hedges

	enum FenceRails { None, Left, Right, Both }

	/// <summary>A post with rails running off to the left, the right, both sides or neither (ends and single posts).</summary>
	static PixelArt FenceTile(FenceRails rails)
	{
		var a = New();
		int rx0 = rails is FenceRails.Right ? 8 : 0, rx1 = rails is FenceRails.Left ? 8 : T;
		if (rails != FenceRails.None)
			foreach (int y in new[] { 6, 11 })
			{
				a.Rect(rx0, y, rx1 - rx0, 2, C.Brown2);
				a.Rect(rx0, y, rx1 - rx0, 1, C.Brown3);
				a.Rect(rx0, y + 2, rx1 - rx0, 1, C.Brown0);
			}
		void Post(int x)
		{
			a.Rect(x, 3, 4, 13, C.Brown2);
			a.Rect(x, 3, 1, 13, C.Brown3);
			a.Rect(x + 3, 3, 1, 13, C.Brown1);
			a.Rect(x, 2, 4, 1, C.Brown0);
			a.Px(x + 1, 2, C.Brown3);
			a.Rect(x, 15, 4, 1, C.Brown0);
		}
		Post(6);
		return a;
	}

	static PixelArt FenceVTile()
	{
		var a = New();
		a.Rect(6, 0, 2, T, C.Brown2);
		a.Rect(9, 0, 2, T, C.Brown2);
		a.Rect(6, 0, 1, T, C.Brown3);
		a.Rect(9, 0, 1, T, C.Brown3);
		a.Box(5, 4, 7, 8, C.Brown2, C.Brown3, C.Brown0);
		return a;
	}

	static PixelArt GateTile()
	{
		var a = New();
		a.Box(0, 2, 3, 14, C.Brown2, C.Brown3, C.Brown0);
		a.Box(13, 2, 3, 14, C.Brown2, C.Brown3, C.Brown0);
		for (int x = 4; x < 13; x += 3)
			a.Box(x, 5, 2, 10, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(3, 6, 10, 1, C.Brown1);
		a.Rect(3, 12, 10, 1, C.Brown1);
		a.Line(4, 12, 11, 6, C.Brown0);
		a.Px(12, 9, C.Gold);
		return a;
	}

	/// <summary>A knee-high stone wall: 0 left end, 1 middle, 2 right end.</summary>
	static PixelArt LowWallTile(int part)
	{
		var a = New();
		int x0 = part == 0 ? 2 : 0, x1 = part == 2 ? 14 : T;
		a.Rect(x0, 8, x1 - x0, 7, C.Grey2);
		for (int col = -1; col < 3; col++)
		{
			int x = col * 6 + 2;
			a.Rect(Math.Max(x0, x), 11, Math.Min(x + 5, x1) - Math.Max(x0, x), 1, C.Grey1);
			a.Px(Math.Clamp(x + 3, x0, x1 - 1), 13, C.Grey1);
		}
		a.Rect(x0, 5, x1 - x0, 3, C.Grey3);
		a.Rect(x0, 5, x1 - x0, 1, C.Grey4);
		a.Rect(x0, 15, x1 - x0, 1, C.Grey0);
		if (part == 0)
			a.Rect(2, 5, 1, 10, C.Grey4);
		if (part == 2)
			a.Rect(13, 5, 1, 10, C.Grey1);
		return a;
	}

	static PixelArt HedgeTile(int part)
	{
		var a = New();
		var rng = new Random(71 + part);
		int x0 = part == 0 ? 1 : 0, x1 = part == 2 ? 15 : T;
		a.Rect(x0, 3, x1 - x0, 12, C.Green1);
		if (part == 0)
			a.Ellipse(5, 9, 4.5, 6, C.Green1);
		if (part == 2)
			a.Ellipse(11, 9, 4.5, 6, C.Green1);
		for (int i = 0; i < 30; i++)
		{
			int x = x0 + rng.Next(x1 - x0), y = 3 + rng.Next(10);
			if (a.Get(x, y).A == 0)
				continue;
			a.Px(x, y, y < 7 ? C.Green3 : C.Green2);
			a.Px(x + 1, y, C.Green2);
		}
		a.Rect(x0, 3, x1 - x0, 1, C.Green3);
		a.Rect(x0, 14, x1 - x0, 1, C.Green0);
		if (part != 1)
			a.Outline(C.Green0);
		return a;
	}

	/// <summary>A 2 x 2 well: a little shingled roof on posts over a stone ring.</summary>
	static PixelArt WellArt()
	{
		var a = new PixelArt(2 * T, 2 * T);
		// stone ring
		a.Ellipse(16, 24, 12, 7, C.Grey2);
		a.Ellipse(16, 23, 12, 6, C.Grey3);
		a.Ellipse(16, 22.5, 8.5, 3.6, C.Grey1);
		a.Ellipse(16, 23, 7.5, 3, C.Blue0);
		a.Px(13, 22, C.Blue2);
		for (int x = 6; x < 27; x += 5)
			a.Px(x, 27, C.Grey1);
		a.Rect(5, 29, 22, 1, C.Grey1);
		// posts, crank and roof
		a.Rect(6, 8, 2, 16, C.Brown1);
		a.Rect(24, 8, 2, 16, C.Brown1);
		a.Rect(6, 8, 1, 16, C.Brown2);
		a.Rect(24, 8, 1, 16, C.Brown2);
		a.Rect(8, 13, 16, 2, C.Brown2);
		a.Line(16, 15, 16, 21, C.Grey0);
		a.Rect(14, 20, 4, 3, C.Brown2);
		for (int y = 0; y < 9; y++)
		{
			int half = 6 + y * 11 / 9;
			a.Rect(16 - half, 1 + y, half * 2, 1, y % 3 == 0 ? C.Rose : y % 3 == 1 ? C.Red1 : C.Red0);
		}
		a.Rect(3, 10, 26, 1, C.Brown1);
		a.Outline();
		return a;
	}

	static PixelArt StumpTile()
	{
		var a = New();
		a.Rect(3, 7, 10, 7, C.Brown1);
		a.Rect(3, 7, 3, 7, C.Brown2);
		a.Ellipse(8, 7, 5, 2.5, C.Brown3);
		a.Ellipse(8, 7, 3, 1.4, C.Sand);
		a.Px(8, 7, C.Brown2);
		a.Px(2, 13, C.Brown1);
		a.Px(13, 13, C.Brown1);
		a.Outline();
		return a;
	}

	static PixelArt LogTile()
	{
		var a = New();
		a.Rect(1, 6, 12, 7, C.Brown1);
		a.Rect(1, 6, 12, 2, C.Brown2);
		a.Rect(3, 9, 4, 1, C.Brown0);
		a.Ellipse(13, 9.5, 2.5, 3.5, C.Brown3);
		a.Ellipse(13, 9.5, 1.3, 2, C.Sand);
		a.Px(6, 5, C.Green3);
		a.Px(7, 5, C.Green2);
		a.Outline();
		return a;
	}

	// ======================================================================== nature

	static PixelArt FlowersTile(Rgba petal, Rgba light, int seed)
	{
		var a = New();
		var rng = new Random(seed);
		var spots = new[] { (4, 5), (11, 3), (8, 10), (3, 12), (13, 11) };
		foreach (var (x, y) in spots)
		{
			int dx = rng.Next(3) - 1, dy = rng.Next(3) - 1;
			int fx = x + dx, fy = y + dy;
			a.Px(fx, fy + 2, C.Green1);
			a.Px(fx, fy + 3, C.Green1);
			a.Px(fx - 1, fy + 3, C.Green2);
			a.Px(fx - 1, fy, petal);
			a.Px(fx + 1, fy, petal);
			a.Px(fx, fy - 1, light);
			a.Px(fx, fy + 1, petal);
			a.Px(fx, fy, C.Yellow == petal ? C.Orange : C.Yellow);
		}
		return a;
	}

	static PixelArt TallGrassTile(int seed)
	{
		var a = New();
		var rng = new Random(seed);
		for (int i = 0; i < 11; i++)
		{
			int x = 1 + rng.Next(14), h = 5 + rng.Next(8), lean = rng.Next(3) - 1;
			a.Line(x, 15, x + lean, 15 - h, i % 3 == 0 ? C.Green3 : i % 3 == 1 ? C.Green2 : C.Green1);
		}
		a.Px(7, 3, C.Green3);
		return a;
	}

	static PixelArt FernTile()
	{
		var a = New();
		foreach (var (dx, dy) in new[] { (-6, -6), (6, -6), (-7, 0), (7, 0), (0, -8) })
		{
			a.Line(8, 14, 8 + dx, 14 + dy - 2, C.Green2);
			for (int t = 1; t < 5; t++)
			{
				int x = 8 + dx * t / 5, y = 14 + (dy - 2) * t / 5;
				a.Px(x - 1, y, C.Green3);
				a.Px(x + 1, y + 1, C.Green1);
			}
		}
		return a;
	}

	static PixelArt MushroomTile(bool red)
	{
		var a = New();
		void One(int x, int y, double r)
		{
			a.Rect(x - 1, y, 2, (int)(r * 1.6), C.Sand);
			a.Ellipse(x, y, r * 1.4, r, red ? C.Red1 : C.Brown2);
			a.Ellipse(x - 0.5, y - 0.5, r * 0.8, r * 0.5, red ? C.Rose : C.Brown3);
			if (red)
			{
				a.Px(x - 1, y - 1, C.White);
				a.Px(x + 2, y, C.White);
			}
		}
		One(6, 8, 3.5);
		One(11, 11, 2.2);
		a.Outline();
		return a;
	}

	static PixelArt PebblesTile()
	{
		var a = New();
		foreach (var (x, y, r) in new[] { (4.0, 5.0, 1.8), (10.0, 4.0, 1.4), (7.0, 11.0, 2.2), (12.5, 10.0, 1.5), (3.0, 12.0, 1.2) })
		{
			a.Ellipse(x, y, r * 1.3, r, C.Grey2);
			a.Px((int)(x - r / 2), (int)(y - r / 2), C.Grey4);
		}
		return a;
	}

	static PixelArt SmallRockTile()
	{
		var a = New();
		a.Ellipse(8, 10, 6, 4.5, C.Grey2);
		a.Ellipse(7, 9, 4.5, 3, C.Grey3);
		a.Rect(5, 7, 3, 1, C.Grey4);
		a.Px(11, 12, C.Grey1);
		a.Px(4, 13, C.Green2);
		a.Px(12, 13, C.Green3);
		a.Outline();
		return a;
	}

	static PixelArt LilyPadTile()
	{
		var a = New();
		a.Ellipse(7, 9, 5.5, 4, C.Green2);
		a.Ellipse(6.5, 8.5, 3.5, 2.2, C.Green3);
		a.Line(7, 9, 11, 7, C.Green1);
		a.Erase(9, 6, 3, 2);
		a.Ellipse(12, 11, 3, 2.2, C.Green2);
		a.Px(12, 10, C.Green3);
		// a pink flower
		a.Px(5, 6, C.Rose);
		a.Px(4, 7, C.Pink);
		a.Px(6, 7, C.Pink);
		a.Px(5, 7, C.Yellow);
		a.Outline(C.Green0);
		return a;
	}

	static PixelArt ReedsArt()
	{
		var a = New();
		foreach (var (x, h, top) in new[] { (3, 10, true), (6, 13, true), (9, 9, false), (12, 12, true), (14, 8, false) })
		{
			a.Line(x, 15, x, 15 - h, C.Green2);
			a.Px(x - 1, 15 - h / 2, C.Green3);
			if (top)
			{
				a.Rect(x, 15 - h - 1, 1, 3, C.Brown1);
				a.Px(x, 15 - h - 1, C.Brown2);
			}
		}
		a.Line(1, 15, 4, 11, C.Green3);
		return a;
	}

	static PixelArt HaystackTile()
	{
		var a = New();
		var rng = new Random(81);
		a.Ellipse(8, 10, 7, 5.5, C.Gold);
		a.Ellipse(8, 8, 5.5, 4.5, C.Yellow);
		for (int i = 0; i < 18; i++)
		{
			int x = 2 + rng.Next(12), y = 5 + rng.Next(9);
			if (a.Get(x, y).A > 0)
				a.Px(x, y, rng.Next(2) == 0 ? C.Brown3 : C.Tan);
		}
		a.Outline(C.Brown1);
		return a;
	}

	// ======================================================================== furniture and props

	static PixelArt CrateTile()
	{
		var a = New();
		a.Box(1, 2, 14, 13, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(1, 2, 14, 2, C.Brown3);
		a.Line(3, 5, 12, 13, C.Brown1);
		a.Line(12, 5, 3, 13, C.Brown1);
		a.Rect(2, 4, 12, 1, C.Brown1);
		a.Outline(C.Brown0);
		return a;
	}

	static PixelArt BarrelTile()
	{
		var a = New();
		a.Rect(3, 2, 10, 13, C.Brown1);
		a.Rect(4, 2, 4, 13, C.Brown2);
		a.Rect(5, 2, 1, 13, C.Brown3);
		a.Rect(3, 4, 10, 1, C.Grey1);
		a.Rect(3, 12, 10, 1, C.Grey1);
		a.Rect(4, 4, 3, 1, C.Grey3);
		a.Ellipse(8, 2.5, 5, 1.5, C.Brown3);
		a.Outline();
		return a;
	}

	static PixelArt SacksTile()
	{
		var a = New();
		a.Ellipse(5, 10, 4, 5, C.Sand);
		a.Ellipse(4, 9, 2.5, 3, C.White);
		a.Ellipse(11, 11, 4, 4.5, C.Skin);
		a.Ellipse(10, 10, 2.5, 2.5, C.Sand);
		a.Rect(4, 4, 2, 2, C.Brown2);
		a.Rect(10, 6, 2, 2, C.Brown2);
		a.Outline(C.Brown1);
		return a;
	}

	static PixelArt PotTile(bool broken)
	{
		var a = New();
		a.Ellipse(8, 10, 5.5, 5, C.Tan);
		a.Ellipse(7, 9, 3.5, 3, C.Clay);
		a.Rect(5, 3, 6, 3, C.Tan);
		a.Rect(5, 3, 6, 1, C.Clay);
		a.Rect(6, 3, 4, 1, C.Brown0);
		a.Rect(3, 10, 10, 1, C.Rust);
		if (broken)
		{
			a.Erase(9, 2, 4, 6);
			a.Line(9, 4, 12, 7, C.Brown0);
			a.Px(13, 14, C.Tan);
			a.Px(2, 14, C.Clay);
		}
		a.Outline(C.Brown0);
		return a;
	}

	static PixelArt ChestTile()
	{
		var a = New();
		a.Box(1, 7, 14, 8, C.Brown1, C.Brown2, C.Brown0);
		a.Box(1, 3, 14, 5, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(1, 7, 14, 1, C.Gold);
		a.Rect(3, 3, 1, 12, C.Gold);
		a.Rect(12, 3, 1, 12, C.Gold);
		a.Box(7, 6, 2, 4, C.Gold, C.Yellow, C.Orange);
		a.Px(7, 8, C.Brown0);
		a.Outline();
		return a;
	}

	static PixelArt TableTile()
	{
		var a = New();
		a.Box(1, 4, 14, 6, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(2, 10, 2, 5, C.Brown1);
		a.Rect(12, 10, 2, 5, C.Brown1);
		// a mug and a plate
		a.Rect(4, 3, 3, 3, C.Grey3);
		a.Rect(4, 3, 3, 1, C.Grey4);
		a.Ellipse(11, 6, 2.5, 1.2, C.Grey4);
		a.Px(11, 6, C.Red1);
		a.Outline();
		return a;
	}

	static PixelArt ChairTile()
	{
		var a = New();
		a.Box(4, 2, 8, 7, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(6, 3, 4, 4, C.Brown1);
		a.Box(3, 9, 10, 3, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(4, 12, 2, 3, C.Brown1);
		a.Rect(10, 12, 2, 3, C.Brown1);
		a.Outline();
		return a;
	}

	static PixelArt BookshelfTile()
	{
		var a = New();
		a.Box(1, 0, 14, 16, C.Brown1, C.Brown2, C.Brown0);
		var rng = new Random(91);
		var spines = new[] { C.Red1, C.Blue1, C.Green2, C.Gold, C.Purple, C.Grey3, C.Rust };
		for (int shelf = 0; shelf < 3; shelf++)
		{
			int y = 1 + shelf * 5;
			a.Rect(2, y + 4, 12, 1, C.Brown2);
			for (int x = 2; x < 14;)
			{
				int w = 1 + rng.Next(2), h = 2 + rng.Next(2);
				var c = spines[rng.Next(spines.Length)];
				a.Rect(x, y + 4 - h, w, h, c);
				a.Px(x, y + 4 - h, C.White);
				x += w + (rng.Next(4) == 0 ? 1 : 0);
			}
		}
		a.Outline();
		return a;
	}

	static PixelArt AnvilTile()
	{
		var a = New();
		a.Rect(2, 5, 12, 3, C.Grey2);
		a.Rect(2, 5, 12, 1, C.Grey4);
		a.Rect(0, 6, 3, 1, C.Grey2);
		a.Rect(5, 8, 6, 3, C.Grey1);
		a.Rect(3, 11, 10, 3, C.Grey1);
		a.Rect(3, 11, 10, 1, C.Grey2);
		a.Outline();
		return a;
	}

	static PixelArt CauldronTile()
	{
		var a = New();
		a.Ellipse(8, 9.5, 6.5, 5, C.Grey0);
		a.Ellipse(6, 8, 3, 2.5, C.Grey1);
		a.Ellipse(8, 6, 5.5, 1.6, C.Green3);
		a.Px(6, 5, C.Yellow);
		a.Px(10, 6, C.White);
		a.Rect(3, 14, 2, 2, C.Grey0);
		a.Rect(11, 14, 2, 2, C.Grey0);
		a.Outline();
		return a;
	}

	static PixelArt SignpostTile()
	{
		var a = New();
		a.Rect(7, 4, 2, 12, C.Brown1);
		a.Rect(7, 4, 1, 12, C.Brown2);
		// two arrows
		a.Box(2, 3, 11, 4, C.Brown2, C.Brown3, C.Brown1);
		a.Px(13, 4, C.Brown2);
		a.Px(13, 5, C.Brown2);
		a.Px(14, 4, C.Brown1);
		a.Box(3, 8, 11, 4, C.Brown2, C.Brown3, C.Brown1);
		a.Px(2, 9, C.Brown2);
		a.Px(2, 10, C.Brown2);
		a.Px(1, 9, C.Brown1);
		a.Rect(4, 5, 6, 1, C.Brown0);
		a.Rect(6, 10, 6, 1, C.Brown0);
		a.Outline();
		return a;
	}

	static PixelArt BenchTile()
	{
		var a = New();
		a.Box(0, 4, T, 3, C.Brown2, C.Brown3, C.Brown1);
		a.Box(0, 8, T, 3, C.Brown2, C.Brown3, C.Brown1);
		a.Rect(2, 11, 2, 4, C.Brown1);
		a.Rect(12, 11, 2, 4, C.Brown1);
		a.Rect(2, 7, 2, 1, C.Brown0);
		a.Rect(12, 7, 2, 1, C.Brown0);
		return a;
	}

	static PixelArt WoodpileTile()
	{
		var a = New();
		foreach (var (x, y) in new[] { (4, 12), (9, 12), (14, 12), (6.5, 8), (11.5, 8), (9, 4) })
		{
			a.Ellipse(x - 0.5, y, 2.6, 2.6, C.Brown1);
			a.Ellipse(x - 0.5, y, 1.6, 1.6, C.Brown3);
			a.Px((int)x - 1, (int)y - 1, C.Sand);
		}
		a.Outline();
		return a;
	}

	static PixelArt GraveTile()
	{
		var a = New();
		a.Rect(4, 4, 8, 10, C.Grey2);
		a.Ellipse(8, 4.5, 4, 3, C.Grey2);
		a.Rect(4, 4, 2, 10, C.Grey3);
		a.Rect(7, 5, 2, 6, C.Grey1);
		a.Rect(6, 6, 4, 2, C.Grey1);
		a.Rect(2, 14, 12, 1, C.Brown1);
		a.Px(3, 13, C.Green3);
		a.Px(12, 13, C.Green2);
		a.Outline();
		return a;
	}

	static PixelArt BucketTile()
	{
		var a = New();
		a.Rect(4, 7, 8, 7, C.Brown2);
		a.Rect(4, 7, 2, 7, C.Brown3);
		a.Rect(4, 9, 8, 1, C.Grey1);
		a.Rect(4, 12, 8, 1, C.Grey1);
		a.Ellipse(8, 7, 4, 1.4, C.Blue1);
		a.Line(4, 6, 8, 2, C.Grey1);
		a.Line(8, 2, 11, 6, C.Grey1);
		a.Outline();
		return a;
	}

	// ======================================================================== animations

	/// <summary>Seamless water: two layers of wave strokes drifting in different directions, plus a twinkle.</summary>
	static PixelArt WaterTile(int frame)
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Blue1);
		void Stroke(int x, int y, int n, Rgba c)
		{
			for (int i = 0; i < n; i++)
				a.Px(((x + i) % T + T) % T, ((0 < i && i < n - 1 ? y : y + 1) % T + T) % T, c);
		}
		int s = frame * 4;
		Stroke(1 - s, 2, 6, C.Blue2);
		Stroke(9 - s, 10, 5, C.Blue2);
		Stroke(10 + s, 5 + s, 4, C.Blue0);
		Stroke(2 + s, 13 + s, 4, C.Blue0);
		if (frame == 1)
			a.Px(12, 1, C.White);
		if (frame == 3)
			a.Px(5, 7, C.White);
		return a;
	}

	static PixelArt WaterfallTile(int frame)
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Blue1);
		for (int x = 0; x < T; x++)
		{
			int phase = (x * 5 + frame * 4) % T;
			for (int y = 0; y < T; y++)
			{
				int k = (y + phase) % 8;
				if (k == 0)
					a.Px(x, y, C.Blue2);
				else if (k == 1 && x % 3 == 0)
					a.Px(x, y, C.White);
				else if (k == 5)
					a.Px(x, y, C.Blue0);
			}
		}
		a.Rect(0, 0, 1, T, C.Blue0);
		a.Rect(15, 0, 1, T, C.Blue0);
		return a;
	}

	static PixelArt LavaTile(int frame)
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Red0);
		for (int y = 0; y < T; y++)
			for (int x = 0; x < T; x++)
			{
				double v = Math.Sin((x + frame * 4) * Math.PI / 8) + Math.Sin((y + x / 2.0 - frame * 4) * Math.PI / 8);
				if (v > 1.1)
					a.Px(x, y, C.Yellow);
				else if (v > 0.4)
					a.Px(x, y, C.Orange);
				else if (v > -0.6)
					a.Px(x, y, C.Red1);
			}
		// a bubble popping
		int bx = 4 + frame * 2, by = 11 - frame;
		if (frame < 3)
			a.Ellipse(bx, by, 1.5, 1.5, C.Yellow);
		return a;
	}

	static PixelArt TorchTile(PixelArt a, int frame)
	{
		a.Rect(7, 8, 2, 6, C.Brown1);
		a.Rect(7, 8, 1, 6, C.Brown2);
		a.Rect(6, 7, 4, 2, C.Grey0);
		a.Rect(6, 13, 4, 1, C.Grey0);
		int h = frame % 2 == 0 ? 5 : 4;
		double sway = frame switch { 1 => -1, 3 => 1, _ => 0 };
		a.Ellipse(8 + sway * 0.5, 7 - h / 2.0, 2.4, h / 2.0 + 0.5, C.Red1);
		a.Ellipse(8 + sway * 0.5, 7 - h / 2.0 + 0.5, 1.6, h / 2.0 - 0.2, C.Orange);
		a.Ellipse(8 + sway, 6, 0.9, 1.2, C.Yellow);
		if (frame == 2)
			a.Px(9, 1, C.Gold);
		return a;
	}

	/// <summary>A stone fountain spout in the water, spraying in a four-frame loop.</summary>
	static PixelArt SpoutTile(int frame)
	{
		var a = WaterTile(frame);
		a.Ellipse(8, 12, 4, 2.5, C.Grey2);
		a.Rect(6, 6, 4, 6, C.Grey3);
		a.Rect(6, 6, 1, 6, C.Grey4);
		a.Ellipse(8, 6, 3, 1.5, C.Grey4);
		// the jet and its falling drops
		int h = 4 + frame % 2;
		a.Rect(7, 5 - h, 2, h, C.Blue2);
		a.Px(7, 5 - h, C.White);
		foreach (var (dx, dy) in new[] { (-3, 1), (3, 2), (-4, 4), (4, 4) })
		{
			int y = 1 + dy + frame % 2 * 2;
			a.Px(8 + dx, y, C.Blue2);
			if (frame % 2 == 0)
				a.Px(8 + dx, y + 1, C.White);
		}
		a.Ellipse(8, 12.5, 4.5, 1.2, C.White);
		a.Ellipse(8, 12.5, 3.5, 0.8, C.Blue2);
		return a;
	}

	static PixelArt FlagTile(int frame)
	{
		var a = New();
		a.Rect(3, 1, 1, 15, C.Grey1);
		a.Rect(2, 0, 3, 1, C.Gold);
		for (int x = 0; x < 10; x++)
		{
			int wave = (int)Math.Round(Math.Sin((x - frame * 2.5) * Math.PI / 5) * 1.2);
			int top = 2 + wave, h = 6 - x / 5;
			a.Rect(4 + x, top, 1, h, x % 4 == 0 ? C.Red0 : C.Red1);
			a.Px(4 + x, top, C.Rose);
			if (x is >= 3 and <= 5)
				a.Px(4 + x, top + 3, C.Gold);
		}
		a.Rect(2, 15, 3, 1, C.Grey0);
		return a;
	}

	static PixelArt FlowerSwayTile(int frame)
	{
		var a = New();
		int lean = frame switch { 1 => 1, 3 => -1, _ => 0 };
		foreach (var (x, h, petal) in new[] { (4, 9, C.Red1), (8, 12, C.Yellow), (12, 8, C.Pink) })
		{
			a.Line(x, 15, x + lean, 15 - h, C.Green2);
			a.Px(x - 1, 13, C.Green3);
			int fx = x + lean, fy = 15 - h;
			a.Px(fx - 1, fy, petal);
			a.Px(fx + 1, fy, petal);
			a.Px(fx, fy - 1, petal);
			a.Px(fx, fy + 1, petal);
			a.Px(fx, fy, C.White);
		}
		return a;
	}

	static PixelArt BrazierTile(int frame)
	{
		var a = New();
		a.Line(4, 15, 6, 10, C.Grey1);
		a.Line(11, 15, 9, 10, C.Grey1);
		a.Ellipse(8, 9, 5, 2.5, C.Grey1);
		a.Rect(3, 8, 10, 2, C.Grey2);
		a.Rect(3, 8, 10, 1, C.Grey3);
		int h = 6 + frame % 2;
		double sway = frame switch { 1 => -0.8, 3 => 0.8, _ => 0 };
		a.Ellipse(8 + sway * 0.5, 8 - h / 2.0, 4, h / 2.0, C.Red1);
		a.Ellipse(8 + sway, 8 - h / 2.0 + 1, 2.6, h / 2.0 - 1.2, C.Orange);
		a.Ellipse(8 + sway, 6.5, 1.2, 1.5, C.Yellow);
		if (frame % 2 == 1)
			a.Px(9 - (int)Math.Round(sway), 0, C.Gold);
		a.Outline();
		return a;
	}

	// ======================================================================== set pieces (3 x 3 blocks)

	/// <summary>A fountain basin: a stone rim around water; the middle tile is animated water.</summary>
	static PixelArt BasinTile(int col, int row)
	{
		var a = WaterTile(0);
		bool left = col == 0, right = col == 2, top = row == 0, bottom = row == 2;
		// the rim, 5 px wide on the outer sides, lit on top and in shadow below
		void Rim(int x, int y, int w, int h)
		{
			a.Rect(x, y, w, h, C.Grey3);
			a.Rect(x, y, w, 1, C.Grey4);
			a.Rect(x, y + h - 1, w, 1, C.Grey1);
		}
		if (top)
			Rim(0, 0, T, 5);
		if (bottom)
		{
			Rim(0, 10, T, 6);
			a.Rect(0, 15, T, 1, C.Grey0);
		}
		if (left)
		{
			Rim(0, 0, 5, T);
			a.Rect(4, 0, 1, T, C.Grey1);
		}
		if (right)
		{
			Rim(11, 0, 5, T);
			a.Rect(11, 0, 1, T, C.Grey2);
		}
		// inner water shadow under the top rim
		if (top)
			a.Rect(left ? 5 : 0, 5, (right ? 11 : T) - (left ? 5 : 0), 1, C.Blue0);
		if (col == 1 && row == 1)
			return WaterTile(0);
		return a;
	}

	/// <summary>A rock cliff seen from the front: grass lip on top, a stone face, a shadowed foot.</summary>
	static PixelArt CliffTile(int col, int row)
	{
		var a = New();
		int y0 = row == 0 ? 5 : 0, y1 = row == 2 ? 13 : T;
		int x0 = col == 0 ? 3 : 0, x1 = col == 2 ? 13 : T;
		// rock face: irregular boulders, lit top-left; drawn wrapping so the face repeats tile to tile
		var face = new PixelArt(T, T);
		face.Rect(0, 0, T, T, C.Brown0);
		var boulders = new Random(211);
		for (int i = 0; i < 9; i++)
		{
			double cx = boulders.Next(T), cy = boulders.Next(T), rx = 2.5 + boulders.NextDouble() * 2.5, ry = 2 + boulders.NextDouble() * 1.8;
			var fill = boulders.Next(3) == 0 ? C.Clay : C.Brown2;
			foreach (int ox in new[] { -T, 0, T })
				foreach (int oy in new[] { -T, 0, T })
				{
					face.Ellipse(cx + ox, cy + oy, rx, ry, C.Brown1);
					face.Ellipse(cx + ox - 0.5, cy + oy - 0.5, rx - 0.8, ry - 0.8, fill);
					face.Ellipse(cx + ox - rx / 3, cy + oy - ry / 2, rx / 2.5, ry / 3, C.Brown3);
				}
		}
		for (int y = y0; y < y1; y++)
			for (int x = x0; x < x1; x++)
				a.Px(x, y, face.Get(x, y));
		if (row == 0)
		{
			// grassy overhang
			a.Rect(x0, 3, x1 - x0, 3, C.Green2);
			a.Rect(x0, 3, x1 - x0, 1, C.Green3);
			for (int x = x0; x < x1; x += 3)
				a.Px(x + 1, 6, C.Green2);
			a.Rect(x0, 7, x1 - x0, 1, C.Brown0);
		}
		if (row == 2)
		{
			a.Rect(x0, 12, x1 - x0, 1, C.Brown0);
			a.Rect(x0 - (col == 0 ? 1 : 0), 13, x1 - x0 + (col == 0 ? 1 : 0) + (col == 2 ? 1 : 0), 2, new Rgba(24, 20, 37, 110));
		}
		if (col == 0)
			a.Rect(x0, y0, 1, y1 - y0, C.Brown0);
		if (col == 2)
			a.Rect(x1 - 1, y0, 1, y1 - y0, C.Brown0);
		return a;
	}

	static PixelArt CaveTile()
	{
		var a = CliffTile(1, 2);
		a.Ellipse(8, 9, 6, 7, C.Brown0);
		a.Ellipse(8, 10, 5, 6.5, C.Ink);
		a.Rect(2, 13, 12, 3, C.Ink);
		a.Px(4, 6, C.Brown3);
		a.Px(12, 7, C.Brown3);
		a.Erase(0, 15, 1, 1);
		return a;
	}

	static PixelArt CliffStairsTile()
	{
		var a = CliffTile(1, 1);
		for (int y = 0; y < T; y += 3)
		{
			a.Rect(3, y, 10, 2, C.Grey3);
			a.Rect(3, y, 10, 1, C.Grey4);
			a.Rect(3, y + 2, 10, 1, C.Grey1);
		}
		return a;
	}

	static PixelArt StatueTile()
	{
		var a = New();
		a.Box(3, 12, 10, 4, C.Grey2, C.Grey3, C.Grey0);
		a.Rect(6, 5, 4, 7, C.Grey3);
		a.Rect(6, 5, 1, 7, C.Grey4);
		a.Ellipse(8, 3.5, 2, 2.2, C.Grey3);
		a.Px(7, 3, C.Grey4);
		a.Line(10, 6, 13, 2, C.Grey2);
		a.Px(13, 1, C.Gold);
		a.Outline();
		return a;
	}

	/// <summary>A market stall: striped awning, posts and a counter with goods.</summary>
	static PixelArt StallTile(int col, int row)
	{
		var a = New();
		if (row == 0)
		{
			for (int x = 0; x < T; x++)
			{
				bool stripe = (x + col * T) / 4 % 2 == 0;
				var c = stripe ? C.Red1 : C.Sand;
				int scallop = (x % 4 == 0 || x % 4 == 3) ? 12 : 13;
				a.Rect(x, 4, 1, scallop - 4, c);
				a.Px(x, 4, stripe ? C.Rose : C.White);
				a.Px(x, scallop - 1, stripe ? C.Red0 : C.Skin);
			}
			if (col == 0)
				a.Erase(0, 4, 1, 1);
			if (col == 2)
				a.Erase(15, 4, 1, 1);
			a.Outline(C.Brown0);
			return a;
		}
		// posts on the outer sides
		if (col == 0)
			a.Rect(1, 0, 2, T, C.Brown1);
		if (col == 2)
			a.Rect(13, 0, 2, T, C.Brown1);
		if (row == 1)
		{
			a.Rect(0, 0, T, 3, new Rgba(24, 20, 37, 90)); // the awning's shadow
			// goods on the counter
			switch (col)
			{
				case 0:
					foreach (var (x, y) in new[] { (5, 11), (8, 11), (11, 11), (6, 9), (9, 9) })
					{
						a.Ellipse(x, y, 1.6, 1.6, C.Red1);
						a.Px(x - 1, y - 1, C.Rose);
					}
					break;
				case 1:
					foreach (var x in new[] { 4, 9 })
					{
						a.Ellipse(x + 1.5, 11, 3, 1.8, C.Brown3);
						a.Rect(x, 10, 3, 1, C.Sand);
					}
					break;
				default:
					foreach (var y in new[] { 9, 11 })
					{
						a.Ellipse(7, y, 3.5, 1.2, C.Grey3);
						a.Px(10, y, C.Grey2);
						a.Px(11, y - 1, C.Grey2);
						a.Px(11, y + 1, C.Grey2);
						a.Px(5, y, C.Ink);
					}
					break;
			}
			a.Rect(0, 13, T, 3, C.Brown2);
			a.Rect(0, 13, T, 1, C.Brown3);
			return a;
		}
		// the counter's front
		a.Rect(0, 0, T, 13, C.Brown1);
		for (int x = 1; x < T; x += 4)
			a.Rect(x, 0, 3, 13, C.Brown2);
		a.Rect(0, 0, T, 1, C.Brown0);
		a.Rect(0, 13, T, 1, C.Brown0);
		if (col == 1)
		{
			a.Box(4, 4, 8, 5, C.Sand, C.White, C.Skin);
			a.Rect(6, 6, 4, 1, C.Brown1);
		}
		return a;
	}

	/// <summary>A wooden dock: boards on the water, posts showing under its far edge.</summary>
	static PixelArt DockTile(int col, int row)
	{
		var a = New();
		int y1 = row == 2 ? 11 : T;
		for (int x = 0; x < T; x += 4)
		{
			a.Rect(x, 0, 3, y1, (x / 4 + row) % 3 == 0 ? C.Tan : C.Brown2);
			a.Rect(x, 0, 1, y1, C.Brown3);
			a.Rect(x + 3, 0, 1, y1, C.Brown1);
			a.Px(x + 1, 2, C.Brown0);
			if (y1 > 13)
				a.Px(x + 1, 13, C.Brown0);
		}
		if (row == 0)
			a.Rect(0, 0, T, 1, C.Brown3);
		if (col == 0)
			a.Rect(0, 0, 1, y1, C.Brown0);
		if (col == 2)
			a.Rect(15, 0, 1, y1, C.Brown0);
		if (row == 2)
		{
			a.Rect(0, 11, T, 2, C.Brown1);
			a.Rect(0, 11, T, 1, C.Brown0);
			foreach (int px in col == 1 ? new[] { 6 } : col == 0 ? new[] { 1 } : new[] { 11 })
			{
				a.Rect(px, 13, 4, 3, C.Brown1);
				a.Rect(px, 13, 1, 3, C.Brown2);
				a.Rect(px, 15, 4, 1, C.Blue2);
			}
		}
		return a;
	}

	/// <summary>A garden: tilled soil, sprouts, then grown crops (wheat, cabbages, pumpkins).</summary>
	static PixelArt GardenTile(int col, int row)
	{
		var a = New();
		a.Rect(0, 0, T, T, C.Brown1);
		for (int y = 1; y < T; y += 4)
		{
			a.Rect(0, y, T, 2, C.Brown2);
			a.Rect(0, y, T, 1, C.Clay);
			a.Rect(0, y + 2, T, 1, C.Brown0);
		}
		if (row == 0)
		{
			if (col == 1)
				for (int y = 2; y < T; y += 4)
					for (int x = 2; x < T; x += 4)
						a.Px(x, y, C.Sand);
			if (col == 2)
				a.Rect(0, 0, T, T, new Rgba(24, 20, 37, 60));
			return a;
		}
		for (int y = 1; y < T; y += 4)
			for (int x = 2; x < T; x += 5)
			{
				if (row == 1)
				{
					a.Px(x, y - 1, C.Green3);
					a.Px(x + 1, y - 2, C.Green2);
					a.Px(x - 1, y - 2, C.Green3);
					continue;
				}
				switch (col)
				{
					case 0:
						a.Line(x, y + 1, x, y - 4, C.Gold);
						a.Px(x, y - 4, C.Yellow);
						a.Px(x - 1, y - 3, C.Yellow);
						break;
					case 1:
						a.Ellipse(x + 0.5, y - 0.5, 2, 1.8, C.Green2);
						a.Px(x, y - 1, C.Green3);
						break;
					default:
						a.Ellipse(x + 0.5, y - 0.5, 2.2, 1.8, C.Orange);
						a.Px(x - 1, y - 1, C.Gold);
						a.Px(x, y - 3, C.Green1);
						break;
				}
			}
		return a;
	}
}
