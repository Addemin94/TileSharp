using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

/// <summary>
/// Collects terrain changes on one layer during one mouse stroke, then becomes a single undo step.
/// Remembers each vertex's original value the first time it is touched.
/// </summary>
public sealed class TerrainStroke(MapDocument doc, TerrainLayer layer, string name = "Paint terrain") : IEditCommand
{
	readonly Dictionary<int, (byte before, byte after)> _changes = new();

	public string Name { get; } = name;
	public TerrainLayer Layer => layer;
	public int Count => _changes.Count;

	/// <summary>Sets a vertex (any coordinate; wraps on wrapping axes). Returns true if it changed.</summary>
	public bool Set(int vx, int vy, byte terrain)
	{
		if (!doc.TryVertexIndex(vx, vy, out int i))
			return false;
		byte current = layer.Corners[i];
		if (current == terrain)
			return false;
		_changes[i] = _changes.TryGetValue(i, out var c) ? (c.before, terrain) : (current, terrain);
		layer.Corners[i] = terrain;
		return true;
	}

	public IEnumerable<int> ChangedIndices => _changes.Keys;

	public void Do()
	{
		foreach (var (i, c) in _changes)
			layer.Corners[i] = c.after;
	}

	public void Undo()
	{
		foreach (var (i, c) in _changes)
			layer.Corners[i] = c.before;
	}
}

public static class TerrainEditing
{
	/// <summary>Nearest vertex to a world pixel position.</summary>
	public static (int vx, int vy) NearestVertex(MapDocument doc, double worldX, double worldY) =>
		((int)Math.Round(worldX / doc.TileSize), (int)Math.Round(worldY / doc.TileSize));

	/// <summary>
	/// The terrain point painted at a world position: the nearest corner, or for edge and blob sets the cell under it
	/// (a cell's terrain is kept on its top-left corner).
	/// </summary>
	public static (int vx, int vy) PointAt(MapDocument doc, TerrainSet? set, double worldX, double worldY) => set is { IsCellBased: true }
		? ((int)Math.Floor(worldX / doc.TileSize), (int)Math.Floor(worldY / doc.TileSize))
		: NearestVertex(doc, worldX, worldY);

	/// <summary>Where a terrain point shows: a corner, or the middle of a cell for edge and blob sets.</summary>
	public static (double x, double y) PointCenter(MapDocument doc, TerrainSet? set, int vx, int vy) => set is { IsCellBased: true }
		? ((vx + 0.5) * doc.TileSize, (vy + 0.5) * doc.TileSize)
		: (vx * doc.TileSize, vy * doc.TileSize);

	/// <summary>Points within a round brush: radius 0 = one point, 1 = a plus, 2+ = discs.</summary>
	public static IEnumerable<(int x, int y)> Brush(int cx, int cy, int radius)
	{
		float r2 = (radius + 0.35f) * (radius + 0.35f);
		for (int y = -radius; y <= radius; y++)
			for (int x = -radius; x <= radius; x++)
				if (x * x + y * y <= r2)
					yield return (cx + x, cy + y);
	}

	public static int Paint(TerrainStroke stroke, int cx, int cy, int radius, byte terrain)
	{
		int n = 0;
		foreach (var (x, y) in Brush(cx, cy, radius))
			if (stroke.Set(x, y, terrain))
				n++;
		return n;
	}

	/// <summary>Replaces the connected area of same-terrain vertices (wraps across edges). Returns the vertex count.</summary>
	public static int FloodFill(MapDocument doc, TerrainStroke stroke, int vx, int vy, byte terrain)
	{
		var corners = stroke.Layer.Corners;
		if (!doc.TryVertexIndex(vx, vy, out int start))
			return 0;
		byte target = corners[start];
		if (target == terrain)
			return 0;
		int w = doc.CornersW, h = doc.CornersH, filled = 0;
		var queue = new Queue<int>();
		var seen = new bool[w * h];
		queue.Enqueue(start);
		seen[start] = true;
		while (queue.Count > 0)
		{
			int i = queue.Dequeue();
			int x = i % w, y = i / w;
			stroke.Set(x, y, terrain);
			filled++;
			foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
			{
				if (!doc.TryVertexIndex(nx, ny, out int ni) || seen[ni] || corners[ni] != target)
					continue;
				seen[ni] = true;
				queue.Enqueue(ni);
			}
		}
		return filled;
	}
}
