namespace TileSharp.Core.Editing;

/// <summary>Random placement helpers for scattering sprites: natural-looking, evenly spaced, never stacked.</summary>
public static class Scatter
{
	/// <summary>
	/// Up to <paramref name="count"/> random points in a circle that keep <paramref name="spacing"/> from each
	/// other and from <paramref name="existing"/>. Gives up on a point after a few tries, so crowded areas stay as they are.
	/// </summary>
	public static List<(double x, double y)> InCircle(Random rng, double cx, double cy, double radius, int count, double spacing,
		IReadOnlyList<(double x, double y)> existing)
	{
		var placed = new List<(double x, double y)>();
		for (int i = 0; i < count; i++)
			for (int attempt = 0; attempt < 12; attempt++)
			{
				// uniform over the disc
				double r = radius * Math.Sqrt(rng.NextDouble()), a = rng.NextDouble() * Math.PI * 2;
				var p = (cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
				if (Clear(p, spacing, existing) && Clear(p, spacing, placed))
				{
					placed.Add(p);
					break;
				}
			}
		return placed;
	}

	/// <summary>
	/// Evenly spread random points filling a rectangle (Poisson-disc sampling: no two closer than
	/// <paramref name="spacing"/>), keeping clear of <paramref name="existing"/>. Each survives with
	/// probability <paramref name="density"/> (0..1), which thins the cover out.
	/// </summary>
	public static List<(double x, double y)> InRect(Random rng, double x0, double y0, double w, double h, double spacing, double density,
		IReadOnlyList<(double x, double y)> existing)
	{
		var result = new List<(double x, double y)>();
		if (w <= 0 || h <= 0)
			return result;
		spacing = Math.Max(2, spacing);
		// Bridson's algorithm on a background grid of cells holding at most one sample each
		double cell = spacing / Math.Sqrt(2);
		int gw = (int)Math.Ceiling(w / cell), gh = (int)Math.Ceiling(h / cell);
		if ((long)gw * gh > 4_000_000)
			return result;
		var grid = new int[gw * gh];
		Array.Fill(grid, -1);
		var samples = new List<(double x, double y)>();
		var active = new List<int>();

		void Add((double x, double y) p)
		{
			grid[(int)((p.y - y0) / cell) * gw + (int)((p.x - x0) / cell)] = samples.Count;
			active.Add(samples.Count);
			samples.Add(p);
		}

		bool Fits((double x, double y) p)
		{
			if (p.x < x0 || p.y < y0 || p.x >= x0 + w || p.y >= y0 + h)
				return false;
			int gx = (int)((p.x - x0) / cell), gy = (int)((p.y - y0) / cell);
			for (int y = Math.Max(0, gy - 2); y <= Math.Min(gh - 1, gy + 2); y++)
				for (int x = Math.Max(0, gx - 2); x <= Math.Min(gw - 1, gx + 2); x++)
					if (grid[y * gw + x] is var s and >= 0 && Dist2(samples[s], p) < spacing * spacing)
						return false;
			return true;
		}

		Add((x0 + rng.NextDouble() * w, y0 + rng.NextDouble() * h));
		while (active.Count > 0)
		{
			int ai = rng.Next(active.Count);
			var from = samples[active[ai]];
			bool found = false;
			for (int k = 0; k < 24; k++)
			{
				double r = spacing * (1 + rng.NextDouble()), a = rng.NextDouble() * Math.PI * 2;
				var p = (from.x + Math.Cos(a) * r, from.y + Math.Sin(a) * r);
				if (Fits(p))
				{
					Add(p);
					found = true;
					break;
				}
			}
			if (!found)
				active.RemoveAt(ai);
		}
		foreach (var p in samples)
			if (rng.NextDouble() < density && Clear(p, spacing, existing))
				result.Add(p);
		return result;
	}

	/// <summary>Points from (x0, y0) to (x1, y1), <paramref name="spacing"/> apart, starting at the first end.</summary>
	public static List<(double x, double y)> AlongLine(double x0, double y0, double x1, double y1, double spacing)
	{
		double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
		int n = spacing <= 0 ? 0 : (int)Math.Floor(len / spacing + 1e-6);
		var list = new List<(double, double)>(n + 1);
		for (int i = 0; i <= n; i++)
		{
			double t = len == 0 ? 0 : i * spacing / len;
			list.Add((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t));
		}
		return list;
	}

	static bool Clear((double x, double y) p, double spacing, IReadOnlyList<(double x, double y)> others)
	{
		if (spacing <= 0)
			return true;
		double s2 = spacing * spacing;
		foreach (var o in others)
			if (Dist2(o, p) < s2)
				return false;
		return true;
	}

	static double Dist2((double x, double y) a, (double x, double y) b) => (a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y);
}
