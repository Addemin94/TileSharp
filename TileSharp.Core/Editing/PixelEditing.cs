using TileSharp.Core.Imaging;

namespace TileSharp.Core.Editing;

/// <summary>
/// An image being edited in the pixel editor: a sprite, a tileset or a texture. Tilesets carry their
/// tile grid so tools can work tile by tile (wrapping inside a tile, flipping a tile...).
/// </summary>
public sealed class ImageDocument(Image32 image)
{
	/// <summary>Replaced (not resized in place) by canvas resizes, so commands hold on to the instance they changed.</summary>
	public Image32 Image { get; set; } = image;
	/// <summary>0 when the image has no tile grid.</summary>
	public int TileWidth { get; set; }
	public int TileHeight { get; set; }
	public int Margin { get; set; }
	public int Spacing { get; set; }

	public bool HasTiles => TileWidth > 0 && TileHeight > 0;
	public int Columns => HasTiles ? Math.Max(1, (Image.Width - 2 * Margin + Spacing) / (TileWidth + Spacing)) : 1;
	public int Rows => HasTiles ? Math.Max(1, (Image.Height - 2 * Margin + Spacing) / (TileHeight + Spacing)) : 1;

	/// <summary>Pixel rectangle (x, y, w, h) of a tile; the whole image when there is no grid.</summary>
	public PixelArea TileRect(int column, int row) => HasTiles
		? new PixelArea(Margin + column * (TileWidth + Spacing), Margin + row * (TileHeight + Spacing), TileWidth, TileHeight)
		: new PixelArea(0, 0, Image.Width, Image.Height);

	/// <summary>The tile containing a pixel (clamped to the grid), or (0, 0) without a grid.</summary>
	public (int column, int row) TileAt(int x, int y)
	{
		if (!HasTiles)
			return (0, 0);
		int c = (x - Margin) / (TileWidth + Spacing), r = (y - Margin) / (TileHeight + Spacing);
		return (Math.Clamp(c, 0, Columns - 1), Math.Clamp(r, 0, Rows - 1));
	}
}

/// <summary>A pixel rectangle.</summary>
public readonly record struct PixelArea(int X, int Y, int Width, int Height)
{
	public int Right => X + Width;
	public int Bottom => Y + Height;
	public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;
	public bool IsEmpty => Width <= 0 || Height <= 0;

	public static PixelArea FromCorners(int x0, int y0, int x1, int y1) =>
		new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0) + 1, Math.Abs(y1 - y0) + 1);

	public PixelArea Intersect(PixelArea o)
	{
		int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
		int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
		return r <= x || b <= y ? default : new PixelArea(x, y, r - x, b - y);
	}
}

/// <summary>
/// Pixel changes made during one mouse stroke (or one operation), as a single undo step.
/// Remembers each pixel's original colour the first time it is touched.
/// </summary>
public sealed class PixelStroke(Image32 image, string name = "Draw") : IEditCommand
{
	readonly Dictionary<int, (Rgba before, Rgba after)> _changes = new();

	public string Name { get; } = name;
	public Image32 Image => image;
	public int Count => _changes.Count;

	/// <summary>Bounding box of every pixel this stroke touched (for partial redraws).</summary>
	public PixelArea Bounds { get; private set; }

	/// <summary>Sets a pixel (ignored outside the image). Returns true if it changed.</summary>
	public bool Set(int x, int y, Rgba c)
	{
		if (x < 0 || y < 0 || x >= image.Width || y >= image.Height)
			return false;
		var current = image.Get(x, y);
		if (current == c)
			return false;
		int i = y * image.Width + x;
		_changes[i] = _changes.TryGetValue(i, out var old) ? (old.before, c) : (current, c);
		image.Set(x, y, c);
		Bounds = Bounds.IsEmpty ? new PixelArea(x, y, 1, 1) : PixelArea.FromCorners(
			Math.Min(Bounds.X, x), Math.Min(Bounds.Y, y), Math.Max(Bounds.Right - 1, x), Math.Max(Bounds.Bottom - 1, y));
		return true;
	}

	public void Do()
	{
		foreach (var (i, c) in _changes)
			image.Set(i % image.Width, i / image.Width, c.after);
	}

	public void Undo()
	{
		foreach (var (i, c) in _changes)
			image.Set(i % image.Width, i / image.Width, c.before);
	}
}

/// <summary>Swaps the document's image for another one (canvas resize, whole-image operations).</summary>
public sealed class ReplaceImageCommand(ImageDocument doc, Image32 image, string name) : IEditCommand
{
	Image32? _old;

	public string Name => name;

	public void Do()
	{
		_old = doc.Image;
		doc.Image = image;
	}

	public void Undo() => doc.Image = _old!;
}

public static class PixelEditing
{
	/// <summary>Pixels of a square-ish round brush: size 1 = one pixel, 2 = 2x2, 3 = plus-ish disc...</summary>
	public static IEnumerable<(int x, int y)> Brush(int x, int y, int size)
	{
		if (size <= 1)
		{
			yield return (x, y);
			yield break;
		}
		double r = size / 2.0, c = (size - 1) / 2.0;
		for (int dy = 0; dy < size; dy++)
			for (int dx = 0; dx < size; dx++)
				if (size <= 3 || (dx - c) * (dx - c) + (dy - c) * (dy - c) <= r * r)
					yield return (x - size / 2 + dx, y - size / 2 + dy);
	}

	/// <summary>Bresenham line, both ends included.</summary>
	public static IEnumerable<(int x, int y)> Line(int x0, int y0, int x1, int y1)
	{
		int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
		int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
		int err = dx + dy;
		while (true)
		{
			yield return (x0, y0);
			if (x0 == x1 && y0 == y1)
				yield break;
			int e2 = 2 * err;
			if (e2 >= dy)
			{
				err += dy;
				x0 += sx;
			}
			if (e2 <= dx)
			{
				err += dx;
				y0 += sy;
			}
		}
	}

	public static IEnumerable<(int x, int y)> Rect(PixelArea r, bool filled)
	{
		for (int y = r.Y; y < r.Bottom; y++)
			for (int x = r.X; x < r.Right; x++)
				if (filled || x == r.X || y == r.Y || x == r.Right - 1 || y == r.Bottom - 1)
					yield return (x, y);
	}

	/// <summary>An ellipse inscribed in the rectangle (pixel-centre test; the outline is the inside's border).</summary>
	public static IEnumerable<(int x, int y)> Ellipse(PixelArea r, bool filled)
	{
		double cx = r.X + r.Width / 2.0, cy = r.Y + r.Height / 2.0, rx = r.Width / 2.0, ry = r.Height / 2.0;
		bool Inside(int x, int y)
		{
			if (x < r.X || y < r.Y || x >= r.Right || y >= r.Bottom)
				return false;
			double nx = (x + 0.5 - cx) / rx, ny = (y + 0.5 - cy) / ry;
			return nx * nx + ny * ny <= 1.0001;
		}
		for (int y = r.Y; y < r.Bottom; y++)
			for (int x = r.X; x < r.Right; x++)
				if (Inside(x, y) && (filled || !Inside(x - 1, y) || !Inside(x + 1, y) || !Inside(x, y - 1) || !Inside(x, y + 1)))
					yield return (x, y);
	}

	/// <summary>
	/// Fills the 4-connected area of pixels equal to the one at (x, y), staying inside <paramref name="bounds"/>.
	/// With <paramref name="wrap"/>, the area continues across the bounds' edges (for seamless textures and tiles).
	/// </summary>
	public static int FloodFill(PixelStroke stroke, int x, int y, Rgba color, PixelArea bounds, bool wrap)
	{
		var img = stroke.Image;
		bounds = bounds.Intersect(new PixelArea(0, 0, img.Width, img.Height));
		if (!bounds.Contains(x, y))
			return 0;
		var target = img.Get(x, y);
		if (target == color)
			return 0;
		var seen = new bool[bounds.Width * bounds.Height];
		var queue = new Queue<(int, int)>();
		queue.Enqueue((x, y));
		seen[(y - bounds.Y) * bounds.Width + x - bounds.X] = true;
		int n = 0;
		while (queue.Count > 0)
		{
			var (px, py) = queue.Dequeue();
			stroke.Set(px, py, color);
			n++;
			foreach (var (nx0, ny0) in new[] { (px + 1, py), (px - 1, py), (px, py + 1), (px, py - 1) })
			{
				int nx = nx0, ny = ny0;
				if (wrap)
				{
					nx = bounds.X + Image32.Mod(nx - bounds.X, bounds.Width);
					ny = bounds.Y + Image32.Mod(ny - bounds.Y, bounds.Height);
				}
				else if (!bounds.Contains(nx, ny))
					continue;
				int si = (ny - bounds.Y) * bounds.Width + nx - bounds.X;
				if (seen[si] || img.Get(nx, ny) != target)
					continue;
				seen[si] = true;
				queue.Enqueue((nx, ny));
			}
		}
		return n;
	}

	/// <summary>Replaces every pixel of one colour inside the bounds.</summary>
	public static int ReplaceColor(PixelStroke stroke, Rgba from, Rgba to, PixelArea bounds)
	{
		int n = 0;
		for (int y = bounds.Y; y < bounds.Bottom; y++)
			for (int x = bounds.X; x < bounds.Right; x++)
				if (stroke.Image.Get(x, y) == from && stroke.Set(x, y, to))
					n++;
		return n;
	}

	/// <summary>Mirrors a region in place.</summary>
	public static void Flip(PixelStroke stroke, PixelArea r, bool horizontal)
	{
		var copy = Copy(stroke.Image, r);
		for (int y = 0; y < r.Height; y++)
			for (int x = 0; x < r.Width; x++)
				stroke.Set(r.X + x, r.Y + y, copy.Get(horizontal ? r.Width - 1 - x : x, horizontal ? y : r.Height - 1 - y));
	}

	/// <summary>Rotates a square region a quarter turn clockwise.</summary>
	public static void RotateClockwise(PixelStroke stroke, PixelArea r)
	{
		if (r.Width != r.Height)
			throw new ArgumentException("Only square regions can be rotated in place", nameof(r));
		var copy = Copy(stroke.Image, r);
		int n = r.Width;
		for (int y = 0; y < n; y++)
			for (int x = 0; x < n; x++)
				stroke.Set(r.X + x, r.Y + y, copy.Get(y, n - 1 - x));
	}

	/// <summary>Copies a region into a new image (pixels outside the source come out transparent).</summary>
	public static Image32 Copy(Image32 src, PixelArea r)
	{
		var dst = new Image32(Math.Max(1, r.Width), Math.Max(1, r.Height));
		for (int y = 0; y < r.Height; y++)
			for (int x = 0; x < r.Width; x++)
			{
				int sx = r.X + x, sy = r.Y + y;
				if (sx >= 0 && sy >= 0 && sx < src.Width && sy < src.Height)
					dst.Set(x, y, src.Get(sx, sy));
			}
		return dst;
	}

	/// <summary>Writes an image's pixels (transparent ones too, unless <paramref name="skipTransparent"/>) at (x, y).</summary>
	public static void Paste(PixelStroke stroke, Image32 src, int x, int y, bool skipTransparent = false)
	{
		for (int sy = 0; sy < src.Height; sy++)
			for (int sx = 0; sx < src.Width; sx++)
			{
				var c = src.Get(sx, sy);
				if (!skipTransparent || c.A > 0)
					stroke.Set(x + sx, y + sy, c);
			}
	}

	/// <summary>A new canvas of the given size with the old image placed at (offsetX, offsetY).</summary>
	public static Image32 Resized(Image32 src, int width, int height, int offsetX = 0, int offsetY = 0)
	{
		var dst = new Image32(width, height);
		for (int y = 0; y < src.Height; y++)
		{
			int dy = y + offsetY;
			if (dy < 0 || dy >= height)
				continue;
			for (int x = 0; x < src.Width; x++)
			{
				int dx = x + offsetX;
				if (dx >= 0 && dx < width)
					dst.Set(dx, dy, src.Get(x, y));
			}
		}
		return dst;
	}

	/// <summary>Distinct opaque-ish colours in an image, most used first (for the "image colours" palette).</summary>
	public static List<Rgba> UsedColors(Image32 img, int max = 64)
	{
		var counts = new Dictionary<Rgba, int>();
		for (int y = 0; y < img.Height; y++)
			for (int x = 0; x < img.Width; x++)
			{
				var c = img.Get(x, y);
				if (c.A == 0)
					continue;
				counts[c] = counts.GetValueOrDefault(c) + 1;
			}
		return counts.OrderByDescending(kv => kv.Value).Take(max).Select(kv => kv.Key).ToList();
	}
}
