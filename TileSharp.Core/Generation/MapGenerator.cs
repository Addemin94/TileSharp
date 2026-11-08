using System.Text;
using System.Text.Json;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Structures;

namespace TileSharp.Core.Generation;

/// <summary>The overall shape of the land.</summary>
public enum LandShape
{
	/// <summary>Noise only.</summary>
	Natural,
	/// <summary>High in the middle, low towards the edges (water all round with a liquid first band).</summary>
	Island,
	/// <summary>Low in the middle: a lake surrounded by land.</summary>
	Lake,
}

/// <summary>Where a rule may put things, relative to what earlier rules made.</summary>
public enum Where
{
	Anywhere,
	NearRoads,
	AwayFromRoads,
	NearStructures,
	AwayFromStructures,
	NearWater,
	AwayFromWater,
}

/// <summary>One terrain of the height map: the lowest band first, each covering a share of the map.</summary>
public sealed record TerrainBand(byte Terrain, double Coverage);

/// <summary>
/// A generation step. Rules run in order after the terrain, each seeing what the earlier ones made
/// (roads connect the structures placed before them, props can keep near roads or away from them...).
/// <c>OnTerrain</c> 0 means any land (anything but liquids).
/// </summary>
public abstract record GenRule;

/// <summary>Places library structures (houses, ruins...): up to <c>Count</c> of them, at least <c>Spacing</c> cells apart.</summary>
public sealed record StructureRule(string StructureId, byte OnTerrain, int Count, int Spacing, Where Where = Where.Anywhere, int Distance = 4) : GenRule;

/// <summary>
/// Paints roads with a terrain. They connect the doors (the cell below the middle of each structure) into one
/// network and can run right across the map. They go round water and buildings, and wander a little.
/// </summary>
public sealed record RoadRule(byte Terrain, int Width = 1, bool ConnectStructures = true, int ThroughRoads = 1, double Wiggle = 0.5) : GenRule;

/// <summary>Scatters sprites (mixed at random) over a terrain, evenly spaced, optionally in clumps (forests).</summary>
public sealed record ScatterRule(IReadOnlyList<string> Sprites, byte OnTerrain, double Density, int Spacing, double Clumping, Where Where = Where.Anywhere, int Distance = 3) : GenRule;

/// <summary>Sprinkles random tiles (variations) over a terrain: flowers, grass tufts, pebbles.</summary>
public sealed record DetailRule(string TilesetId, IReadOnlyList<int> Tiles, byte OnTerrain, double Density, Where Where = Where.Anywhere, int Distance = 3) : GenRule;

public sealed class GeneratorSettings
{
	public string Name { get; set; } = "Generated";
	public int Width { get; set; } = 64;
	public int Height { get; set; } = 48;
	public int TileSize { get; set; } = 16;
	public bool WrapX { get; set; }
	public bool WrapY { get; set; }
	public int Seed { get; set; } = 1;
	public string TerrainSetId { get; set; } = "";
	public LandShape Shape { get; set; } = LandShape.Natural;
	/// <summary>Size of the main features (hills, lakes) in cells.</summary>
	public double FeatureSize { get; set; } = 16;
	/// <summary>Noise octaves: more adds smaller wiggles to the coastlines.</summary>
	public int Detail { get; set; } = 4;
	/// <summary>How strong each finer octave is (0.3 smooth .. 0.7 rugged).</summary>
	public double Roughness { get; set; } = 0.5;
	/// <summary>Passes that remove single stray corners.</summary>
	public int Smoothing { get; set; } = 1;
	public List<TerrainBand> Bands { get; set; } = new();
	public List<GenRule> Rules { get; set; } = new();

	// ---------------------------------------------------------------- saving (kept in the project, so maps can be regenerated)

	public string ToJson()
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms))
		{
			w.WriteStartObject();
			w.WriteString("name", Name);
			w.WriteNumber("width", Width);
			w.WriteNumber("height", Height);
			w.WriteNumber("tileSize", TileSize);
			w.WriteBoolean("wrapX", WrapX);
			w.WriteBoolean("wrapY", WrapY);
			w.WriteNumber("seed", Seed);
			w.WriteString("terrainSet", TerrainSetId);
			w.WriteString("shape", Shape.ToString());
			w.WriteNumber("featureSize", FeatureSize);
			w.WriteNumber("detail", Detail);
			w.WriteNumber("roughness", Roughness);
			w.WriteNumber("smoothing", Smoothing);
			w.WriteStartArray("bands");
			foreach (var b in Bands)
			{
				w.WriteStartObject();
				w.WriteNumber("terrain", b.Terrain);
				w.WriteNumber("coverage", b.Coverage);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteStartArray("rules");
			foreach (var rule in Rules)
			{
				w.WriteStartObject();
				switch (rule)
				{
					case StructureRule s:
						w.WriteString("kind", "structures");
						w.WriteString("structure", s.StructureId);
						w.WriteNumber("onTerrain", s.OnTerrain);
						w.WriteNumber("count", s.Count);
						w.WriteNumber("spacing", s.Spacing);
						w.WriteString("where", s.Where.ToString());
						w.WriteNumber("distance", s.Distance);
						break;
					case RoadRule r:
						w.WriteString("kind", "roads");
						w.WriteNumber("terrain", r.Terrain);
						w.WriteNumber("width", r.Width);
						w.WriteBoolean("connectStructures", r.ConnectStructures);
						w.WriteNumber("throughRoads", r.ThroughRoads);
						w.WriteNumber("wiggle", r.Wiggle);
						break;
					case ScatterRule sc:
						w.WriteString("kind", "sprites");
						w.WriteStartArray("sprites");
						foreach (var p in sc.Sprites)
							w.WriteStringValue(p);
						w.WriteEndArray();
						w.WriteNumber("onTerrain", sc.OnTerrain);
						w.WriteNumber("density", sc.Density);
						w.WriteNumber("spacing", sc.Spacing);
						w.WriteNumber("clumping", sc.Clumping);
						w.WriteString("where", sc.Where.ToString());
						w.WriteNumber("distance", sc.Distance);
						break;
					case DetailRule d:
						w.WriteString("kind", "details");
						w.WriteString("tileset", d.TilesetId);
						w.WriteStartArray("tiles");
						foreach (int t in d.Tiles)
							w.WriteNumberValue(t);
						w.WriteEndArray();
						w.WriteNumber("onTerrain", d.OnTerrain);
						w.WriteNumber("density", d.Density);
						w.WriteString("where", d.Where.ToString());
						w.WriteNumber("distance", d.Distance);
						break;
				}
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return Encoding.UTF8.GetString(ms.ToArray());
	}

	public static GeneratorSettings FromJson(string json)
	{
		using var doc = JsonDocument.Parse(json);
		var r = doc.RootElement;
		string Str(JsonElement e, string k, string d = "") => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : d;
		double Num(JsonElement e, string k, double d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : d;
		bool Bool(JsonElement e, string k, bool d) => e.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : d;
		Where WhereOf(JsonElement e) => Enum.TryParse<Where>(Str(e, "where"), out var w) ? w : Where.Anywhere;
		var s = new GeneratorSettings
		{
			Name = Str(r, "name", "Generated"),
			Width = (int)Num(r, "width", 64),
			Height = (int)Num(r, "height", 48),
			TileSize = (int)Num(r, "tileSize", 16),
			WrapX = Bool(r, "wrapX", false),
			WrapY = Bool(r, "wrapY", false),
			Seed = (int)Num(r, "seed", 1),
			TerrainSetId = Str(r, "terrainSet"),
			Shape = Enum.TryParse<LandShape>(Str(r, "shape"), out var shape) ? shape : LandShape.Natural,
			FeatureSize = Num(r, "featureSize", 16),
			Detail = (int)Num(r, "detail", 4),
			Roughness = Num(r, "roughness", 0.5),
			Smoothing = (int)Num(r, "smoothing", 1),
		};
		if (r.TryGetProperty("bands", out var bands) && bands.ValueKind == JsonValueKind.Array)
			foreach (var b in bands.EnumerateArray())
				s.Bands.Add(new TerrainBand((byte)Num(b, "terrain", 1), Num(b, "coverage", 10)));
		if (r.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array)
			foreach (var e in rules.EnumerateArray())
			{
				GenRule? rule = Str(e, "kind") switch
				{
					"structures" => new StructureRule(Str(e, "structure"), (byte)Num(e, "onTerrain", 0), (int)Num(e, "count", 3), (int)Num(e, "spacing", 4), WhereOf(e), (int)Num(e, "distance", 4)),
					"roads" => new RoadRule((byte)Num(e, "terrain", 2), (int)Num(e, "width", 1), Bool(e, "connectStructures", true), (int)Num(e, "throughRoads", 1), Num(e, "wiggle", 0.5)),
					"sprites" => new ScatterRule(
						e.TryGetProperty("sprites", out var sp) && sp.ValueKind == JsonValueKind.Array ? sp.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : [],
						(byte)Num(e, "onTerrain", 0), Num(e, "density", 0.2), (int)Num(e, "spacing", 14), Num(e, "clumping", 0), WhereOf(e), (int)Num(e, "distance", 3)),
					"details" => new DetailRule(Str(e, "tileset"),
						e.TryGetProperty("tiles", out var ts) && ts.ValueKind == JsonValueKind.Array ? ts.EnumerateArray().Select(x => x.GetInt32()).ToList() : [],
						(byte)Num(e, "onTerrain", 0), Num(e, "density", 0.05), WhereOf(e), (int)Num(e, "distance", 3)),
					_ => null,
				};
				if (rule != null)
					s.Rules.Add(rule);
			}
		return s;
	}
}

/// <summary>
/// Generates a map: a height map from layered gradient noise (tiling seamlessly on wrapping axes),
/// shaped and split into terrain bands by coverage, then the rules in order: structures, roads,
/// sprites and detail tiles. The same settings and seed always give the same map.
/// </summary>
public static class MapGenerator
{
	public const string DataKey = "tilesharp.generator";

	/// <summary>Largest map side, in cells.</summary>
	public const int MaxSize = 4096;

	public static MapDocument Generate(GeneratorSettings s, Project project, CancellationToken cancel = default)
	{
		var map = new MapDocument(Math.Max(1, s.Width), Math.Max(1, s.Height), s.WrapX, s.WrapY) { Name = s.Name, TileSize = Math.Max(1, s.TileSize) };
		var ground = map.NewTerrainLayer("Ground", s.TerrainSetId);
		Array.Copy(Terrain(s, map, cancel), ground.Corners, ground.Corners.Length);
		map.Layers.Add(ground);
		var ctx = new Context(s, map, ground, project.TerrainSet(s.TerrainSetId), project, cancel);
		for (int i = 0; i < s.Rules.Count; i++)
		{
			cancel.ThrowIfCancellationRequested();
			var rng = new Random(s.Seed * 7919 + i * 104729);
			switch (s.Rules[i])
			{
				case StructureRule r:
					ctx.PlaceStructures(r, rng);
					break;
				case RoadRule r:
					ctx.BuildRoads(r, rng, i);
					break;
				case ScatterRule r:
					ctx.ScatterSprites(r, rng, i);
					break;
				case DetailRule r:
					ctx.SprinkleDetails(r, rng);
					break;
			}
		}
		// layer order: ground, details, structures, props
		if (ctx.Details != null)
			map.Layers.Add(ctx.Details);
		if (ctx.Structures != null)
			map.Layers.Add(ctx.Structures);
		if (ctx.Props != null)
		{
			ctx.Props.Objects.Sort((a, b) => a.Y.CompareTo(b.Y)); // drawn back to front
			map.Layers.Add(ctx.Props);
		}
		return map;
	}

	// ---------------------------------------------------------------- terrain

	/// <summary>The terrain corner grid (row-major, the map's corner size).</summary>
	public static byte[] Terrain(GeneratorSettings s, MapDocument map, CancellationToken cancel = default)
	{
		int cw = map.CornersW, ch = map.CornersH;
		var height = HeightMap(s, cw, ch, cancel);
		var corners = new byte[cw * ch];
		var bands = s.Bands.Where(b => b.Coverage > 0).ToList();
		if (bands.Count == 0)
			return corners;

		// coverage -> thresholds by percentile, so "20 % water" really is about a fifth of the map
		// a sample is plenty to find the percentiles, and keeps huge maps quick
		var sorted = height.Length <= 400_000 ? (double[])height.Clone()
			: Enumerable.Range(0, 400_000).Select(i => height[(int)((long)i * height.Length / 400_000)]).ToArray();
		Array.Sort(sorted);
		double total = bands.Sum(b => b.Coverage);
		var limits = new double[bands.Count];
		double cumulative = 0;
		for (int i = 0; i < bands.Count; i++)
		{
			cumulative += bands[i].Coverage / total;
			limits[i] = i == bands.Count - 1 ? double.MaxValue : sorted[Math.Clamp((int)(cumulative * sorted.Length), 0, sorted.Length - 1)];
		}
		Parallel.For(0, ch, y =>
		{
			for (int i = y * cw; i < (y + 1) * cw; i++)
			{
				int b = 0;
				while (b < bands.Count - 1 && height[i] > limits[b])
					b++;
				corners[i] = bands[b].Terrain;
			}
		});
		for (int pass = 0; pass < s.Smoothing; pass++)
			Smooth(corners, cw, ch, s.WrapX, s.WrapY);
		return corners;
	}

	/// <summary>Elevation per corner: fractal noise, then the shape.</summary>
	public static double[] HeightMap(GeneratorSettings s, int cw, int ch, CancellationToken cancel = default)
	{
		var noise = new PeriodicNoise(s.Seed);
		var h = new double[cw * ch];
		var field = new NoiseField(noise, cw, ch, s.WrapX, s.WrapY, Math.Max(1, s.FeatureSize));
		Parallel.For(0, ch, new ParallelOptions { CancellationToken = cancel }, y =>
		{
			for (int x = 0; x < cw; x++)
			{
				double e = field.Fractal(x, y, Math.Clamp(s.Detail, 1, 8), Math.Clamp(s.Roughness, 0.05, 0.95));
				if (s.Shape != LandShape.Natural)
				{
					// distance from the centre: 0 there, 1 at the non-wrapping edges
					double dx = s.WrapX ? 0 : (x / (double)Math.Max(1, cw - 1) - 0.5) * 2, dy = s.WrapY ? 0 : (y / (double)Math.Max(1, ch - 1) - 0.5) * 2;
					if (s.Shape == LandShape.Island)
					{
						// rounded-square falloff that drops steeply near the edges, so the whole coast is the lowest ground
						double d = Math.Min(1, Math.Max(Math.Max(Math.Abs(dx), Math.Abs(dy)), Math.Sqrt(dx * dx + dy * dy) * 0.85));
						e -= 2.5 * SmoothStep(0.55, 1, d);
					}
					else
						e -= 1.5 * (1 - SmoothStep(0, 0.55, Math.Sqrt(dx * dx + dy * dy)));
				}
				h[y * cw + x] = e;
			}
		});
		return h;
	}

	static double SmoothStep(double a, double b, double t)
	{
		t = Math.Clamp((t - a) / (b - a), 0, 1);
		return t * t * (3 - 2 * t);
	}

	/// <summary>Corners that differ from at least three of their four neighbours take the neighbours' most common terrain.</summary>
	static void Smooth(byte[] c, int w, int h, bool wrapX, bool wrapY)
	{
		var src = (byte[])c.Clone();
		Span<byte> n = stackalloc byte[4];
		for (int y = 0; y < h; y++)
			for (int x = 0; x < w; x++)
			{
				int k = 0;
				foreach (var (dx, dy) in Neighbours4)
				{
					int nx = x + dx, ny = y + dy;
					if (wrapX)
						nx = (nx % w + w) % w;
					if (wrapY)
						ny = (ny % h + h) % h;
					if (nx >= 0 && ny >= 0 && nx < w && ny < h)
						n[k++] = src[ny * w + nx];
				}
				byte me = src[y * w + x];
				int same = 0;
				for (int i = 0; i < k; i++)
					if (n[i] == me)
						same++;
				if (k < 3 || same > 1)
					continue;
				byte best = me;
				int bestCount = 0;
				for (int i = 0; i < k; i++)
				{
					int count = 0;
					for (int j = 0; j < k; j++)
						if (n[j] == n[i])
							count++;
					if (count > bestCount)
						(best, bestCount) = (n[i], count);
				}
				c[y * w + x] = best;
			}
	}

	static readonly (int dx, int dy)[] Neighbours4 = [(1, 0), (-1, 0), (0, 1), (0, -1)];

	// ---------------------------------------------------------------- defaults

	/// <summary>
	/// Sensible bands for a terrain set: liquids lowest (about a fifth), then the first land terrain as the
	/// bulk of the map, the remaining terrains sharing what's left in the set's order (highest last).
	/// </summary>
	public static List<TerrainBand> DefaultBands(TerrainSet set)
	{
		var bands = new List<TerrainBand>();
		var liquids = set.Terrains.Select((t, i) => (t, v: (byte)(i + 1))).Where(p => p.t.Style == TerrainStyle.Animated).ToList();
		var land = set.Terrains.Select((t, i) => (t, v: (byte)(i + 1))).Where(p => p.t.Style != TerrainStyle.Animated).ToList();
		foreach (var l in liquids)
			bands.Add(new TerrainBand(l.v, 20.0 / liquids.Count));
		if (land.Count > 0)
		{
			bands.Add(new TerrainBand(land[0].v, liquids.Count > 0 ? 55 : 70));
			double rest = (liquids.Count > 0 ? 25 : 30) / Math.Max(1.0, land.Count - 1);
			foreach (var l in land.Skip(1))
				bands.Add(new TerrainBand(l.v, rest));
		}
		return bands;
	}

	/// <summary>A terrain that suits roads: one called path, road, dirt, gravel or cobble; else the second land terrain.</summary>
	public static byte DefaultRoadTerrain(TerrainSet set)
	{
		string[] words = ["road", "path", "dirt", "gravel", "cobble", "sand"];
		for (int i = 0; i < set.Terrains.Count; i++)
			if (words.Any(w => set.Terrains[i].Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
				return (byte)(i + 1);
		var land = set.Terrains.Select((t, i) => (t, i)).Where(p => p.t.Style != TerrainStyle.Animated).ToList();
		return (byte)((land.Count > 1 ? land[1].i : land.Count > 0 ? land[0].i : 0) + 1);
	}

	// ---------------------------------------------------------------- the rules

	/// <summary>What the rules build up: layers, occupied cells, roads and doors.</summary>
	sealed class Context(GeneratorSettings s, MapDocument map, TerrainLayer ground, TerrainSet? set, Project project, CancellationToken cancel)
	{
		readonly int _w = map.Width, _h = map.Height;
		readonly bool[] _occupied = new bool[map.Width * map.Height];
		readonly bool[] _road = new bool[map.Width * map.Height];
		readonly bool[] _structure = new bool[map.Width * map.Height];
		readonly List<(int x, int y)> _doors = new();
		readonly List<(int x, int y, int w, int h)> _placed = new();
		// sprites placed so far, bucketed for spacing checks
		readonly List<(double x, double y, double r)> _sprites = new();
		readonly Dictionary<(int, int), List<int>> _spriteGrid = new();
		const int Bucket = 64;

		public TileLayer? Details;
		public StructureLayer? Structures;
		public ObjectLayer? Props;

		int Index(int x, int y) => Wrap(y, _h, s.WrapY) * _w + Wrap(x, _w, s.WrapX);
		static int Wrap(int v, int n, bool wrap) => wrap ? (v % n + n) % n : v;
		bool Inside(int x, int y) => (s.WrapX || (x >= 0 && x < _w)) && (s.WrapY || (y >= 0 && y < _h));

		bool IsAnimated(byte t) => set != null && t > 0 && t <= set.Terrains.Count && set.Terrains[t - 1].Style == TerrainStyle.Animated;

		/// <summary>All four corners of a cell match (0 = any land), so nothing sits on a shoreline.</summary>
		bool CellIs(int cx, int cy, byte terrain)
		{
			if (!Inside(cx, cy))
				return false;
			for (int dy = 0; dy <= 1; dy++)
				for (int dx = 0; dx <= 1; dx++)
				{
					byte c = map.GetCorner(ground, cx + dx, cy + dy);
					if (terrain == 0 ? c == 0 || IsAnimated(c) : c != terrain)
						return false;
				}
			return true;
		}

		bool CellWet(int cx, int cy)
		{
			for (int dy = 0; dy <= 1; dy++)
				for (int dx = 0; dx <= 1; dx++)
					if (IsAnimated(map.GetCorner(ground, cx + dx, cy + dy)))
						return true;
			return false;
		}

		/// <summary>Cells (Chebyshev) to the nearest cell of a kind, by breadth-first search (wrapping where the map wraps).</summary>
		int[] Distances(Func<int, int, bool> source)
		{
			var dist = new int[_w * _h];
			Array.Fill(dist, int.MaxValue);
			var queue = new Queue<int>();
			for (int y = 0; y < _h; y++)
				for (int x = 0; x < _w; x++)
					if (source(x, y))
					{
						dist[y * _w + x] = 0;
						queue.Enqueue(y * _w + x);
					}
			while (queue.Count > 0)
			{
				int i = queue.Dequeue(), x = i % _w, y = i / _w;
				for (int dy = -1; dy <= 1; dy++)
					for (int dx = -1; dx <= 1; dx++)
					{
						if (!Inside(x + dx, y + dy))
							continue;
						int n = Index(x + dx, y + dy);
						if (dist[n] != int.MaxValue)
							continue;
						dist[n] = dist[i] + 1;
						queue.Enqueue(n);
					}
			}
			return dist;
		}

		/// <summary>A test for a rule's "where", against what exists now.</summary>
		Func<int, int, bool> WhereTest(Where where, int distance)
		{
			if (where == Where.Anywhere)
				return (_, _) => true;
			int[] dist = where switch
			{
				Where.NearRoads or Where.AwayFromRoads => Distances((x, y) => _road[y * _w + x]),
				Where.NearStructures or Where.AwayFromStructures => Distances((x, y) => _structure[y * _w + x]),
				_ => Distances(CellWet),
			};
			bool near = where is Where.NearRoads or Where.NearStructures or Where.NearWater;
			return (x, y) =>
			{
				if (!Inside(x, y))
					return false;
				int d = dist[Index(x, y)];
				return near ? d <= distance : d > distance;
			};
		}

		// ---- structures

		public void PlaceStructures(StructureRule r, Random rng)
		{
			if (StructureLibrary.For(project).Find(r.StructureId) is not { } st)
				return;
			Structures ??= new StructureLayer { Name = "Structures" };
			var where = WhereTest(r.Where, r.Distance);
			int placed = 0;
			for (int attempt = 0; attempt < r.Count * 200 && placed < r.Count; attempt++)
			{
				int x = rng.Next(s.WrapX ? _w : Math.Max(1, _w - st.Width + 1));
				int y = rng.Next(s.WrapY ? _h : Math.Max(1, _h - st.Height));
				if (!Fits(st, x, y, r) || !where(x + st.Width / 2, y + st.Height / 2))
					continue;
				Structures.Placements.Add(new Placement { StructureId = st.Id, X = x, Y = y });
				for (int dy = 0; dy < st.Height; dy++)
					for (int dx = 0; dx < st.Width; dx++)
					{
						int i = Index(x + dx, y + dy);
						_occupied[i] = true;
						_structure[i] = true;
					}
				_placed.Add((x, y, st.Width, st.Height));
				_doors.Add((x + st.Width / 2, y + st.Height));
				placed++;
			}
		}

		bool Fits(Structure st, int x, int y, StructureRule r)
		{
			// the footprint and the door cell in front of it on the right terrain, nothing in the way
			for (int dy = 0; dy <= st.Height; dy++)
				for (int dx = 0; dx < st.Width; dx++)
				{
					int cx = x + dx, cy = y + dy;
					if (!CellIs(cx, cy, r.OnTerrain) || _occupied[Index(cx, cy)])
						return false;
				}
			foreach (var (px, py, pw, ph) in _placed)
			{
				int gapX = Gap(x, st.Width, px, pw, _w, s.WrapX), gapY = Gap(y, st.Height, py, ph, _h, s.WrapY);
				if (Math.Max(gapX, gapY) < r.Spacing)
					return false;
			}
			return true;
		}

		/// <summary>Empty cells between two spans on an axis (0 when they overlap), across the seam on wrapping axes.</summary>
		static int Gap(int a, int aw, int b, int bw, int n, bool wrap)
		{
			int Direct(int a0, int b0) => Math.Max(0, Math.Max(b0 - (a0 + aw), a0 - (b0 + bw)));
			int g = Direct(a, b);
			if (wrap)
				g = Math.Min(g, Math.Min(Direct(a + n, b), Direct(a, b + n)));
			return g;
		}

		// ---- roads

		public void BuildRoads(RoadRule r, Random rng, int ruleIndex)
		{
			// the cost of stepping on each cell: wandering a little by noise; water and buildings very expensive
			var wiggle = new NoiseField(new PeriodicNoise(s.Seed + 31 + ruleIndex), _w, _h, s.WrapX, s.WrapY, 6);
			var cost = new float[_w * _h];
			Parallel.For(0, _h, new ParallelOptions { CancellationToken = cancel }, y =>
			{
				for (int x = 0; x < _w; x++)
				{
					int i = y * _w + x;
					double c = 1 + r.Wiggle * (wiggle.Fractal(x, y, 2, 0.5) + 1);
					cost[i] = (float)(_structure[i] ? 1000 : CellWet(x, y) ? c + 40 : c);
				}
			});
			var network = new HashSet<int>();
			void Lay(List<int> path)
			{
				foreach (int i in path)
				{
					network.Add(i);
					_road[i] = true;
					int x = i % _w, y = i / _w;
					foreach (var (vx, vy) in TerrainEditing.Brush(x, y, Math.Max(0, r.Width - 1)).SelectMany(c => new[] { c, (c.x + 1, c.y), (c.x, c.y + 1), (c.x + 1, c.y + 1) }).Distinct())
						if (map.TryVertexIndex(vx, vy, out int vi))
							ground.Corners[vi] = r.Terrain;
				}
			}

			// through roads: across the map (round the seam on wrapping axes), along a dry row or column
			for (int k = 0; k < Math.Clamp(r.ThroughRoads, 0, 2); k++)
			{
				bool horizontal = k == 0;
				int across = horizontal ? _h : _w;
				int best = Enumerable.Range(0, 8).Select(_ => rng.Next(across / 5, Math.Max(across / 5 + 1, across * 4 / 5)))
					.OrderBy(line => Enumerable.Range(0, horizontal ? _w : _h).Count(t => horizontal ? CellWet(t, line) : CellWet(line, t))).First();
				int len = horizontal ? _w : _h;
				bool wraps = horizontal ? s.WrapX : s.WrapY;
				(int, int) At(int t) => horizontal ? (Wrap(t, _w, true), best) : (best, Wrap(t, _h, true));
				if (wraps)
				{
					// two halves meeting at the seam, so the road continues round the map
					Lay(Search(At(0), At(len / 2), null, cost) ?? []);
					Lay(Search(At(len / 2), At(0), null, cost) ?? []);
				}
				else
					Lay(Search(At(0), At(len - 1), null, cost) ?? []);
			}

			// every door joins the network along the cheapest way
			if (r.ConnectStructures && _doors.Count > 0)
			{
				var doors = _doors.Where(d => Inside(d.x, d.y)).ToList();
				if (network.Count == 0 && doors.Count > 0)
				{
					Lay([Index(doors[0].x, doors[0].y)]);
					doors.RemoveAt(0);
				}
				foreach (var d in doors.OrderBy(d => NearestDistance(network, d)))
				{
					cancel.ThrowIfCancellationRequested();
					Lay(Search(d, null, network, cost) ?? []);
				}
			}
		}

		double NearestDistance(HashSet<int> network, (int x, int y) p) =>
			network.Count == 0 ? 0 : network.Min(i => Math.Abs(i % _w - p.x) + Math.Abs(i / _w - p.y));

		// search state, reused between searches (a stamp marks which entries belong to the current one)
		float[]? _best;
		int[]? _came, _stamp;
		int _search;

		/// <summary>
		/// A* over cells, 8-way, wrapping where the map wraps: to one cell (with a distance heuristic) or to the nearest
		/// cell of a network (Dijkstra). Every step costs at least 1, so the heuristic never overestimates.
		/// </summary>
		List<int>? Search((int x, int y) from, (int x, int y)? to, HashSet<int>? network, float[] cost)
		{
			if (!Inside(from.x, from.y))
				return null;
			int n = _w * _h;
			_best ??= new float[n];
			_came ??= new int[n];
			_stamp ??= new int[n];
			_search++;
			int start = Index(from.x, from.y), goal = to is { } t ? Index(t.x, t.y) : -1;
			double Heuristic(int i)
			{
				if (to is not { } g)
					return 0;
				int dx = Math.Abs(i % _w - g.x), dy = Math.Abs(i / _w - g.y);
				if (s.WrapX)
					dx = Math.Min(dx, _w - dx);
				if (s.WrapY)
					dy = Math.Min(dy, _h - dy);
				return Math.Max(dx, dy) + 0.42 * Math.Min(dx, dy);
			}
			_stamp[start] = _search;
			_best[start] = 0;
			_came[start] = -1;
			var open = new PriorityQueue<int, double>();
			open.Enqueue(start, Heuristic(start));
			int expanded = 0;
			while (open.TryDequeue(out int i, out double priority))
			{
				if (priority - Heuristic(i) > _best[i] + 1e-3)
					continue; // a stale entry
				if (i == goal || (network != null && network.Contains(i)))
				{
					var path = new List<int>();
					for (int p = i; p != -1; p = _came[p])
						path.Add(p);
					return path;
				}
				if ((++expanded & 0xFFFF) == 0)
					cancel.ThrowIfCancellationRequested();
				int x = i % _w, y = i / _w;
				for (int dy = -1; dy <= 1; dy++)
					for (int dx = -1; dx <= 1; dx++)
					{
						if ((dx == 0 && dy == 0) || !Inside(x + dx, y + dy))
							continue;
						int nb = Index(x + dx, y + dy);
						float c = _best[i] + cost[nb] * (dx != 0 && dy != 0 ? 1.42f : 1f);
						if (_stamp[nb] == _search && _best[nb] <= c)
							continue;
						_stamp[nb] = _search;
						_best[nb] = c;
						_came[nb] = i;
						open.Enqueue(nb, c + Heuristic(nb));
					}
			}
			return null;
		}

		// ---- sprites

		public void ScatterSprites(ScatterRule r, Random rng, int ruleIndex)
		{
			if (r.Sprites.Count == 0 || r.Density <= 0)
				return;
			Props ??= new ObjectLayer { Name = "Props" };
			int ts = map.TileSize;
			var where = WhereTest(r.Where, r.Distance);
			var clumps = new NoiseField(new PeriodicNoise(s.Seed + 101 + ruleIndex), _w, _h, s.WrapX, s.WrapY, 6);
			double spacing = Math.Max(4, r.Spacing);
			// one candidate per spacing-sized square, jittered; the spacing check below keeps them apart.
			// Linear in the map's size, so it scales to millions of cells.
			int gx = (int)Math.Ceiling(map.PixelWidth / spacing), gy = (int)Math.Ceiling(map.PixelHeight / spacing);
			for (int j = 0; j < gy; j++)
			for (int k = 0; k < gx; k++)
			{
				if (k == 0 && (j & 63) == 0)
					cancel.ThrowIfCancellationRequested();
				if (rng.NextDouble() >= r.Density)
					continue;
				double fx = (k + rng.NextDouble()) * spacing, fy = (j + rng.NextDouble()) * spacing;
				// whole pixels, as stored, so the cell checked is the cell the sprite stands in
				double x = Math.Min(Math.Round(fx), map.PixelWidth - 1), y = Math.Min(Math.Round(fy), map.PixelHeight - 1);
				int cx = (int)Math.Floor(x / ts), cy = (int)Math.Floor(y / ts);
				// clumping: only where a slow noise is high, so the sprites gather into groves
				if (r.Clumping > 0 && clumps.Fractal(x / ts, y / ts, 2, 0.5) < r.Clumping * 0.6 - 0.1)
					continue;
				if (!CellIs(cx, cy, r.OnTerrain) || _occupied[Index(cx, cy)] || _road[Index(cx, cy)] || !where(cx, cy))
					continue;
				if (Details != null && Details.Cells[Index(cx, cy)] != 0)
					continue;
				if (!SpriteClear(x, y, spacing))
					continue;
				var o = map.NewObject(ObjectKind.Sprite, (float)x, (float)y);
				o.Sprite = r.Sprites[rng.Next(r.Sprites.Count)];
				o.Flip = rng.Next(2) == 0;
				Props.Objects.Add(o);
				_sprites.Add((x, y, spacing));
				var key = ((int)Math.Floor(x / Bucket), (int)Math.Floor(y / Bucket));
				if (!_spriteGrid.TryGetValue(key, out var list))
					_spriteGrid[key] = list = new List<int>();
				list.Add(_sprites.Count - 1);
			}
		}

		bool SpriteClear(double x, double y, double r)
		{
			int bx = (int)Math.Floor(x / Bucket), by = (int)Math.Floor(y / Bucket), reach = (int)Math.Ceiling(r / Bucket);
			for (int j = by - reach; j <= by + reach; j++)
				for (int i = bx - reach; i <= bx + reach; i++)
					if (_spriteGrid.TryGetValue((i, j), out var list))
						foreach (int k in list)
						{
							var p = _sprites[k];
							double need = Math.Min(r, p.r);
							if ((p.x - x) * (p.x - x) + (p.y - y) * (p.y - y) < need * need)
								return false;
						}
			return true;
		}

		// ---- details

		public void SprinkleDetails(DetailRule r, Random rng)
		{
			if (r.Tiles.Count == 0 || r.Density <= 0)
				return;
			Details ??= map.NewTileLayer("Details");
			int local = Details.LocalIndex(r.TilesetId);
			var where = WhereTest(r.Where, r.Distance);
			for (int y = 0; y < _h; y++)
				for (int x = 0; x < _w; x++)
				{
					int i = y * _w + x;
					if (_occupied[i] || _road[i] || Details.Cells[i] != 0 || rng.NextDouble() >= r.Density)
						continue;
					if (CellIs(x, y, r.OnTerrain) && where(x, y))
						Details.Cells[i] = TileLayer.Make(local, r.Tiles[rng.Next(r.Tiles.Count)]);
				}
		}
	}
}

/// <summary>Fractal noise over a grid, in lattice units that make it tile seamlessly along wrapping axes.</summary>
internal sealed class NoiseField
{
	readonly PeriodicNoise _noise;
	readonly double _lx, _ly;
	readonly int _w, _h, _px, _py;

	public NoiseField(PeriodicNoise noise, int w, int h, bool wrapX, bool wrapY, double featureSize)
	{
		_noise = noise;
		_w = Math.Max(1, w);
		_h = Math.Max(1, h);
		// whole lattice cells across wrapping axes, so the pattern repeats exactly
		_lx = wrapX ? Math.Max(1, Math.Round(_w / featureSize)) : _w / featureSize;
		_ly = wrapY ? Math.Max(1, Math.Round(_h / featureSize)) : _h / featureSize;
		_px = wrapX ? (int)_lx : int.MaxValue / 4;
		_py = wrapY ? (int)_ly : int.MaxValue / 4;
	}

	/// <summary>Roughly -1..1.</summary>
	public double Fractal(double x, double y, int octaves, double persistence)
	{
		double u = x * _lx / _w, v = y * _ly / _h, e = 0, amp = 1, norm = 0;
		int f = 1;
		for (int o = 0; o < octaves; o++)
		{
			e += amp * _noise.Sample(u * f, v * f, Mul(_px, f), Mul(_py, f));
			norm += amp;
			amp *= persistence;
			f *= 2;
		}
		return e / norm;
	}

	static int Mul(int period, int f) => period >= int.MaxValue / 8 ? period : period * f;
}

/// <summary>2D gradient noise whose lattice repeats with a given period, so maps can wrap without a seam. Returns roughly -1..1.</summary>
public sealed class PeriodicNoise(int seed)
{
	// 256 evenly spread unit gradients; a lattice point's hash picks one (no trigonometry per sample)
	static readonly double[] Gx = Enumerable.Range(0, 256).Select(i => Math.Cos(i * Math.PI * 2 / 256)).ToArray();
	static readonly double[] Gy = Enumerable.Range(0, 256).Select(i => Math.Sin(i * Math.PI * 2 / 256)).ToArray();

	public double Sample(double x, double y, int periodX, int periodY)
	{
		int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
		double fx = x - x0, fy = y - y0;
		double Dot(int ix, int iy, double dx, double dy)
		{
			int gx = (ix % periodX + periodX) % periodX, gy = (iy % periodY + periodY) % periodY;
			uint h = (uint)(gx * 374761393 + gy * 668265263 + seed * 1442695041);
			h = (h ^ (h >> 13)) * 1274126177;
			h ^= h >> 16;
			int g = (int)(h >> 24);
			return Gx[g] * dx + Gy[g] * dy;
		}
		static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
		double n00 = Dot(x0, y0, fx, fy), n10 = Dot(x0 + 1, y0, fx - 1, fy);
		double n01 = Dot(x0, y0 + 1, fx, fy - 1), n11 = Dot(x0 + 1, y0 + 1, fx - 1, fy - 1);
		double u = Fade(fx), v = Fade(fy);
		double a = n00 + (n10 - n00) * u, b = n01 + (n11 - n01) * u;
		return (a + (b - a) * v) * 1.41421356;
	}
}
