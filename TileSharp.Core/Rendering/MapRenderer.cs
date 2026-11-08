using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.Core.Rendering;

/// <summary>Images a map refers to (textures, tilesets, image layers, sprites), by project-relative path.</summary>
public interface IMapAssets
{
	/// <summary>The decoded image, or null when it is missing or not loaded (yet).</summary>
	Image32? Image(string path);

	/// <summary>An image's animation (its frames and their timing), or null for a still image.</summary>
	SpriteSheet? Animation(string path) => null;
}

/// <summary>Assets plus the project's animations (each image's sidecar).</summary>
internal sealed class ProjectAssets(IMapAssets inner, Project project) : IMapAssets
{
	/// <summary>Assets that know the project's animations (unchanged when they already do).</summary>
	public static IMapAssets For(IMapAssets assets, Project project) => assets is ProjectAssets ? assets : new ProjectAssets(assets, project);

	public Image32? Image(string path) => inner.Image(path);
	public SpriteSheet? Animation(string path) => project.SpriteSheet(path) ?? inner.Animation(path);
}

/// <summary>A simple in-memory <see cref="IMapAssets"/>.</summary>
public sealed class AssetCache : IMapAssets
{
	readonly Dictionary<string, Image32?> _images = new();

	public Image32? Image(string path) => _images.GetValueOrDefault(Normalize(path));
	public bool Contains(string path) => _images.ContainsKey(Normalize(path));
	public void Set(string path, Image32? image) => _images[Normalize(path)] = image;
	/// <summary>Where animations come from (e.g. a project's <see cref="Project.SpriteSheet"/>).</summary>
	public Func<string, SpriteSheet?>? Animations { get; set; }
	public SpriteSheet? Animation(string path) => Animations?.Invoke(path);
	public void Remove(string path) => _images.Remove(Normalize(path));
	public void Clear() => _images.Clear();

	public static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
}

public sealed class RenderOptions
{
	public static readonly RenderOptions Default = new();

	/// <summary>Draw sprite objects (y-sorted, on top of the layers below their object layer).</summary>
	public bool IncludeObjects { get; init; }
	/// <summary>Extra filter on top of layer visibility (null = all visible layers).</summary>
	public Func<Layer, bool>? Layers { get; init; }
	/// <summary>
	/// Draw the layers as they are: hidden ones too, without opacity, offset or tint (for exports that store those
	/// separately, like Tiled's baked image layers).
	/// </summary>
	public bool Plain { get; init; }
	/// <summary>An extra opacity for each layer (the editor fades all but the current layer when highlighting it).</summary>
	public Func<Layer, float>? Fade { get; init; }
	/// <summary>Sprite objects to leave out (e.g. one the editor is dragging and draws live).</summary>
	public Func<MapObject, bool>? SkipObject { get; init; }
	/// <summary>Animation clock in milliseconds: animated tiles and sprite sheets show the frame for this time.</summary>
	public long Time { get; init; }
	/// <summary>
	/// Called for every animation drawn (a <see cref="TileAnimation"/> or a <see cref="SpriteSheet"/>) with the
	/// frame index used, so callers know when a rendered area goes out of date. May be called from several threads.
	/// </summary>
	public Action<object, int>? Animated { get; init; }
}

/// <summary>
/// Renders a map's layers into an image. Used for the editor's on-screen chunks and for exports,
/// so what you see in the editor is exactly what gets exported. Wrapping axes render seamlessly at
/// any world coordinate, including far outside the map; hard edges leave the outside transparent.
/// Rendering only reads the map, so several areas can be rendered in parallel (as long as nobody
/// edits the map meanwhile).
/// </summary>
public sealed class MapRenderer(MapDocument map, Project project, IMapAssets mapAssets)
{
	// the project's animations come with the images: animated terrain textures, tiles and sprites
	readonly IMapAssets assets = ProjectAssets.For(mapAssets, project);

	[ThreadStatic] static Image32? _scratch;

	/// <summary>Renders the area whose top-left is world pixel (worldX, worldY) into <paramref name="dst"/> (which is cleared first).</summary>
	public void Render(Image32 dst, int worldX, int worldY, RenderOptions? options = null)
	{
		options ??= RenderOptions.Default;
		dst.Clear();
		foreach (var layer in map.Layers)
		{
			// groups draw nothing themselves: their visibility, opacity, offset and tint are in their layers' totals
			if (layer is GroupLayer || options.Layers?.Invoke(layer) == false)
				continue;
			if (options.Plain)
			{
				RenderLayer(layer, dst, worldX, worldY, options);
				continue;
			}
			if (!layer.IsShown)
				continue;
			float opacity = layer.TotalOpacity * (options.Fade?.Invoke(layer) ?? 1f);
			if (opacity <= 0)
				continue;
			var (ox, oy) = Plugins.Registry.For(layer).DrawsOffset ? (0, 0) : layer.TotalOffset;
			var tint = layer.TotalTint;
			if (opacity >= 1 && tint == null)
			{
				RenderLayer(layer, dst, worldX - ox, worldY - oy, options);
				continue;
			}
			if (_scratch == null || _scratch.Width != dst.Width || _scratch.Height != dst.Height)
				_scratch = new Image32(dst.Width, dst.Height);
			else
				_scratch.Clear();
			RenderLayer(layer, _scratch, worldX - ox, worldY - oy, options);
			if (tint is { } t)
				_scratch.Multiply(t);
			dst.Composite(_scratch, opacity);
		}
	}

	/// <summary>
	/// The overview: one pixel per cell, (cellX, cellY) at the top-left of <paramref name="dst"/> (cleared first).
	/// Terrains show their average colour, tiles and sprites theirs; cheap enough for maps of millions of cells.
	/// </summary>
	public void RenderOverview(Image32 dst, int cellX, int cellY)
	{
		dst.Clear();
		foreach (var layer in map.Layers)
		{
			if (layer is GroupLayer || !layer.IsShown || layer.TotalOpacity <= 0)
				continue;
			var type = Plugins.Registry.For(layer);
			// offsets to the nearest cell
			var (ox, oy) = type.DrawsOffset ? (0, 0) : layer.TotalOffset;
			int ts = Math.Max(1, map.TileSize);
			type.RenderOverview(layer, new Plugins.OverviewContext
			{
				Map = map, Project = project, Assets = assets, Target = dst, CellX = cellX - (int)Math.Round((double)ox / ts), CellY = cellY - (int)Math.Round((double)oy / ts),
				Opacity = layer.TotalOpacity, Tint = layer.TotalTint, Renderer = this,
			});
		}
	}

	/// <summary>The whole map's overview.</summary>
	public Image32 RenderOverview()
	{
		var img = new Image32(map.Width, map.Height);
		RenderOverview(img, 0, 0);
		return img;
	}

	readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int, int, int, int), Rgba> _averages = new();

	/// <summary>Average colour of part of an image (alpha: how much of it is covered); cached per image region.</summary>
	internal Rgba Average(string path, int x, int y, int w, int h)
	{
		if (assets.Image(path) is not { } img)
			return Rgba.Transparent;
		return _averages.GetOrAdd((path, x, y, w, h), _ =>
		{
			long r = 0, g = 0, b = 0, a = 0, n = 0;
			for (int j = Math.Max(0, y); j < Math.Min(img.Height, y + h); j++)
				for (int i = Math.Max(0, x); i < Math.Min(img.Width, x + w); i++)
				{
					int k = (j * img.Width + i) * 4;
					int pa = img.Pixels[k + 3];
					r += img.Pixels[k] * pa;
					g += img.Pixels[k + 1] * pa;
					b += img.Pixels[k + 2] * pa;
					a += pa;
					n++;
				}
			return a == 0 || n == 0 ? Rgba.Transparent : new Rgba((byte)(r / a), (byte)(g / a), (byte)(b / a), (byte)(a / n));
		});
	}

	/// <summary>Forgets cached average colours (an image changed).</summary>
	public void ForgetAverages() => _averages.Clear();

	/// <summary>Renders the whole map (map pixels 0..size).</summary>
	public Image32 RenderMap(RenderOptions? options = null)
	{
		var img = new Image32(map.PixelWidth, map.PixelHeight);
		Render(img, 0, 0, options);
		return img;
	}

	void RenderLayer(Layer layer, Image32 dst, int worldX, int worldY, RenderOptions options)
	{
		Plugins.Registry.For(layer).Render(layer, new Plugins.LayerRenderContext
		{
			Map = map, Project = project, Assets = assets, Target = dst, WorldX = worldX, WorldY = worldY, Options = options, Renderer = this,
		});
	}

	// ---------------- terrain ----------------

	internal void RenderTerrain(TerrainLayer layer, Image32 dst, int worldX, int worldY, RenderOptions? options = null)
	{
		options ??= RenderOptions.Default;
		if (project.TerrainSet(layer.TerrainSetId) is not { Terrains.Count: > 0 } set)
			return;
		int ts = map.TileSize;
		if (set.IsCellBased)
		{
			// a cell's terrain is kept on its top-left corner
			TerrainPainter.PaintCells(dst, worldX, worldY, set, assets, ts,
				FloorDiv(worldX, ts), FloorDiv(worldY, ts), FloorDiv(worldX + dst.Width - 1, ts), FloorDiv(worldY + dst.Height - 1, ts),
				(x, y) => map.GetCorner(layer, x, y), map.HasCell,
				(x, y) => (map.WrapX ? Image32.Mod(x, map.Width) : x, map.WrapY ? Image32.Mod(y, map.Height) : y),
				0, 0, map.PixelWidth, map.PixelHeight, options.Time, options.Animated);
			return;
		}
		TerrainPainter.Paint(dst, worldX, worldY, set, assets, ts,
			FloorDiv(worldX, ts), FloorDiv(worldY, ts), FloorDiv(worldX + dst.Width - 1, ts), FloorDiv(worldY + dst.Height - 1, ts),
			(x, y) => map.GetCorner(layer, x, y), map.HasCell,
			(x, y) => (map.WrapX ? Image32.Mod(x, map.Width) : x, map.WrapY ? Image32.Mod(y, map.Height) : y),
			0, 0, map.PixelWidth, map.PixelHeight, options.Time, options.Animated);
	}

	// ---------------- tiles ----------------

	internal void RenderTiles(TileLayer layer, Image32 dst, int worldX, int worldY, RenderOptions options)
	{
		var sets = layer.Tilesets.Select(id => project.Tileset(id)).ToArray();
		int ts = map.TileSize;
		// tiles larger than a cell hang up and to the right of it (anchored bottom-left, as in Tiled)
		var sizes = sets.OfType<Tileset>().Select(s => MaxTileSize(s)).ToList();
		int extraW = sizes.Select(s => s.w - ts).DefaultIfEmpty(0).Max();
		int extraH = sizes.Select(s => s.h - ts).DefaultIfEmpty(0).Max();
		int cx0 = FloorDiv(worldX - Math.Max(0, extraW), ts), cy0 = FloorDiv(worldY, ts);
		int cx1 = FloorDiv(worldX + dst.Width - 1, ts), cy1 = FloorDiv(worldY + dst.Height - 1 + Math.Max(0, extraH), ts);
		for (int cy = cy0; cy <= cy1; cy++)
			for (int cx = cx0; cx <= cx1; cx++)
			{
				uint cell = map.GetTile(layer, cx, cy);
				if (cell == 0)
					continue;
				int si = TileLayer.SetOf(cell);
				if (si < 0 || si >= sets.Length || sets[si] is not { } set
				    || set.Source(TileLayer.TileOf(cell), assets, options.Time, options.Animated) is not { } src || assets.Image(src.Image) is not { } img)
					continue;
				dst.DrawRegion(img, src.X, src.Y, src.Width, src.Height,
					cx * ts - worldX, (cy + 1) * ts - src.Height - worldY,
					(cell & TileLayer.FlipX) != 0, (cell & TileLayer.FlipY) != 0, (cell & TileLayer.FlipD) != 0);
			}
	}

	/// <summary>The largest tile of a tileset: its tile size, or an image library's biggest image (or frame).</summary>
	internal (int w, int h) MaxTileSize(Tileset set)
	{
		if (set.Library is not { } lib)
			return (set.TileWidth, set.TileHeight);
		int w = 0, h = 0;
		for (int id = 0; id < lib.Tiles.Count; id++)
			if (set.Source(id, assets) is { } src)
			{
				w = Math.Max(w, src.Width);
				h = Math.Max(h, src.Height);
			}
		return (w, h);
	}

	// ---------------- images ----------------

	internal void RenderImage(ImageLayer layer, Image32 dst, int worldX, int worldY)
	{
		if (layer.Image == null || assets.Image(layer.Image) is not { } img)
			return;
		int pw = map.PixelWidth, ph = map.PixelHeight;
		var (ox, oy) = layer.TotalOffset;
		var sp = img.Pixels;
		for (int y = 0; y < dst.Height; y++)
		{
			int wy = worldY + y;
			if (!map.WrapY && (wy < 0 || wy >= ph))
				continue;
			int iy = (map.WrapY ? Image32.Mod(wy, ph) : wy) - oy;
			if (layer.RepeatY)
				iy = Image32.Mod(iy, img.Height);
			else if (iy < 0 || iy >= img.Height)
				continue;
			int srow = iy * img.Width, drow = y * dst.Width;
			for (int x = 0; x < dst.Width; x++)
			{
				int wx = worldX + x;
				if (!map.WrapX && (wx < 0 || wx >= pw))
					continue;
				int ix = (map.WrapX ? Image32.Mod(wx, pw) : wx) - ox;
				if (layer.RepeatX)
					ix = Image32.Mod(ix, img.Width);
				else if (ix < 0 || ix >= img.Width)
					continue;
				int si = (srow + ix) * 4;
				dst.BlendAt((drow + x) * 4, sp[si], sp[si + 1], sp[si + 2], sp[si + 3]);
			}
		}
	}

	// ---------------- objects ----------------

	/// <summary>
	/// What an image object (a sprite or a tile object) shows at a time: the image, the part of it (a sheet's
	/// frame, a tile or a block of tiles) and the size it's drawn at. Null when it has none (yet).
	/// </summary>
	public static (string image, (int x, int y, int w, int h) src, (double w, double h) size)? ImageSource(
		MapObject o, Project project, IMapAssets assets, long time, Action<object, int>? animated = null)
	{
		if (o.Kind == ObjectKind.Sprite)
		{
			if (o.Sprite == null || assets.Image(o.Sprite) is not { } img)
				return null;
			var src = (x: 0, y: 0, w: img.Width, h: img.Height);
			if ((project.SpriteSheet(o.Sprite) ?? assets.Animation(o.Sprite)) is { FrameCount: > 0 } sheet)
			{
				int frame = sheet.FrameAt(time);
				if (sheet.FrameCount > 1)
					animated?.Invoke(sheet, frame);
				src = sheet.FrameRect(frame, img.Width);
			}
			return (o.Sprite, src, (src.w, src.h));
		}
		if (o.Kind != ObjectKind.Tile || project.Tileset(o.Tileset) is not { } set)
			return null;
		if (o.TilesWide == 1 && o.TilesHigh == 1 || set.IsCollection)
		{
			// one tile (animated ones play)
			if (set.Source(o.Tile, assets, time, animated) is not { } one)
				return null;
			return (one.Image, (one.X, one.Y, one.Width, one.Height), (o.Width, o.Height));
		}
		if (assets.Image(set.Image) is not { } atlas)
			return null;
		var (bx, by) = set.TilePosition(o.Tile, atlas.Width);
		// a block of tiles: from the top-left tile's corner across the block (spacing included)
		int bw = o.TilesWide * set.TileWidth + (o.TilesWide - 1) * set.Spacing, bh = o.TilesHigh * set.TileHeight + (o.TilesHigh - 1) * set.Spacing;
		return (set.Image, (bx, by, bw, bh), (o.Width, o.Height));
	}

	internal void RenderObjects(ObjectLayer layer, Image32 dst, int worldX, int worldY, RenderOptions options)
	{
		int pw = map.PixelWidth, ph = map.PixelHeight;
		// find the sprites and tiles touching the target area first, then draw just those back to front
		var hits = new List<(MapObject o, int index, Image32 img, (int x, int y, int w, int h) src, double w, double h, int kx0, int kx1, int ky0, int ky1)>();
		// sprites are rarely bigger than this: anything further away can't reach the area (cheap test first, for big maps)
		const int Reach = 512;
		for (int index = 0; index < layer.Objects.Count; index++)
		{
			var o = layer.Objects[index];
			if (!o.IsImage)
				continue;
			if (!map.WrapX && (o.X + Reach < worldX || o.X - Reach > worldX + dst.Width))
				continue;
			if (!map.WrapY && (o.Y + Reach < worldY || o.Y - Reach > worldY + dst.Height))
				continue;
			if (map.WrapX && pw > 2 * Reach + dst.Width && Math.Abs(Image32.Mod((int)o.X - worldX - dst.Width / 2 + pw / 2, pw) - pw / 2) > Reach + dst.Width)
				continue;
			if (map.WrapY && ph > 2 * Reach + dst.Height && Math.Abs(Image32.Mod((int)o.Y - worldY - dst.Height / 2 + ph / 2, ph) - ph / 2) > Reach + dst.Height)
				continue;
			if (options.SkipObject?.Invoke(o) == true
			    || ImageSource(o, project, assets, options.Time, options.Animated) is not { } source || assets.Image(source.image) is not { } img)
				continue;
			var (_, src, (w, h)) = source;
			// the turned box's reach around its anchor, for the copies that touch the area
			double reach = o.Rotation == 0 ? 0 : Math.Sqrt(w * w / 4 + h * h);
			int left = (int)Math.Floor(o.X - (reach > 0 ? reach : w / 2)), top = (int)Math.Floor(o.Y - (reach > 0 ? reach : h));
			int bw = (int)Math.Ceiling(reach > 0 ? 2 * reach : w), bh = (int)Math.Ceiling(reach > 0 ? 2 * reach : h);
			var (kx0, kx1) = map.WrapX ? Copies(left, bw, worldX, dst.Width, pw) : (0, 0);
			var (ky0, ky1) = map.WrapY ? Copies(top, bh, worldY, dst.Height, ph) : (0, 0);
			if (kx0 > kx1 || ky0 > ky1)
				continue;
			if (!map.WrapX && (left + bw <= worldX || left >= worldX + dst.Width))
				continue;
			if (!map.WrapY && (top + bh <= worldY || top >= worldY + dst.Height))
				continue;
			hits.Add((o, index, img, src, w, h, kx0, kx1, ky0, ky1));
		}
		if (layer.DrawOrder == DrawOrder.YSort)
			hits.Sort((a, b) => a.o.Y != b.o.Y ? a.o.Y.CompareTo(b.o.Y) : a.index.CompareTo(b.index));
		foreach (var (o, _, img, src, w, h, kx0, kx1, ky0, ky1) in hits)
			for (int ky = ky0; ky <= ky1; ky++)
				for (int kx = kx0; kx <= kx1; kx++)
				{
					double ax = o.X + kx * pw - worldX, ay = o.Y + ky * ph - worldY;
					if (o.Rotation == 0 && Math.Abs(w - src.w) < 0.01 && Math.Abs(h - src.h) < 0.01)
						dst.DrawRegion(img, src.x, src.y, src.w, src.h, (int)MathF.Round((float)(ax - w / 2)), (int)MathF.Round((float)(ay - h)), o.Flip);
					else
						dst.DrawTransformed(img, src.x, src.y, src.w, src.h, ax, ay, w, h, o.Rotation, o.Flip);
				}
	}

	static (int from, int to) Copies(int start, int size, int viewStart, int viewSize, int period) =>
		(FloorDiv(viewStart - start - size, period) + 1, FloorDiv(viewStart + viewSize - 1 - start, period));

	static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);
}
