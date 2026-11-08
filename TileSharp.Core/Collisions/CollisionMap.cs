using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Structures;

namespace TileSharp.Core.Collisions;

/// <summary>
/// A blocking shape in world pixels: a box, a circle (centre and radius) when <see cref="IsCircle"/>, or a polygon
/// when it has <see cref="Points"/> (x0, y0, x1, y1...; the box is their bounds).
/// </summary>
public readonly record struct CollisionShape(bool IsCircle, float X, float Y, float W, float H, string Source, float[]? Points = null)
{
	public bool IsPolygon => Points != null;
	public float Radius => W / 2;
	public float CenterX => X + W / 2;
	public float CenterY => Y + H / 2;
}

/// <summary>
/// Where a map blocks movement, worked out from what's on it, layer by layer from the bottom: solid terrains
/// (water, lava...), tiles with a collision shape (walkable tiles such as bridges clear what's below them),
/// structures (their tiles and terrain) and sprites with one. Kept as a grid of
/// <see cref="Resolution"/> x <see cref="Resolution"/> sub-cells per map cell (a sub-cell blocks when its
/// centre is inside something solid), plus the exact shapes of the sprites.
/// </summary>
public sealed class CollisionMap
{
	/// <summary>Sub-cells per map cell along each axis (1, 2 or 4...).</summary>
	public int Resolution { get; }
	/// <summary>The map's cell size in pixels.</summary>
	public int CellSize { get; }
	/// <summary>First cell of the area covered (0, 0 for a whole map).</summary>
	public int CellX { get; }
	public int CellY { get; }
	/// <summary>Grid size in sub-cells.</summary>
	public int Width { get; }
	public int Height { get; }
	public bool[] Solid { get; }
	/// <summary>The exact shapes of sprites (boxes and circles), in world pixels.</summary>
	public List<CollisionShape> Shapes { get; } = new();

	/// <summary>Size of a sub-cell in pixels.</summary>
	public float Step => CellSize / (float)Resolution;

	CollisionMap(int resolution, int cellSize, int cellX, int cellY, int cellsWide, int cellsHigh)
	{
		Resolution = resolution;
		CellSize = cellSize;
		CellX = cellX;
		CellY = cellY;
		Width = cellsWide * resolution;
		Height = cellsHigh * resolution;
		Solid = new bool[Width * Height];
	}

	public bool this[int x, int y] => x >= 0 && y >= 0 && x < Width && y < Height && Solid[y * Width + x];

	public int SolidCount => Solid.Count(b => b);

	/// <summary>Builds the whole map's collision.</summary>
	public static CollisionMap Build(MapDocument map, Project project, IMapAssets assets, int resolution = 2) =>
		Build(map, project, assets, resolution, 0, 0, map.Width, map.Height);

	/// <summary>
	/// Builds the collision of an area of cells (any cells on wrapping axes: they wrap). Used for the whole map when
	/// exporting, and for just the visible part when the editor shows collision.
	/// </summary>
	public static CollisionMap Build(MapDocument map, Project project, IMapAssets assets, int resolution, int cellX, int cellY, int cellsWide, int cellsHigh)
	{
		resolution = Math.Clamp(resolution, 1, 8);
		assets = ProjectAssets.For(assets, project);
		var cm = new CollisionMap(resolution, map.TileSize, cellX, cellY, Math.Max(0, cellsWide), Math.Max(0, cellsHigh));
		var library = StructureLibrary.For(project);
		foreach (var layer in map.Layers)
			switch (layer)
			{
				case TerrainLayer t when project.TerrainSet(t.TerrainSetId) is { IsCellBased: true } set && set.Terrains.Any(d => d.Solid):
					cm.AddCellTerrain(map, set, (x, y) => map.GetCorner(t, x, y));
					break;
				case TerrainLayer t when project.TerrainSet(t.TerrainSetId) is { } set && set.Terrains.Any(d => d.Solid):
					cm.AddTerrain(map, set, (x, y) => map.GetCorner(t, x, y), 0, 0, null);
					break;
				case TileLayer tl:
					cm.AddTiles(map, project, assets, tl);
					break;
				case StructureLayer sl:
					foreach (var p in sl.Placements)
						if (library.Find(p.StructureId) is { } s)
							cm.AddStructure(map, project, assets, s, p);
					break;
				case ObjectLayer ol:
					cm.AddSprites(map, project, assets, ol);
					break;
			}
		return cm;
	}

	// ---------------------------------------------------------------- marking

	/// <summary>Sub-cell index for a world point (wrapping on wrapping axes), or -1 outside the area.</summary>
	int IndexAt(MapDocument map, double wx, double wy)
	{
		double step = Step;
		int sx = (int)Math.Floor(wx / step) - CellX * Resolution, sy = (int)Math.Floor(wy / step) - CellY * Resolution;
		int pw = map.Width * Resolution, ph = map.Height * Resolution;
		if (map.WrapX && (sx < 0 || sx >= Width))
			sx = Wrapped(sx, pw, Width);
		if (map.WrapY && (sy < 0 || sy >= Height))
			sy = Wrapped(sy, ph, Height);
		return sx >= 0 && sy >= 0 && sx < Width && sy < Height ? sy * Width + sx : -1;
	}

	/// <summary>A sub-cell column of the area for a column that may be a map-width away (wrapping).</summary>
	static int Wrapped(int s, int period, int size)
	{
		int m = ((s % period) + period) % period;
		return m < size ? m : m - period >= 0 && m - period < size ? m - period : -1;
	}

	/// <summary>
	/// Marks the sub-cells whose centres lie inside a world-space box (or the circle in it). A shape too small to
	/// cover any centre (a thin post at a coarse resolution) still marks the sub-cell under its own centre.
	/// </summary>
	void Mark(MapDocument map, double x, double y, double w, double h, bool circle, bool value = true)
	{
		if (w <= 0 || h <= 0)
			return;
		bool any = false;
		double step = Step;
		double cx = x + w / 2, cy = y + h / 2, r = Math.Min(w, h) / 2;
		int sx0 = (int)Math.Floor(x / step - 0.5), sx1 = (int)Math.Ceiling((x + w) / step - 0.5);
		int sy0 = (int)Math.Floor(y / step - 0.5), sy1 = (int)Math.Ceiling((y + h) / step - 0.5);
		for (int sy = sy0; sy <= sy1; sy++)
			for (int sx = sx0; sx <= sx1; sx++)
			{
				double px = (sx + 0.5) * step, py = (sy + 0.5) * step;
				bool inside = circle
					? (px - cx) * (px - cx) + (py - cy) * (py - cy) <= r * r
					: px >= x && px < x + w && py >= y && py < y + h;
				if (!inside)
					continue;
				any = true;
				if (IndexAt(map, px, py) is var i and >= 0)
					Solid[i] = value;
			}
		if (!any && IndexAt(map, cx, cy) is var c and >= 0)
			Solid[c] = value;
	}

	/// <summary>Marks the sub-cells whose centres lie inside a world-space polygon (turned shapes).</summary>
	void MarkPolygon(MapDocument map, IReadOnlyList<(double x, double y)> pts, bool value = true)
	{
		if (pts.Count < 3)
			return;
		double step = Step;
		double x0 = pts.Min(p => p.x), x1 = pts.Max(p => p.x), y0 = pts.Min(p => p.y), y1 = pts.Max(p => p.y);
		var local = pts.Select(p => new System.Numerics.Vector2((float)p.x, (float)p.y)).ToList();
		bool any = false;
		for (int sy = (int)Math.Floor(y0 / step - 0.5); sy <= (int)Math.Ceiling(y1 / step - 0.5); sy++)
			for (int sx = (int)Math.Floor(x0 / step - 0.5); sx <= (int)Math.Ceiling(x1 / step - 0.5); sx++)
			{
				double px = (sx + 0.5) * step, py = (sy + 0.5) * step;
				if (!ObjectEditing.Inside(local, px, py))
					continue;
				any = true;
				if (IndexAt(map, px, py) is var i and >= 0)
					Solid[i] = value;
			}
		if (!any && IndexAt(map, (x0 + x1) / 2, (y0 + y1) / 2) is var c and >= 0)
			Solid[c] = value;
	}

	/// <summary>The area in cells, grown by <paramref name="margin"/> (for things that reach in from outside).</summary>
	bool Near(MapDocument map, int cx, int cy, int margin)
	{
		int x0 = CellX - margin, y0 = CellY - margin, x1 = CellX + Width / Resolution + margin, y1 = CellY + Height / Resolution + margin;
		bool InX(int x) => x >= x0 && x < x1;
		bool InY(int y) => y >= y0 && y < y1;
		bool okX = InX(cx) || (map.WrapX && (InX(cx - map.Width) || InX(cx + map.Width)));
		bool okY = InY(cy) || (map.WrapY && (InY(cy - map.Height) || InY(cy + map.Height)));
		return okX && okY;
	}

	// ---------------------------------------------------------------- sources

	/// <summary>
	/// Corner terrain: a sub-cell blocks where the solid terrains' share of its cell's corners, blended
	/// across the cell like the terrain drawing does, is at least half.
	/// </summary>
	void AddTerrain(MapDocument map, TerrainSet set, Func<int, int, byte> corner, int originX, int originY, (int w, int h)? size)
	{
		bool SolidAt(int x, int y)
		{
			byte v = corner(x, y);
			return v > 0 && v <= set.Terrains.Count && set.Terrains[v - 1].Solid;
		}
		int r = Resolution;
		int cells = size?.w ?? Width / r, rows = size?.h ?? Height / r;
		int baseX = size == null ? CellX : originX, baseY = size == null ? CellY : originY;
		for (int cy = 0; cy < rows; cy++)
			for (int cx = 0; cx < cells; cx++)
			{
				// in structures the corners are the structure's own; on maps, the map's (wrapping)
				int mx = size == null ? baseX + cx : cx, my = size == null ? baseY + cy : cy;
				if (size == null && !map.HasCell(mx, my))
					continue;
				float tl = SolidAt(mx, my) ? 1 : 0, tr = SolidAt(mx + 1, my) ? 1 : 0, bl = SolidAt(mx, my + 1) ? 1 : 0, br = SolidAt(mx + 1, my + 1) ? 1 : 0;
				if (tl + tr + bl + br == 0)
					continue;
				for (int sy = 0; sy < r; sy++)
					for (int sx = 0; sx < r; sx++)
					{
						float u = (sx + 0.5f) / r, v = (sy + 0.5f) / r;
						float f = tl * (1 - u) * (1 - v) + tr * u * (1 - v) + bl * (1 - u) * v + br * u * v;
						if (f < 0.5f)
							continue;
						double px = ((size == null ? mx : baseX + cx) + u) * CellSize, py = ((size == null ? my : baseY + cy) + v) * CellSize;
						if (IndexAt(map, px, py) is var i and >= 0)
							Solid[i] = true;
					}
			}
	}

	/// <summary>Edge and blob terrain: a cell of a solid terrain blocks all of it.</summary>
	void AddCellTerrain(MapDocument map, TerrainSet set, Func<int, int, byte> cell)
	{
		int cells = Width / Resolution, rows = Height / Resolution;
		for (int cy = 0; cy < rows; cy++)
			for (int cx = 0; cx < cells; cx++)
			{
				int mx = CellX + cx, my = CellY + cy;
				if (!map.HasCell(mx, my) || cell(mx, my) is var v && (v == 0 || v > set.Terrains.Count || !set.Terrains[v - 1].Solid))
					continue;
				Mark(map, mx * CellSize, my * CellSize, CellSize, CellSize, false);
			}
	}

	void AddTiles(MapDocument map, Project project, IMapAssets assets, TileLayer layer)
	{
		var sets = layer.Tilesets.Select(id => project.Tileset(id)).ToArray();
		if (sets.All(s => s == null || (s.Collisions.Count == 0 && !s.IsCollection)))
			return;
		int ts = map.TileSize;
		// big tiles reach up and to the right of their cell, so look a little beyond the area
		int x0 = CellX - 4, y0 = CellY - 1, x1 = CellX + Width / Resolution, y1 = CellY + Height / Resolution + 4;
		for (int cy = y0; cy < y1; cy++)
			for (int cx = x0; cx < x1; cx++)
			{
				if (!map.TryCellIndex(cx, cy, out int i) || layer.Cells[i] is var cell && cell == 0)
					continue;
				int si = TileLayer.SetOf(cell);
				if (si < 0 || si >= sets.Length || sets[si] is not { } set)
					continue;
				MarkTile(map, project, assets, set, cell, cx, cy);
			}
	}

	void AddStructure(MapDocument map, Project project, IMapAssets assets, Structure s, Placement p)
	{
		if (!Near(map, p.X, p.Y, s.Width + s.Height + 4))
			return;
		int ts = map.TileSize;
		if (s.TerrainSetId != null && project.TerrainSet(s.TerrainSetId) is { } set && set.Terrains.Any(d => d.Solid))
			AddTerrain(map, set, s.Corner, p.X, p.Y, (s.Width, s.Height));
		for (int y = 0; y < s.Height; y++)
			for (int x = 0; x < s.Width; x++)
			{
				uint cell = s[x, y];
				if (s.TilesetOf(cell) is { } tsId && project.Tileset(tsId) is { } tileset)
					MarkTile(map, project, assets, tileset, cell, p.X + x, p.Y + y);
			}
	}

	/// <summary>
	/// Marks one shape of a tile or sprite, its points taken to world pixels by <paramref name="toWorld"/>. Boxes stay
	/// boxes while <paramref name="keepsAxes"/> (flips and quarter turns); turned ones become polygons. Circles are
	/// scaled by <paramref name="scale"/>. Returns the shape in world pixels, for the exact shapes list.
	/// </summary>
	CollisionShape? MarkShape(MapDocument map, TileShape part, Func<double, double, (double x, double y)> toWorld, bool keepsAxes, double scale,
		bool value, string source)
	{
		switch (part.Kind)
		{
			case ShapeKind.Circle:
			{
				var (cx, cy) = toWorld(part.X + part.W / 2.0, part.Y + part.H / 2.0);
				double r = Math.Min(part.W, part.H) / 2.0 * scale;
				Mark(map, cx - r, cy - r, 2 * r, 2 * r, true, value);
				return new CollisionShape(true, (float)(cx - r), (float)(cy - r), (float)(2 * r), (float)(2 * r), source);
			}
			case ShapeKind.Box when keepsAxes:
			{
				var a = toWorld(part.X, part.Y);
				var b = toWorld(part.X + part.W, part.Y + part.H);
				double x = Math.Min(a.x, b.x), y = Math.Min(a.y, b.y), w = Math.Abs(b.x - a.x), h = Math.Abs(b.y - a.y);
				Mark(map, x, y, w, h, false, value);
				return new CollisionShape(false, (float)x, (float)y, (float)w, (float)h, source);
			}
			default:
			{
				var pts = part.Outline().Select(p => toWorld(p.X, p.Y)).ToList();
				if (pts.Count < 3)
					return null;
				MarkPolygon(map, pts, value);
				double x0 = pts.Min(p => p.x), y0 = pts.Min(p => p.y);
				return new CollisionShape(false, (float)x0, (float)y0, (float)(pts.Max(p => p.x) - x0), (float)(pts.Max(p => p.y) - y0), source,
					pts.SelectMany(p => new[] { (float)p.x, (float)p.y }).ToArray());
			}
		}
	}

	/// <summary>
	/// What a tile in a cell blocks (or clears), anchored bottom-left like the drawing; flipped and turned tiles flip and
	/// turn their shapes. Image library tiles block like their sprites, measured on one frame.
	/// </summary>
	void MarkTile(MapDocument map, Project project, IMapAssets assets, Tileset set, uint cell, int cx, int cy)
	{
		int id = TileLayer.TileOf(cell);
		var c = project.TileCollision(set, id);
		if (!c.Blocks && !c.Clears)
			return;
		var (tw, th) = set.IsCollection
			? set.Source(id, assets) is { } src ? (src.Width, src.Height) : (map.TileSize, map.TileSize)
			: (set.TileWidth, set.TileHeight);
		double left = cx * map.TileSize, top = (cy + 1) * map.TileSize - th;
		bool diagonal = (cell & TileLayer.FlipD) != 0, flipX = (cell & TileLayer.FlipX) != 0, flipY = (cell & TileLayer.FlipY) != 0;
		// across the diagonal first, as drawn, then the flips
		int w = diagonal ? th : tw, h = diagonal ? tw : th;
		(double, double) ToWorld(double x, double y)
		{
			if (diagonal)
				(x, y) = (y, x);
			if (flipX)
				x = w - x;
			if (flipY)
				y = h - y;
			return (left + x, top + y);
		}
		foreach (var part in c.Parts(tw, th))
			MarkShape(map, part, ToWorld, true, 1, !c.Clears, "");
	}

	/// <summary>What an image object blocks, measured on its own image: a sprite's shape, or its tile's.</summary>
	static (Collision c, double w, double h)? ObjectCollision(MapObject o, Project project, IMapAssets assets, int ts)
	{
		if (o.Kind == ObjectKind.Sprite)
		{
			if (project.SpriteCollision(o.Sprite) is not { Blocks: true } c)
				return null;
			var (w, h) = project.SpriteSize(o.Sprite!, p => assets.Image(p) is { } img ? (img.Width, img.Height) : (ts, ts));
			return (c, w, h);
		}
		if (o.Kind != ObjectKind.Tile || project.Tileset(o.Tileset) is not { } set || project.TileCollision(set, o.Tile) is not { Blocks: true } tc)
			return null;
		var size = set.IsCollection && set.Source(o.Tile, assets) is { } src ? (src.Width, src.Height) : (set.TileWidth, set.TileHeight);
		return (tc, size.Item1, size.Item2);
	}

	void AddSprites(MapDocument map, Project project, IMapAssets assets, ObjectLayer layer)
	{
		int ts = map.TileSize;
		foreach (var o in layer.Objects)
		{
			if (!o.IsImage || !Near(map, (int)Math.Floor(o.X / ts), (int)Math.Floor(o.Y / ts), 16)
			    || ObjectCollision(o, project, assets, ts) is not var (c, sw, sh))
				continue;
			// drawn size (tile objects can be stretched) over the image's own size
			double w = o.Kind == ObjectKind.Tile ? o.Width : sw, h = o.Kind == ObjectKind.Tile ? o.Height : sh;
			double kx = w / Math.Max(1, sw), ky = h / Math.Max(1, sh);
			// images stand on their bottom centre; flipped ones flip their shape, turned ones turn it round the anchor
			(double, double) ToWorld(double x, double y)
			{
				x *= kx;
				y *= ky;
				if (o.Flip)
					x = w - x;
				var (lx, ly) = o.Rotation != 0 ? ObjectEditing.FromLocal(o, -w / 2 + x, -h + y) : (-w / 2 + x, -h + y);
				return (o.X + lx, o.Y + ly);
			}
			var source = o.Sprite ?? $"{o.Tileset}:{o.Tile}";
			foreach (var part in c.Parts((int)sw, (int)sh))
				if (MarkShape(map, part, ToWorld, o.Rotation == 0, Math.Min(kx, ky), true, source) is { } shape)
					Shapes.Add(shape);
		}
	}

	// ---------------------------------------------------------------- output

	/// <summary>
	/// The solid sub-cells merged into as few rectangles as possible (greedy: widest runs, then grown downwards),
	/// in sub-cells relative to the area. Physics engines want these rather than thousands of squares.
	/// </summary>
	public List<(int x, int y, int w, int h)> Rects()
	{
		var used = new bool[Solid.Length];
		var rects = new List<(int, int, int, int)>();
		for (int y = 0; y < Height; y++)
			for (int x = 0; x < Width; x++)
			{
				int i = y * Width + x;
				if (!Solid[i] || used[i])
					continue;
				int w = 1;
				while (x + w < Width && Solid[i + w] && !used[i + w])
					w++;
				int h = 1;
				while (y + h < Height && RowFree(x, y + h, w))
					h++;
				for (int yy = y; yy < y + h; yy++)
					for (int xx = x; xx < x + w; xx++)
						used[yy * Width + xx] = true;
				rects.Add((x, y, w, h));
			}
		return rects;

		bool RowFree(int x, int y, int w)
		{
			for (int xx = x; xx < x + w; xx++)
				if (!Solid[y * Width + xx] || used[y * Width + xx])
					return false;
			return true;
		}
	}

	/// <summary>The merged rectangles in world pixels.</summary>
	public List<(float x, float y, float w, float h)> WorldRects()
	{
		float step = Step;
		float ox = CellX * CellSize, oy = CellY * CellSize;
		return Rects().Select(r => (ox + r.x * step, oy + r.y * step, r.w * step, r.h * step)).ToList();
	}
}
