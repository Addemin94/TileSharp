using TileSharp.Core.Model;

namespace TileSharp.Core.Rendering;

/// <summary>
/// Transition shapes for one terrain inside one cell, from which of the cell's four
/// corners hold that terrain. A bilinear corner field, shaped by the terrain's <see cref="TerrainEdge"/>
/// (noise faded out at the cell's border, so neighbouring cells still meet exactly), gives the edge.
/// Codes, Texture style: 0 outside, 1 rim, 2 inside, 6 shadow.
/// Codes, Animated style: 0 outside, 1 shore, 2 shallow, 3 deep, 4 glint in deep water, 5 glint in shallow water, 6 shadow.
/// </summary>
public static class MaskTiles
{
	public const int Variants = 8;
	public const byte Outside = 0, Rim = 1, Inside = 2, Shore = 1, Shallow = 2, Deep = 3, Glint = 4, ShallowGlint = 5, Shadow = 6;

	public const int TopLeft = 8, TopRight = 4, BottomRight = 2, BottomLeft = 1, Full = 15;

	// per tile size, style and edge look: [mask * Variants + variant], filled lazily; reads are lock-free
	static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, TerrainStyle, TerrainEdge), byte[]?[]> Cache = new();

	public static byte[] Get(TerrainStyle style, int mask, int variant, int tileSize) => Get(style, mask, variant, tileSize, TerrainEdge.Default);

	public static byte[] Get(TerrainStyle style, int mask, int variant, int tileSize, TerrainEdge edge)
	{
		var tiles = Cache.GetOrAdd((tileSize, style, edge), _ => new byte[16 * Variants][]);
		ref var slot = ref tiles[mask * Variants + variant];
		return slot ??= Build(style, mask, variant, tileSize, edge);
	}

	static byte[] Build(TerrainStyle style, int mask, int variant, int t, TerrainEdge e)
	{
		var tile = new byte[t * t];
		if (mask == 0)
			return tile;
		if (e.Shape == EdgeShape.Blocky)
			return BuildBlocky(style, mask, variant, t, e, tile);
		float tl = (mask & TopLeft) != 0 ? 1 : 0, tr = (mask & TopRight) != 0 ? 1 : 0;
		float br = (mask & BottomRight) != 0 ? 1 : 0, bl = (mask & BottomLeft) != 0 ? 1 : 0;
		var rng = new Random(mask * 7919 + variant * 104729 + (int)style * 1299709 + t);
		int grain = Math.Max(1, e.Grain);
		float threshold = 0.5f - e.Spread;
		bool liquid = style == TerrainStyle.Animated; // shore, shallow and deep bands
		for (int y = 0; y < t; y++)
		{
			float v = (y + 0.5f) / t;
			for (int x = 0; x < t; x++)
			{
				float u = (x + 0.5f) / t;
				float f = tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v;
				float fade = MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.PI * v);
				// the same random numbers in the same order as before these settings existed: defaults look the same
				double noise = rng.NextDouble();
				double r = rng.NextDouble();
				if (grain > 1)
					noise = Hash(x / grain, y / grain, mask, variant, t);
				if (e.Shape == EdgeShape.Organic)
					f += ((float)noise - 0.5f) * e.Roughness * fade;
				tile[y * t + x] = Code(liquid, f, threshold, r, e);
			}
		}
		return tile;
	}

	static byte Code(bool liquid, float f, float threshold, double r, TerrainEdge e)
	{
		if (liquid)
		{
			if (f > threshold + e.ShallowWidth)
				return r < 0.012 * e.Glints ? Glint : Deep;
			if (f > threshold)
				return r < 0.006 * e.Glints ? ShallowGlint : Shallow;
			if (f > threshold - e.ShoreWidth)
				return Shore;
			return f > threshold - e.ShoreWidth - e.ShadowWidth ? Shadow : Outside;
		}
		if (f > threshold)
			return Inside;
		if (f > threshold - e.RimWidth)
			return Rim;
		return f > threshold - e.RimWidth - e.ShadowWidth ? Shadow : Outside;
	}

	// signed distances from the edge, per tile size and edge look: [mask * Variants + variant]
	static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, TerrainEdge), sbyte[]?[]> DistanceCache = new();

	/// <summary>
	/// For each pixel of a cell, its distance in pixels from the terrain's edge, in the edge's shape (the same
	/// shape <see cref="Get"/> gives a texture terrain): 0 and up inside (0 right at the edge), -1 and down outside.
	/// Within a cell it reaches about half a cell; surfaces place their layers by it.
	/// </summary>
	public static sbyte[] Distances(int mask, int variant, int tileSize, TerrainEdge edge)
	{
		var tiles = DistanceCache.GetOrAdd((tileSize, edge), _ => new sbyte[16 * Variants][]);
		ref var slot = ref tiles[mask * Variants + variant];
		return slot ??= BuildDistances(mask, variant, tileSize, edge);
	}

	static sbyte[] BuildDistances(int mask, int variant, int t, TerrainEdge e)
	{
		var d = new sbyte[t * t];
		if (mask == 0)
		{
			Array.Fill(d, sbyte.MinValue);
			return d;
		}
		if (e.Shape == EdgeShape.Blocky)
		{
			int half = t / 2;
			var inside = new bool[t * t];
			for (int y = 0; y < t; y++)
				for (int x = 0; x < t; x++)
					inside[y * t + x] = (mask & (y < half ? (x < half ? TopLeft : TopRight) : (x < half ? BottomLeft : BottomRight))) != 0;
			// Chebyshev distance to the nearest pixel on the other side (within the cell): one breadth-first pass each way
			int[] DistanceTo(bool target)
			{
				var dist = new int[t * t];
				Array.Fill(dist, int.MaxValue);
				var queue = new Queue<int>();
				for (int i = 0; i < dist.Length; i++)
					if (inside[i] == target)
					{
						dist[i] = 0;
						queue.Enqueue(i);
					}
				while (queue.Count > 0)
				{
					int i = queue.Dequeue(), x = i % t, y = i / t;
					for (int dy = -1; dy <= 1; dy++)
						for (int dx = -1; dx <= 1; dx++)
						{
							int nx = x + dx, ny = y + dy;
							if (nx < 0 || ny < 0 || nx >= t || ny >= t || dist[ny * t + nx] != int.MaxValue)
								continue;
							dist[ny * t + nx] = dist[i] + 1;
							queue.Enqueue(ny * t + nx);
						}
				}
				return dist;
			}
			var toOutside = DistanceTo(false);
			var toInside = DistanceTo(true);
			for (int i = 0; i < d.Length; i++)
				d[i] = (sbyte)(inside[i] ? Math.Min(127, toOutside[i] == int.MaxValue ? 127 : toOutside[i] - 1) : -Math.Min(127, toInside[i]));
			return d;
		}
		float tl = (mask & TopLeft) != 0 ? 1 : 0, tr = (mask & TopRight) != 0 ? 1 : 0;
		float br = (mask & BottomRight) != 0 ? 1 : 0, bl = (mask & BottomLeft) != 0 ? 1 : 0;
		// the same field (and noise) as a texture terrain's edge
		var rng = new Random(mask * 7919 + variant * 104729 + (int)TerrainStyle.Texture * 1299709 + t);
		int grain = Math.Max(1, e.Grain);
		float threshold = 0.5f - e.Spread;
		for (int y = 0; y < t; y++)
		{
			float v = (y + 0.5f) / t;
			for (int x = 0; x < t; x++)
			{
				float u = (x + 0.5f) / t;
				float f = tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v;
				float fade = MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.PI * v);
				double noise = rng.NextDouble();
				rng.NextDouble();
				if (grain > 1)
					noise = Hash(x / grain, y / grain, mask, variant, t);
				if (e.Shape == EdgeShape.Organic)
					f += ((float)noise - 0.5f) * e.Roughness * fade;
				float px = (f - threshold) * t;
				d[y * t + x] = (sbyte)Math.Clamp(f > threshold ? (int)MathF.Floor(px) : -1 - (int)MathF.Floor(-px), -127, 127);
			}
		}
		return d;
	}

	/// <summary>A stable 0..1 value per block of pixels (coarse grain).</summary>
	static double Hash(int bx, int by, int mask, int variant, int t)
	{
		uint h = (uint)(bx * 374761393 + by * 668265263 + mask * 2246822519 + variant * 3266489917 + t * 668265263);
		h = (h ^ (h >> 13)) * 1274126177;
		h ^= h >> 16;
		return h / (double)uint.MaxValue;
	}

	/// <summary>
	/// Square quarters: each quarter of the cell belongs to the terrain of its corner. Rim, shadow and liquid
	/// bands are measured in pixels from the edge, inside the cell.
	/// </summary>
	static byte[] BuildBlocky(TerrainStyle style, int mask, int variant, int t, TerrainEdge e, byte[] tile)
	{
		var inside = new bool[t * t];
		int half = t / 2;
		for (int y = 0; y < t; y++)
			for (int x = 0; x < t; x++)
			{
				int corner = y < half ? (x < half ? TopLeft : TopRight) : (x < half ? BottomLeft : BottomRight);
				inside[y * t + x] = (mask & corner) != 0;
			}
		// Chebyshev distance (in pixels) to the nearest inside and outside pixel: one breadth-first pass each
		int[] DistanceTo(bool target)
		{
			var dist = new int[t * t];
			Array.Fill(dist, int.MaxValue);
			var queue = new Queue<int>();
			for (int i = 0; i < dist.Length; i++)
				if (inside[i] == target)
				{
					dist[i] = 0;
					queue.Enqueue(i);
				}
			while (queue.Count > 0)
			{
				int i = queue.Dequeue(), x = i % t, y = i / t;
				for (int dy = -1; dy <= 1; dy++)
					for (int dx = -1; dx <= 1; dx++)
					{
						int nx = x + dx, ny = y + dy;
						if (nx < 0 || ny < 0 || nx >= t || ny >= t || dist[ny * t + nx] != int.MaxValue)
							continue;
						dist[ny * t + nx] = dist[i] + 1;
						queue.Enqueue(ny * t + nx);
					}
			}
			return dist;
		}
		var toInside = DistanceTo(true);
		var toOutside = DistanceTo(false);
		var rng = new Random(mask * 7919 + variant * 104729 + (int)style * 1299709 + t);
		bool liquid = style == TerrainStyle.Animated; // shore, shallow and deep bands
		bool anyOutside = inside.Any(b => !b);
		float rim = e.RimWidth * t, shadow = e.ShadowWidth * t, shore = e.ShoreWidth * t, shallow = e.ShallowWidth * t;
		for (int y = 0; y < t; y++)
			for (int x = 0; x < t; x++)
			{
				double r = rng.NextDouble();
				int i = y * t + x;
				if (inside[i])
				{
					int toEdge = anyOutside ? toOutside[i] : int.MaxValue;
					tile[i] = !liquid ? Inside
						: toEdge > shallow ? (r < 0.012 * e.Glints ? Glint : Deep)
						: r < 0.006 * e.Glints ? ShallowGlint : Shallow;
					continue;
				}
				int d = toInside[i];
				float band = liquid ? shore : rim;
				tile[i] = d <= band ? (liquid ? Shore : Rim) : d <= band + shadow ? Shadow : Outside;
			}
		return tile;
	}
}
