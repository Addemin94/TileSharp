using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.Core.Rendering;

/// <summary>
/// Draws corner-based terrain: each cell blends the terrains on its four corners. Used by terrain layers
/// and by anything else holding a corner grid (e.g. the terrain part of structures).
/// </summary>
public static class TerrainPainter
{
	/// <summary>
	/// Paints cells (cx0..cx1, cy0..cy1) of a corner grid into <paramref name="dst"/>, whose top-left is world pixel
	/// (worldX, worldY). Cell (0, 0) of the grid starts at world pixel (originX, originY).
	/// </summary>
	/// <param name="corner">Terrain value at a corner: 0 = none, n = <c>set.Terrains[n - 1]</c>.</param>
	/// <param name="hasCell">Whether a cell exists (cells outside are left alone).</param>
	/// <param name="variantCell">Maps a cell to the coordinates its look is seeded from (so repeated copies match).</param>
	/// <param name="periodX">Textures are sampled at world coordinates modulo this (the map width on wrapping maps), or 0.</param>
	/// <param name="time">Animation clock (ms): waves drift, glints twinkle and animated textures play.</param>
	/// <param name="animated">Told about every animation drawn (the waves, a texture's frames) and its frame.</param>
	/// <param name="staticTiles">Use the set's static tiles (false: everything automatic, e.g. for baking).</param>
	public static void Paint(Image32 dst, int worldX, int worldY, TerrainSet set, IMapAssets assets, int tileSize,
		int cx0, int cy0, int cx1, int cy1,
		Func<int, int, byte> corner, Func<int, int, bool> hasCell, Func<int, int, (int x, int y)> variantCell,
		int originX, int originY, int periodX, int periodY, long time = 0, Action<object, int>? animated = null,
		bool staticTiles = true)
	{
		if (set.Terrains.Count == 0)
			return;
		var tiles = staticTiles && set.Tiles.Count > 0 ? set.Tiles : null;
		int frame = WaveAnimation.Instance.FrameAt(time);
		bool drewWaves = false;
		var textures = set.Terrains.Select(t => t.Texture != null ? assets.Image(t.Texture) : null).ToArray();
		// the part of each texture to show now: the whole image, or the current frame of an animated one
		var areas = new (int x, int y, int w, int h)[set.Terrains.Count];
		var drewFrames = new bool[set.Terrains.Count];
		for (int i = 0; i < areas.Length; i++)
			if (textures[i] is { } tex)
				areas[i] = FramesOf(set.Terrains[i], assets) is { } frames ? frames.FrameAreaAt(time, tex.Width, tex.Height) : (0, 0, tex.Width, tex.Height);
		Span<byte> present = stackalloc byte[4];
		Span<byte> corners = stackalloc byte[4];
		for (int cy = cy0; cy <= cy1; cy++)
		{
			for (int cx = cx0; cx <= cx1; cx++)
			{
				if (!hasCell(cx, cy))
					continue;
				byte tl = corner(cx, cy), tr = corner(cx + 1, cy), br = corner(cx + 1, cy + 1), bl = corner(cx, cy + 1);
				corners[0] = tl;
				corners[1] = tr;
				corners[2] = br;
				corners[3] = bl;
				int n = 0;
				foreach (var t in corners)
					if (t != 0 && t <= set.Terrains.Count && present[..n].IndexOf(t) < 0)
						present[n++] = t;
				if (n == 0)
					continue;
				// drawing order: priority, then the set's order (later over earlier)
				for (int a = 1; a < n; a++)
					for (int b = a; b > 0 && DrawsAfter(set, present[b - 1], present[b]); b--)
						(present[b - 1], present[b]) = (present[b], present[b - 1]);
				var (vx, vy) = variantCell(cx, cy);
				int cellX = originX + cx * tileSize, cellY = originY + cy * tileSize;
				// with every corner painted, the lowest terrain fills the cell and the others blend over it
				bool covered = tl != 0 && tr != 0 && br != 0 && bl != 0;
				// a static tile for exactly these corners replaces the whole cell
				if (tiles != null && covered && tiles.TryGetValue(new TerrainCorners(tl, tr, br, bl), out var whole) && whole.Count > 0
				    && DrawStatic(dst, worldX, worldY, cellX, cellY, tileSize, set.TileSize, assets, Pick(whole, vx, vy, 0), time, animated))
					continue;
				for (int k = 0; k < n; k++)
				{
					byte t = present[k];
					int mask = k == 0 && covered ? MaskTiles.Full
						: (tl == t ? MaskTiles.TopLeft : 0) | (tr == t ? MaskTiles.TopRight : 0)
						| (br == t ? MaskTiles.BottomRight : 0) | (bl == t ? MaskTiles.BottomLeft : 0);
					// a static piece of this terrain for its corners replaces the automatic one
					if (tiles != null && tiles.TryGetValue(TerrainCorners.Of(mask, t, 0), out var piece) && piece.Count > 0
					    && DrawStatic(dst, worldX, worldY, cellX, cellY, tileSize, set.TileSize, assets, Pick(piece, vx, vy, t), time, animated))
						continue;
					var def = set.Terrains[t - 1];
					if (def.SurfaceLook is { } surface)
					{
						// your own drawn layers, in the terrain's edge shape
						DrawSurface(dst, worldX, worldY, cellX, cellY, tileSize, surface, def.Edge, mask, Variant(vx, vy, t), periodX, periodY, time, assets, animated);
						continue;
					}
					bool waves = def.Style == TerrainStyle.Animated && def.Waves;
					drewWaves |= waves;
					drewFrames[t - 1] |= textures[t - 1] != null && FramesOf(def, assets) != null;
					DrawCell(dst, worldX, worldY, cellX, cellY, tileSize,
						def, textures[t - 1], areas[t - 1], Variant(vx, vy, t), mask, periodX, periodY, waves, waves ? frame : 0);
				}
			}
		}
		if (drewWaves)
			animated?.Invoke(WaveAnimation.Instance, frame);
		for (int i = 0; i < drewFrames.Length; i++)
			if (drewFrames[i] && FramesOf(set.Terrains[i], assets) is { } frames)
				animated?.Invoke(frames, frames.FrameAt(time));
	}

	/// <summary>A terrain's texture frames, when its texture is an animated image (more than one frame).</summary>
	static SpriteSheet? FramesOf(TerrainDef def, IMapAssets assets) =>
		def.Texture != null && assets.Animation(def.Texture) is { FrameCount: > 1 } frames ? frames : null;

	/// <summary>
	/// A static tile, scaled to the cell (nearest pixel), blended over what's there. False when its image isn't
	/// loaded (yet, or at all): the cell is drawn automatically instead.
	/// </summary>
	static bool DrawStatic(Image32 dst, int worldX, int worldY, int cellX, int cellY, int ts, int size, IMapAssets assets, TileRef tile,
		long time = 0, Action<object, int>? animated = null)
	{
		if (assets.Image(tile.Image) is not { } img)
			return false;
		// an animated image (e.g. a sheet of tiles with frames side by side): the same tile in the current frame
		if (assets.Animation(tile.Image) is { FrameCount: > 1 } sheet)
		{
			int frame = sheet.FrameAt(time);
			animated?.Invoke(sheet, frame);
			var (fx, fy, _, _) = sheet.FrameRect(frame, img.Width);
			tile = tile with { X = tile.X + fx, Y = tile.Y + fy };
		}
		int x0 = Math.Max(cellX, worldX), x1 = Math.Min(cellX + ts, worldX + dst.Width);
		int y0 = Math.Max(cellY, worldY), y1 = Math.Min(cellY + ts, worldY + dst.Height);
		var sp = img.Pixels;
		for (int wy = y0; wy < y1; wy++)
		{
			int sy = tile.Y + (wy - cellY) * size / ts;
			if (sy < 0 || sy >= img.Height)
				continue;
			int drow = (wy - worldY) * dst.Width - worldX;
			for (int wx = x0; wx < x1; wx++)
			{
				int sx = tile.X + (wx - cellX) * size / ts;
				if (sx < 0 || sx >= img.Width)
					continue;
				int si = (sy * img.Width + sx) * 4;
				if (sp[si + 3] != 0)
					dst.BlendAt((drow + wx) * 4, sp[si], sp[si + 1], sp[si + 2], sp[si + 3]);
			}
		}
		return true;
	}

	/// <summary>
	/// A cell of a terrain drawn with a surface: each visible layer, bottom to top, where the pixel's distance from
	/// the terrain's edge is in the layer's range. Repeated layers tile at world coordinates (drifting with their
	/// speed); scattered ones put copies of their image at random spots, each at its own frame.
	/// </summary>
	static void DrawSurface(Image32 dst, int worldX, int worldY, int cellX, int cellY, int ts, Surface surface, TerrainEdge edge,
		int mask, int variant, int periodX, int periodY, long time, IMapAssets assets, Action<object, int>? animated)
	{
		var dist = MaskTiles.Distances(mask, variant, ts, edge);
		int x0 = Math.Max(cellX, worldX), x1 = Math.Min(cellX + ts, worldX + dst.Width);
		int y0 = Math.Max(cellY, worldY), y1 = Math.Min(cellY + ts, worldY + dst.Height);
		for (int li = 0; li < surface.Layers.Count; li++)
		{
			var layer = surface.Layers[li];
			if (!layer.Visible || layer.Opacity <= 0 || layer.Image is not { } path || assets.Image(path) is not { } img)
				continue;
			var sheet = assets.Animation(path) is { FrameCount: > 1 } s ? s : null;
			int frame = sheet?.FrameAt(time) ?? 0;
			if (sheet != null)
				animated?.Invoke(sheet, frame);
			var (ax, ay, fw, fh) = sheet != null ? sheet.FrameAreaAt(time, img.Width, img.Height) : (0, 0, img.Width, img.Height);
			// drifting: whole pixels of shift so far
			int shiftX = 0, shiftY = 0;
			if (layer.Layout == SurfaceLayout.Repeat && (layer.SpeedX != 0 || layer.SpeedY != 0))
			{
				var clock = MotionClock.For(layer);
				animated?.Invoke(clock, clock.FrameAt(time));
				shiftX = (int)Math.Floor(layer.SpeedX * time / 1000.0);
				shiftY = (int)Math.Floor(layer.SpeedY * time / 1000.0);
			}
			int grid = Math.Max(fw, fh) * 2;
			byte opacity = (byte)Math.Clamp(layer.Opacity * 255, 0, 255);
			var sp = img.Pixels;
			for (int wy = y0; wy < y1; wy++)
			{
				int row = (wy - cellY) * ts - cellX;
				int drow = (wy - worldY) * dst.Width - worldX;
				int py = periodY > 0 ? Image32.Mod(wy, periodY) : wy;
				for (int wx = x0; wx < x1; wx++)
				{
					int d = dist[row + wx];
					if (d < layer.From || d > layer.To)
						continue;
					int px = periodX > 0 ? Image32.Mod(wx, periodX) : wx;
					int sx, sy;
					if (layer.Layout == SurfaceLayout.Repeat)
					{
						sx = ax + Image32.Mod(px - shiftX, fw);
						sy = ay + Image32.Mod(py - shiftY, fh);
					}
					else
					{
						// one spot per grid square; a copy there (or not), at a random place inside it
						int gx = (int)Math.Floor(px / (double)grid), gy = (int)Math.Floor(py / (double)grid);
						uint h = CellHash(gx, gy, (byte)(li * 31 + 7));
						if ((h & 0xFFFF) / 65536.0 >= layer.Density)
							continue;
						int ox = (int)((h >> 16) % (uint)(grid - fw + 1)), oy = (int)((h >> 8) % (uint)(grid - fh + 1));
						int lx = px - gx * grid - ox, ly = py - gy * grid - oy;
						if (lx < 0 || ly < 0 || lx >= fw || ly >= fh)
							continue;
						int fx = 0, fy = 0;
						if (sheet != null)
						{
							// each copy runs a few frames apart from the others
							(fx, fy, _, _) = sheet.FrameRect((frame + (int)(h >> 24)) % sheet.FrameCount, img.Width);
						}
						sx = fx + lx;
						sy = fy + ly;
					}
					if (sx < 0 || sy < 0 || sx >= img.Width || sy >= img.Height)
						continue;
					int si = (sy * img.Width + sx) * 4;
					byte a = sp[si + 3];
					if (a == 0)
						continue;
					dst.BlendAt((drow + wx) * 4, sp[si], sp[si + 1], sp[si + 2], opacity == 255 ? a : (byte)(a * opacity / 255));
				}
			}
		}
	}

	/// <summary>
	/// Edge and blob sets: each cell holds one terrain (<paramref name="cell"/>) and shows the tile for which of its
	/// neighbours hold the same terrain. A pattern without tiles shows the terrain's middle tile, or its look.
	/// </summary>
	public static void PaintCells(Image32 dst, int worldX, int worldY, TerrainSet set, IMapAssets assets, int tileSize,
		int cx0, int cy0, int cx1, int cy1,
		Func<int, int, byte> cell, Func<int, int, bool> hasCell, Func<int, int, (int x, int y)> variantCell,
		int originX, int originY, int periodX, int periodY, long time = 0, Action<object, int>? animated = null)
	{
		for (int cy = cy0; cy <= cy1; cy++)
			for (int cx = cx0; cx <= cx1; cx++)
			{
				if (!hasCell(cx, cy) || cell(cx, cy) is var t && (t == 0 || t > set.Terrains.Count))
					continue;
				var (vx, vy) = variantCell(cx, cy);
				int cellX = originX + cx * tileSize, cellY = originY + cy * tileSize;
				var tiles = set.CellTilesOrFallback(t, CellPattern.MaskAt(cx, cy, t, cell, hasCell));
				if (tiles.Count > 0 && DrawStatic(dst, worldX, worldY, cellX, cellY, tileSize, set.TileSize, assets,
					    tiles.Count == 1 ? tiles[0] : tiles[(int)(CellHash(vx, vy, (byte)(t + 101)) % (uint)tiles.Count)], time, animated))
					continue;
				// no tile for it (yet): the terrain's look fills the cell
				int x = cx, y = cy;
				Paint(dst, worldX, worldY, set, assets, tileSize, x, y, x, y, (_, _) => t, hasCell, variantCell,
					originX, originY, periodX, periodY, time, animated, staticTiles: false);
			}
	}

	/// <summary>The clock of a drifting surface layer: a new frame for every pixel it moves.</summary>
	sealed class MotionClock(SurfaceLayer layer) : IFrameClock
	{
		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SurfaceLayer, MotionClock> Clocks = new();
		public static MotionClock For(SurfaceLayer layer) => Clocks.GetValue(layer, l => new MotionClock(l));

		public int FrameAt(long timeMs) =>
			(int)(Math.Floor(layer.SpeedX * timeMs / 1000.0) * 7919 + Math.Floor(layer.SpeedY * timeMs / 1000.0));
	}

	/// <summary>One of a pattern's static tiles, the same one for a cell every time.</summary>
	static TileRef Pick(List<TileRef> tiles, int x, int y, byte terrain) =>
		tiles.Count == 1 ? tiles[0] : tiles[(int)(CellHash(x, y, (byte)(terrain + 101)) % (uint)tiles.Count)];

	/// <summary>
	/// One cell with the given corners, the way maps draw it (0 corners stay transparent): for overviews and for
	/// baking automatic tiles into images.
	/// </summary>
	public static Image32 RenderCell(TerrainSet set, TerrainCorners corners, int tileSize, IMapAssets assets,
		bool staticTiles = true, long time = 0)
	{
		var img = new Image32(tileSize, tileSize);
		Paint(img, 0, 0, set, assets, tileSize, 0, 0, 0, 0,
			(x, y) => (x, y) switch { (0, 0) => corners.TL, (1, 0) => corners.TR, (1, 1) => corners.BR, _ => corners.BL },
			(_, _) => true, (_, _) => (0, 0), 0, 0, 0, 0, time, null, staticTiles);
		return img;
	}

	/// <summary>
	/// The 16 corner patterns of <paramref name="upper"/> against <paramref name="lower"/> (0: transparent, so
	/// the pieces of upper) as a 4 × 4 sheet in <see cref="TerrainSheet.Layout"/>.
	/// </summary>
	public static Image32 RenderSheet(TerrainSet set, byte upper, byte lower, int tileSize, IMapAssets assets, bool staticTiles = true)
	{
		var sheet = new Image32(tileSize * TerrainSheet.Columns, tileSize * TerrainSheet.Columns);
		for (int slot = 0; slot < TerrainSheet.Layout.Length; slot++)
		{
			var cell = RenderCell(set, TerrainCorners.Of(TerrainSheet.Layout[slot], upper, lower), tileSize, assets, staticTiles);
			sheet.DrawImage(cell, slot % TerrainSheet.Columns * tileSize, slot / TerrainSheet.Columns * tileSize);
		}
		return sheet;
	}

	/// <summary>Whether terrain <paramref name="a"/> is drawn after (over) <paramref name="b"/>.</summary>
	static bool DrawsAfter(TerrainSet set, byte a, byte b)
	{
		int pa = set.Terrains[a - 1].Priority, pb = set.Terrains[b - 1].Priority;
		return pa != pb ? pa > pb : a > b;
	}

	/// <param name="area">The part of the texture to repeat: all of it, or the current frame.</param>
	static void DrawCell(Image32 dst, int worldX, int worldY, int cellX, int cellY, int ts, TerrainDef def, Image32? tex,
		(int x, int y, int w, int h) area, int variant, int mask, int periodX, int periodY, bool waves, int frame)
	{
		var tile = MaskTiles.Get(def.Style, mask, variant, ts, def.Edge);
		byte shadowAlpha = (byte)Math.Clamp(def.Edge.ShadowOpacity * 255, 0, 255);
		int x0 = Math.Max(cellX, worldX), x1 = Math.Min(cellX + ts, worldX + dst.Width);
		int y0 = Math.Max(cellY, worldY), y1 = Math.Min(cellY + ts, worldY + dst.Height);
		bool liquid = def.Style == TerrainStyle.Animated;
		var tp = tex?.Pixels;
		for (int wy = y0; wy < y1; wy++)
		{
			int row = (wy - cellY) * ts - cellX;
			int drow = (wy - worldY) * dst.Width - worldX;
			// texture row and column, sampled at world coordinates so neighbouring cells and wrapped copies match
			int trow = tex != null ? (area.y + Image32.Mod(periodY > 0 ? Image32.Mod(wy, periodY) : wy, area.h)) * tex.Width : 0;
			int tx = tex != null ? Image32.Mod(periodX > 0 ? Image32.Mod(x0, periodX) : x0, area.w) : 0;
			for (int wx = x0; wx < x1; wx++, tx++)
			{
				if (tex != null && tx >= area.w)
					tx = 0;
				byte code = tile[row + wx];
				if (code == MaskTiles.Outside)
					continue;
				int di = (drow + wx) * 4;
				if (code == MaskTiles.Shadow)
				{
					dst.BlendAt(di, 24, 20, 37, shadowAlpha);
					continue;
				}
				if (liquid)
				{
					// the texture (its current frame) is the body; without one, the deep colour
					Rgba? texel = null;
					if (tp != null)
					{
						int si = (trow + area.x + tx) * 4;
						texel = new Rgba(tp[si], tp[si + 1], tp[si + 2], tp[si + 3]);
					}
					// wrapped coordinates, so copies of a wrapping map twinkle in step
					var c = AnimatedColor(def, code, periodX > 0 ? Image32.Mod(wx, periodX) : wx, periodY > 0 ? Image32.Mod(wy, periodY) : wy, ts,
						waves, frame, texel);
					dst.BlendAt(di, c.R, c.G, c.B, c.A);
				}
				else if (code == MaskTiles.Rim)
				{
					if (def.Rim is { } rim)
						dst.BlendAt(di, rim.R, rim.G, rim.B, rim.A);
				}
				else if (tp != null)
				{
					int si = (trow + area.x + tx) * 4;
					dst.BlendAt(di, tp[si], tp[si + 1], tp[si + 2], tp[si + 3]);
				}
				else
					dst.BlendAt(di, def.Color.R, def.Color.G, def.Color.B, def.Color.A);
			}
		}
	}

	/// <summary>
	/// A pixel of an animated terrain at a frame of <see cref="WaveAnimation"/>. Two layers of little wave strokes
	/// drift across it (one sideways, one diagonally) and glints twinkle. Each layer is a pattern one tile in size
	/// that moves exactly one tile per loop, so cells, wrapped maps and structures all line up. With a texture,
	/// the texture is the deep body and the shallows are it tinted towards the shallow colour.
	/// </summary>
	static Rgba AnimatedColor(TerrainDef def, byte code, int wx, int wy, int ts, bool waves, int frame, Rgba? texel)
	{
		if (code == MaskTiles.Shore)
			return def.Shore;
		bool deep = code is MaskTiles.Deep or MaskTiles.Glint;
		var deepColor = texel ?? def.Deep;
		var shallowColor = texel is { } tc ? Mix(tc, def.Shallow, 0.5) with { A = tc.A } : def.Shallow;
		if (code is MaskTiles.Glint or MaskTiles.ShallowGlint)
		{
			// each glint shows for a few frames of the loop, starting at its own time
			uint h = (uint)(wx * 374761393 + wy * 668265263);
			h = (h ^ (h >> 13)) * 1274126177;
			if ((int)(((h >> 8) + (uint)frame) % WaveAnimation.Frames) < 3)
				return def.Glint;
		}
		if (!waves)
			return deep ? deepColor : shallowColor;
		var (near, far) = WavePatterns(ts);
		int shift = frame * ts / WaveAnimation.Frames;
		bool a = near[Image32.Mod(wy, ts) * ts + Image32.Mod(wx - shift, ts)];
		bool b = far[Image32.Mod(wy - shift, ts) * ts + Image32.Mod(wx + shift, ts)];
		if (deep)
			return a ? Mix(deepColor, def.Shallow, 0.6) : b ? Mix(deepColor, def.Shallow, 0.32) : deepColor;
		return a ? Mix(shallowColor, def.Glint, 0.5) : b ? Mix(shallowColor, def.Glint, 0.3) : shallowColor;
	}

	static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (bool[] near, bool[] far)> WaveCache = new();

	/// <summary>The two wave-stroke patterns for a tile size: little arcs (a dash with its ends a pixel lower).</summary>
	static (bool[] near, bool[] far) WavePatterns(int ts) => WaveCache.GetOrAdd(ts, t =>
	{
		bool[] Pattern(params (double u, double v, double length)[] strokes)
		{
			var m = new bool[t * t];
			foreach (var (u, v, length) in strokes)
			{
				int cx = (int)(u * t), cy = (int)(v * t), n = Math.Max(2, (int)(length * t));
				for (int i = 0; i < n; i++)
				{
					int y = 0 < i && i < n - 1 ? cy : cy + 1;
					m[Image32.Mod(y, t) * t + Image32.Mod(cx + i, t)] = true;
				}
			}
			return m;
		}
		return (Pattern((0.1, 0.15, 0.35), (0.55, 0.6, 0.3)), Pattern((0.6, 0.05, 0.2), (0.15, 0.55, 0.25), (0.8, 0.85, 0.18)));
	});

	static Rgba Mix(Rgba a, Rgba b, double t) => new(
		(byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t), (byte)(a.A + (b.A - a.A) * t));

	/// <summary>Stable per-cell variant so the same cell always looks the same.</summary>
	static int Variant(int x, int y, byte terrain) => (int)(CellHash(x, y, terrain) % MaskTiles.Variants);

	static uint CellHash(int x, int y, byte terrain)
	{
		uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(terrain * 83492791);
		h ^= h >> 13;
		h *= 0x5bd1e995;
		h ^= h >> 15;
		return h;
	}
}
