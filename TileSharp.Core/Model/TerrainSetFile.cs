using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>A tile cut from an image, by its top-left pixel. Its size is the terrain set's <see cref="TerrainSet.TileSize"/>.</summary>
public readonly record struct TileRef(string Image, int X, int Y);

/// <summary>
/// The terrains on a cell's four corners, as terrain layers store them: n is terrain n of the set. 0 means
/// any terrain: a pattern with such corners is a <em>piece</em> of one terrain, drawn over whatever is below it.
/// </summary>
public readonly record struct TerrainCorners(byte TL, byte TR, byte BR, byte BL)
{
	public const int TopLeft = 8, TopRight = 4, BottomRight = 2, BottomLeft = 1, Full = 15;

	/// <summary>The corners in <paramref name="mask"/> hold <paramref name="upper"/>, the others <paramref name="lower"/> (0: a piece of upper).</summary>
	public static TerrainCorners Of(int mask, byte upper, byte lower) => new(
		(mask & TopLeft) != 0 ? upper : lower, (mask & TopRight) != 0 ? upper : lower,
		(mask & BottomRight) != 0 ? upper : lower, (mask & BottomLeft) != 0 ? upper : lower);

	/// <summary>Some corners are "any terrain".</summary>
	public bool IsPiece => TL == 0 || TR == 0 || BR == 0 || BL == 0;

	public bool Uses(byte terrain) => TL == terrain || TR == terrain || BR == terrain || BL == terrain;

	public byte[] ToArray() => [TL, TR, BR, BL];
}

/// <summary>
/// A cell of an edge or blob set: its terrain and which of its 8 neighbours hold the same terrain
/// (<see cref="N"/>, <see cref="NE"/>... bits). Edge sets only look at the sides; blob sets count a corner only where
/// both sides next to it join too, which leaves 47 patterns.
/// </summary>
public readonly record struct CellPattern(byte Terrain, byte Mask)
{
	public const int N = 1, NE = 2, E = 4, SE = 8, S = 16, SW = 32, W = 64, NW = 128;
	public const int Sides = N | E | S | W, All = 255;

	/// <summary>The mask as the set's kind sees it.</summary>
	public static int Normalize(TerrainSetKind kind, int mask)
	{
		if (kind == TerrainSetKind.Edges)
			return mask & Sides;
		// a corner only counts with both its sides
		if ((mask & N) == 0 || (mask & E) == 0)
			mask &= ~NE;
		if ((mask & S) == 0 || (mask & E) == 0)
			mask &= ~SE;
		if ((mask & S) == 0 || (mask & W) == 0)
			mask &= ~SW;
		if ((mask & N) == 0 || (mask & W) == 0)
			mask &= ~NW;
		return mask & All;
	}

	/// <summary>Which neighbours of cell (x, y) hold terrain <paramref name="t"/>; beyond the map's edge counts as joining.</summary>
	public static int MaskAt(int x, int y, byte t, Func<int, int, byte> cell, Func<int, int, bool> hasCell)
	{
		bool Same(int dx, int dy) => !hasCell(x + dx, y + dy) || cell(x + dx, y + dy) == t;
		int m = 0;
		if (Same(0, -1)) m |= N;
		if (Same(1, -1)) m |= NE;
		if (Same(1, 0)) m |= E;
		if (Same(1, 1)) m |= SE;
		if (Same(0, 1)) m |= S;
		if (Same(-1, 1)) m |= SW;
		if (Same(-1, 0)) m |= W;
		if (Same(-1, -1)) m |= NW;
		return m;
	}
}

/// <summary>
/// The sheets of an edge or blob set's patterns: the terrain set editor shows a terrain's tiles in this order, and a
/// block of tiles drawn in the same order fills them all at once.
/// </summary>
public static class CellSheet
{
	/// <summary>Edge sets: 4 × 4, the sides as bits (north 1, east 2, south 4, west 8) counting along the rows.</summary>
	public static readonly int[] EdgeLayout = Enumerable.Range(0, 16)
		.Select(i => ((i & 1) != 0 ? CellPattern.N : 0) | ((i & 2) != 0 ? CellPattern.E : 0) | ((i & 4) != 0 ? CellPattern.S : 0) | ((i & 8) != 0 ? CellPattern.W : 0))
		.ToArray();

	/// <summary>Blob sets: the 47 patterns, 8 to a row, from the fewest joining neighbours to the most.</summary>
	public static readonly int[] BlobLayout = Enumerable.Range(0, 256)
		.Where(m => CellPattern.Normalize(TerrainSetKind.Blob, m) == m)
		.OrderBy(m => System.Numerics.BitOperations.PopCount((uint)(m & CellPattern.Sides)))
		.ThenBy(m => System.Numerics.BitOperations.PopCount((uint)m))
		.ThenBy(m => m)
		.ToArray();

	public static int[] Layout(TerrainSetKind kind) => kind == TerrainSetKind.Blob ? BlobLayout : EdgeLayout;
	public static int Columns(TerrainSetKind kind) => kind == TerrainSetKind.Blob ? 8 : 4;
	public static int Rows(TerrainSetKind kind) => (Layout(kind).Length + Columns(kind) - 1) / Columns(kind);
}

/// <summary>
/// The 4 × 4 sheet of a terrain's corner patterns: baked sheets use it, and the terrain set editor shows tiles in
/// it. Every pattern appears once, and neighbouring tiles fit together, across the sheet's edges too, so a sheet
/// repeats seamlessly (handy with the pixel editor's Seamless mode).
/// </summary>
public static class TerrainSheet
{
	/// <summary>The corner mask (<see cref="TerrainCorners.TopLeft"/>...) of each slot, row by row.</summary>
	public static readonly int[] Layout = [15, 13, 10, 7, 14, 9, 4, 12, 5, 8, 0, 2, 11, 3, 1, 6];

	public const int Columns = 4;

	/// <summary>The slot (0..15) holding a mask.</summary>
	public static int SlotOf(int mask) => Array.IndexOf(Layout, mask);
}

/// <summary>Reads and writes terrain set files (<c>*.tsterrain</c>): one per set, found anywhere in the project.</summary>
public static class TerrainSetFile
{
	public const string Extension = ".tsterrain";
	public const string Format = "tilesharp-terrain-set";
	/// <summary>Where new terrain sets go.</summary>
	public const string Folder = "terrains";

	public static byte[] Write(TerrainSet set)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			WriteBody(w, set);
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	public static TerrainSet Read(byte[] json, string? path = null)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp terrain set (format '{f}')");
		var set = ReadBody(r);
		set.Path = path;
		return set;
	}

	/// <summary>A free path for a set's own file: terrains/{name}.tsterrain.</summary>
	public static string DefaultPath(TerrainSet set, IEnumerable<string> taken)
	{
		var stems = taken.Where(p => p.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase))
			.Select(p => System.IO.Path.GetFileNameWithoutExtension(p).ToLowerInvariant());
		return $"{Folder}/{Project.MakeId(set.Name, stems)}{Extension}";
	}

	/// <summary>Id, name, tile size, terrains and static tiles (also used for sets embedded in old project files).</summary>
	internal static void WriteBody(Utf8JsonWriter w, TerrainSet set)
	{
		w.WriteString("id", set.Id);
		w.WriteString("name", set.Name);
		if (set.Kind != TerrainSetKind.Corners)
			w.WriteString("kind", set.Kind.ToString().ToLowerInvariant());
		if (set.TileSize != TerrainSet.DefaultTileSize)
			w.WriteNumber("tileSize", set.TileSize);
		w.WriteStartArray("terrains");
		foreach (var t in set.Terrains)
			Json.WriteTerrain(w, t);
		w.WriteEndArray();
		if (set.Tiles.Any(kv => kv.Value.Count > 0))
		{
			w.WriteStartArray("tiles");
			foreach (var (corners, tiles) in set.Tiles.Where(kv => kv.Value.Count > 0)
				         .OrderBy(kv => kv.Key.TL).ThenBy(kv => kv.Key.TR).ThenBy(kv => kv.Key.BR).ThenBy(kv => kv.Key.BL))
			{
				w.WriteStartObject();
				w.WriteStartArray("corners");
				foreach (var c in corners.ToArray())
					w.WriteNumberValue(c);
				w.WriteEndArray();
				w.WriteStartArray("tiles");
				foreach (var t in tiles)
				{
					w.WriteStartObject();
					w.WriteString("image", t.Image);
					w.WriteNumber("x", t.X);
					w.WriteNumber("y", t.Y);
					w.WriteEndObject();
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();
		}
		if (set.CellTiles.Any(kv => kv.Value.Count > 0))
		{
			w.WriteStartArray("cellTiles");
			foreach (var (pattern, tiles) in set.CellTiles.Where(kv => kv.Value.Count > 0).OrderBy(kv => kv.Key.Terrain).ThenBy(kv => kv.Key.Mask))
			{
				w.WriteStartObject();
				w.WriteNumber("terrain", pattern.Terrain);
				w.WriteNumber("mask", pattern.Mask);
				WriteTiles(w, tiles);
				w.WriteEndObject();
			}
			w.WriteEndArray();
		}
	}

	static void WriteTiles(Utf8JsonWriter w, List<TileRef> tiles)
	{
		w.WriteStartArray("tiles");
		foreach (var t in tiles)
		{
			w.WriteStartObject();
			w.WriteString("image", t.Image);
			w.WriteNumber("x", t.X);
			w.WriteNumber("y", t.Y);
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	static List<TileRef> ReadTiles(JsonElement e) => Json.Array(e, "tiles")
		.Select(t => new TileRef(Json.Str(t, "image") ?? "", Json.Int(t, "x", 0), Json.Int(t, "y", 0)))
		.Where(t => t.Image.Length > 0).ToList();

	internal static TerrainSet ReadBody(JsonElement e)
	{
		var set = new TerrainSet
		{
			Id = Json.Str(e, "id") ?? "terrain",
			Name = Json.Str(e, "name") ?? "Terrain",
			TileSize = Math.Clamp(Json.Int(e, "tileSize", TerrainSet.DefaultTileSize), 1, 1024),
			Kind = Enum.TryParse<TerrainSetKind>(Json.Str(e, "kind"), true, out var kind) ? kind : TerrainSetKind.Corners,
		};
		foreach (var t in Json.Array(e, "terrains"))
			set.Terrains.Add(Json.ReadTerrain(t));
		foreach (var entry in Json.Array(e, "tiles"))
		{
			var c = Json.Array(entry, "corners").Select(v => (byte)Math.Clamp(v.GetInt32(), 0, 255)).ToArray();
			if (c.Length != 4)
				continue;
			var tiles = Json.Array(entry, "tiles")
				.Select(t => new TileRef(Json.Str(t, "image") ?? "", Json.Int(t, "x", 0), Json.Int(t, "y", 0)))
				.Where(t => t.Image.Length > 0).ToList();
			if (tiles.Count > 0)
				set.Tiles[new TerrainCorners(c[0], c[1], c[2], c[3])] = tiles;
		}
		foreach (var entry in Json.Array(e, "cellTiles"))
		{
			var tiles = ReadTiles(entry);
			if (tiles.Count > 0)
				set.CellTiles[new CellPattern((byte)Json.Int(entry, "terrain", 0), (byte)Json.Int(entry, "mask", 0))] = tiles;
		}
		return set;
	}
}
