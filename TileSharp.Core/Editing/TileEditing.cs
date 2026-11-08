using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

/// <summary>A rectangle of tile cells (0 = leave the map unchanged), e.g. a selection from a tileset.</summary>
public sealed class TileStamp(int width, int height, uint[] cells)
{
	public int Width { get; } = width;
	public int Height { get; } = height;
	public uint[] Cells { get; } = cells;

	public uint this[int x, int y] => Cells[y * Width + x];

	/// <summary>
	/// How likely each cell is to be picked when the stamp is used as a set of random variations (its tiles'
	/// probabilities); null: all alike.
	/// </summary>
	public float[]? Weights { get; init; }

	public static TileStamp Single(uint cell) => new(1, 1, [cell]);

	/// <summary>A rectangle of a tileset: tiles (x0..x0+w, y0..y0+h) in tile coordinates.</summary>
	public static TileStamp FromTileset(int localTileset, int columns, int x0, int y0, int w, int h)
	{
		var cells = new uint[w * h];
		for (int y = 0; y < h; y++)
			for (int x = 0; x < w; x++)
				cells[y * w + x] = TileLayer.Make(localTileset, (y0 + y) * columns + x0 + x);
		return new TileStamp(w, h, cells);
	}

	/// <summary>A random non-empty cell of the stamp (0 when it's empty): the stamp as a set of variations, by weight.</summary>
	public uint RandomCell(Random rng)
	{
		if (Weights is { } weights && weights.Length == Cells.Length)
		{
			double total = 0;
			for (int i = 0; i < Cells.Length; i++)
				if (Cells[i] != 0)
					total += Math.Max(0, weights[i]);
			if (total > 0)
			{
				double r = rng.NextDouble() * total;
				for (int i = 0; i < Cells.Length; i++)
					if (Cells[i] != 0 && (r -= Math.Max(0, weights[i])) < 0)
						return Cells[i];
			}
		}
		int count = Cells.Count(c => c != 0);
		if (count == 0)
			return 0;
		int pick = rng.Next(count);
		foreach (uint c in Cells)
			if (c != 0 && pick-- == 0)
				return c;
		return 0;
	}

	/// <summary>Turns the stamp a quarter (its tiles turn with it).</summary>
	public TileStamp Turned(bool clockwise)
	{
		var cells = new uint[Cells.Length];
		var weights = Weights != null ? new float[Cells.Length] : null;
		// the new stamp is Height wide and Width high
		for (int y = 0; y < Height; y++)
			for (int x = 0; x < Width; x++)
			{
				var (nx, ny) = clockwise ? (Height - 1 - y, x) : (y, Width - 1 - x);
				cells[ny * Height + nx] = TileLayer.Turned(this[x, y], clockwise);
				if (weights != null)
					weights[ny * Height + nx] = Weights![y * Width + x];
			}
		return new TileStamp(Height, Width, cells) { Weights = weights };
	}

	/// <summary>Mirrors the stamp; the tiles themselves are flipped too.</summary>
	public TileStamp Flipped(bool horizontal)
	{
		var cells = new uint[Cells.Length];
		var weights = Weights != null ? new float[Cells.Length] : null;
		for (int y = 0; y < Height; y++)
			for (int x = 0; x < Width; x++)
			{
				int from = horizontal ? y * Width + Width - 1 - x : (Height - 1 - y) * Width + x;
				uint c = Cells[from];
				if (c != 0)
					c ^= horizontal ? TileLayer.FlipX : TileLayer.FlipY; // flips apply after the diagonal, so this holds for turned tiles too
				cells[y * Width + x] = c;
				if (weights != null)
					weights[y * Width + x] = Weights![from];
			}
		return new TileStamp(Width, Height, cells) { Weights = weights };
	}
}

/// <summary>Collects tile changes on one layer during one mouse stroke; a single undo step.</summary>
public sealed class TileStroke(MapDocument doc, TileLayer layer, string name = "Paint tiles") : IEditCommand
{
	readonly Dictionary<int, (uint before, uint after)> _changes = new();

	public string Name { get; } = name;
	public TileLayer Layer => layer;
	public int Count => _changes.Count;
	public IEnumerable<int> ChangedIndices => _changes.Keys;

	/// <summary>Sets a cell (wraps on wrapping axes). Returns true if it changed.</summary>
	public bool Set(int cx, int cy, uint cell)
	{
		if (!doc.TryCellIndex(cx, cy, out int i))
			return false;
		uint current = layer.Cells[i];
		if (current == cell)
			return false;
		_changes[i] = _changes.TryGetValue(i, out var c) ? (c.before, cell) : (current, cell);
		layer.Cells[i] = cell;
		return true;
	}

	public void Do()
	{
		foreach (var (i, c) in _changes)
			layer.Cells[i] = c.after;
	}

	public void Undo()
	{
		foreach (var (i, c) in _changes)
			layer.Cells[i] = c.before;
	}
}

public static class TileEditing
{
	public static (int cx, int cy) CellAt(MapDocument doc, double worldX, double worldY) =>
		((int)Math.Floor(worldX / doc.TileSize), (int)Math.Floor(worldY / doc.TileSize));

	/// <summary>Places a stamp with its top-left cell at (cx, cy). Empty stamp cells are skipped.</summary>
	public static int Stamp(TileStroke stroke, TileStamp stamp, int cx, int cy)
	{
		int n = 0;
		for (int y = 0; y < stamp.Height; y++)
			for (int x = 0; x < stamp.Width; x++)
				if (stamp[x, y] != 0 && stroke.Set(cx + x, cy + y, stamp[x, y]))
					n++;
		return n;
	}

	/// <summary>
	/// Paints cells with the stamp: as a repeating pattern aligned to (<paramref name="anchorX"/>, <paramref name="anchorY"/>),
	/// or with <paramref name="random"/> set, each cell gets a random tile of the stamp, with probability
	/// <paramref name="density"/> (0..1) so textures can be scattered. Cells already in <paramref name="visited"/>
	/// are left alone, so going over an area again in the same stroke doesn't re-roll it.
	/// </summary>
	public static void PaintCells(TileStroke stroke, TileStamp stamp, IEnumerable<(int x, int y)> cells, int anchorX, int anchorY,
		Random? random = null, double density = 1, HashSet<(int, int)>? visited = null)
	{
		foreach (var (x, y) in cells)
		{
			if (visited != null && !visited.Add((x, y)))
				continue;
			uint c;
			if (random != null)
			{
				if (density < 1 && random.NextDouble() >= density)
					continue;
				c = stamp.RandomCell(random);
			}
			else
				c = stamp[Mod(x - anchorX, stamp.Width), Mod(y - anchorY, stamp.Height)];
			if (c != 0)
				stroke.Set(x, y, c);
		}
	}

	/// <summary>Cells of a filled or outlined rectangle between two corner cells (inclusive).</summary>
	public static IEnumerable<(int x, int y)> RectCells(int x0, int y0, int x1, int y1, bool filled) =>
		PixelEditing.Rect(PixelArea.FromCorners(x0, y0, x1, y1), filled);

	/// <summary>Cells of a filled or outlined ellipse inside the rectangle between two corner cells (inclusive).</summary>
	public static IEnumerable<(int x, int y)> EllipseCells(int x0, int y0, int x1, int y1, bool filled) =>
		PixelEditing.Ellipse(PixelArea.FromCorners(x0, y0, x1, y1), filled);

	/// <summary>Cells on the line between two cells.</summary>
	public static IEnumerable<(int x, int y)> LineCells(int x0, int y0, int x1, int y1) => PixelEditing.Line(x0, y0, x1, y1);

	public static int Erase(TileStroke stroke, int cx, int cy, int radius)
	{
		int n = 0;
		foreach (var (x, y) in TerrainEditing.Brush(cx, cy, radius))
			if (stroke.Set(x, y, 0))
				n++;
		return n;
	}

	/// <summary>
	/// Fills the connected area of cells equal to the one at (cx, cy), wrapping across edges.
	/// The stamp repeats as a pattern aligned to where the fill started.
	/// </summary>
	public static int FloodFill(MapDocument doc, TileStroke stroke, int cx, int cy, TileStamp stamp, Random? random = null, double density = 1)
	{
		var cells = stroke.Layer.Cells;
		if (!doc.TryCellIndex(cx, cy, out int start))
			return 0;
		uint target = cells[start];
		if (stamp.Width == 1 && stamp.Height == 1 && stamp[0, 0] == target)
			return 0;
		int w = doc.Width, h = doc.Height, filled = 0;
		int sx = start % w, sy = start / w;
		var seen = new bool[w * h];
		var queue = new Queue<int>();
		queue.Enqueue(start);
		seen[start] = true;
		while (queue.Count > 0)
		{
			int i = queue.Dequeue();
			int x = i % w, y = i / w;
			if (random == null)
				stroke.Set(x, y, stamp[Mod(x - sx, stamp.Width), Mod(y - sy, stamp.Height)]);
			else if (random.NextDouble() < density)
				stroke.Set(x, y, stamp.RandomCell(random));
			filled++;
			foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
			{
				if (!doc.TryCellIndex(nx, ny, out int ni) || seen[ni] || cells[ni] != target)
					continue;
				seen[ni] = true;
				queue.Enqueue(ni);
			}
		}
		return filled;
	}

	static int Mod(int a, int n) => ((a % n) + n) % n;
}

/// <summary>Finding cells by what's in them: the magic wand and "select the same".</summary>
public static class CellSearch
{
	/// <summary>A cell's terrain: the most common of its four corners (ties: the lowest value).</summary>
	public static byte CellTerrain(MapDocument d, TerrainLayer l, int cx, int cy)
	{
		Span<byte> c = [d.GetCorner(l, cx, cy), d.GetCorner(l, cx + 1, cy), d.GetCorner(l, cx + 1, cy + 1), d.GetCorner(l, cx, cy + 1)];
		byte best = c[0];
		int bestCount = 0;
		foreach (var v in c)
		{
			int n = 0;
			foreach (var w in c)
				if (w == v)
					n++;
			if (n > bestCount || (n == bestCount && v < best))
				(best, bestCount) = (v, n);
		}
		return best;
	}

	/// <summary>What a cell holds on a layer, for comparing: its tile (flips ignored) or its terrain.</summary>
	public static long Key(MapDocument d, Layer layer, int cx, int cy) => layer switch
	{
		TileLayer tl => d.GetTile(tl, cx, cy) & ~(TileLayer.FlipX | TileLayer.FlipY | TileLayer.FlipD),
		TerrainLayer t => CellTerrain(d, t, cx, cy),
		_ => 0,
	};

	/// <summary>The cells joined to (x, y) side by side that hold the same as it (across wrapping edges).</summary>
	public static List<(int x, int y)> Contiguous(MapDocument d, Layer layer, int x, int y)
	{
		var found = new List<(int, int)>();
		if (!d.TryCellIndex(x, y, out int start))
			return found;
		long key = Key(d, layer, x, y);
		var seen = new bool[d.Width * d.Height];
		var queue = new Queue<int>();
		seen[start] = true;
		queue.Enqueue(start);
		while (queue.Count > 0)
		{
			int i = queue.Dequeue(), cx = i % d.Width, cy = i / d.Width;
			found.Add((cx, cy));
			foreach (var (nx, ny) in new[] { (cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1) })
				if (d.TryCellIndex(nx, ny, out int j) && !seen[j])
				{
					seen[j] = true;
					if (Key(d, layer, j % d.Width, j / d.Width) == key)
						queue.Enqueue(j);
				}
		}
		return found;
	}

	/// <summary>Every cell of the map holding the same as (x, y).</summary>
	public static List<(int x, int y)> Same(MapDocument d, Layer layer, int x, int y)
	{
		if (!d.TryCellIndex(x, y, out _))
			return [];
		long key = Key(d, layer, x, y);
		var found = new List<(int, int)>();
		for (int cy = 0; cy < d.Height; cy++)
			for (int cx = 0; cx < d.Width; cx++)
				if (Key(d, layer, cx, cy) == key)
					found.Add((cx, cy));
		return found;
	}
}
