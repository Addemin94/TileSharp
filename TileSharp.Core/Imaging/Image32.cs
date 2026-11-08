namespace TileSharp.Core.Imaging;

/// <summary>A straight (non-premultiplied) RGBA color.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
	public static readonly Rgba Transparent = new(0, 0, 0, 0);

	/// <summary>Parses "#rrggbb" or "#rrggbbaa".</summary>
	public static Rgba Parse(string hex)
	{
		var s = hex.TrimStart('#');
		byte P(int i) => Convert.ToByte(s.Substring(i, 2), 16);
		return s.Length switch
		{
			6 => new Rgba(P(0), P(2), P(4)),
			8 => new Rgba(P(0), P(2), P(4), P(6)),
			_ => throw new FormatException($"Bad color '{hex}'"),
		};
	}

	public string ToHex() => A == 255 ? $"#{R:x2}{G:x2}{B:x2}" : $"#{R:x2}{G:x2}{B:x2}{A:x2}";
}

/// <summary>Simple RGBA image in memory (row-major, 4 bytes per pixel, straight alpha).</summary>
public sealed class Image32
{
	public int Width { get; }
	public int Height { get; }
	public byte[] Pixels { get; }

	public Image32(int width, int height)
	{
		if (width <= 0 || height <= 0)
			throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive");
		Width = width;
		Height = height;
		Pixels = new byte[width * height * 4];
	}

	public Image32(int width, int height, byte[] pixels)
	{
		if (pixels.Length != width * height * 4)
			throw new ArgumentException("Pixel buffer size does not match image size", nameof(pixels));
		Width = width;
		Height = height;
		Pixels = pixels;
	}

	public Rgba Get(int x, int y)
	{
		int i = (y * Width + x) * 4;
		return new Rgba(Pixels[i], Pixels[i + 1], Pixels[i + 2], Pixels[i + 3]);
	}

	/// <summary>Pixel lookup that wraps around the edges (for tileable textures and wrapping maps).</summary>
	public Rgba GetWrapped(int x, int y) => Get(Mod(x, Width), Mod(y, Height));

	public void Set(int x, int y, Rgba c)
	{
		int i = (y * Width + x) * 4;
		Pixels[i] = c.R;
		Pixels[i + 1] = c.G;
		Pixels[i + 2] = c.B;
		Pixels[i + 3] = c.A;
	}

	/// <summary>Alpha-composites <paramref name="c"/> over the existing pixel.</summary>
	public void Blend(int x, int y, Rgba c) => BlendAt((y * Width + x) * 4, c.R, c.G, c.B, c.A);

	/// <summary>Alpha-composites a straight RGBA colour over the pixel starting at byte <paramref name="i"/>.</summary>
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
	public void BlendAt(int i, byte r, byte g, byte b, byte a)
	{
		var p = Pixels;
		if (a == 255 || p[i + 3] == 0)
		{
			if (a == 0)
				return;
			p[i] = r;
			p[i + 1] = g;
			p[i + 2] = b;
			p[i + 3] = a;
			return;
		}
		if (a == 0)
			return;
		int inv = 255 - a, dstA = p[i + 3];
		int outA = a + dstA * inv / 255;
		int k = dstA * inv / 255;
		p[i] = (byte)((r * a + p[i] * k) / outA);
		p[i + 1] = (byte)((g * a + p[i + 1] * k) / outA);
		p[i + 2] = (byte)((b * a + p[i + 2] * k) / outA);
		p[i + 3] = (byte)outA;
	}

	public void Fill(Rgba c)
	{
		for (int i = 0; i < Pixels.Length; i += 4)
		{
			Pixels[i] = c.R;
			Pixels[i + 1] = c.G;
			Pixels[i + 2] = c.B;
			Pixels[i + 3] = c.A;
		}
	}

	/// <summary>Draws <paramref name="src"/> with its top-left at (x, y), alpha-blended and clipped.</summary>
	public void DrawImage(Image32 src, int x, int y, bool flipX = false)
	{
		for (int sy = 0; sy < src.Height; sy++)
		{
			int dy = y + sy;
			if (dy < 0 || dy >= Height)
				continue;
			for (int sx = 0; sx < src.Width; sx++)
			{
				int dx = x + sx;
				if (dx < 0 || dx >= Width)
					continue;
				Blend(dx, dy, src.Get(flipX ? src.Width - 1 - sx : sx, sy));
			}
		}
	}

	/// <summary>
	/// Draws the <paramref name="w"/> x <paramref name="h"/> region of <paramref name="src"/> at (sx, sy)
	/// with its top-left at (x, y), alpha-blended, optionally mirrored, clipped to both images.
	/// </summary>
	public void DrawRegion(Image32 src, int sx, int sy, int w, int h, int x, int y, bool flipX = false, bool flipY = false, bool flipD = false)
	{
		if (flipD)
		{
			DrawRegionDiagonal(src, sx, sy, w, h, x, y, flipX, flipY);
			return;
		}
		// clip the destination rectangle once, then copy rows with direct indexing
		int x0 = Math.Max(0, x), x1 = Math.Min(Width, x + w);
		int y0 = Math.Max(0, y), y1 = Math.Min(Height, y + h);
		var sp = src.Pixels;
		for (int dy = y0; dy < y1; dy++)
		{
			int ry = dy - y;
			int py = sy + (flipY ? h - 1 - ry : ry);
			if (py < 0 || py >= src.Height)
				continue;
			int srow = py * src.Width, drow = dy * Width;
			for (int dx = x0; dx < x1; dx++)
			{
				int rx = dx - x;
				int px = sx + (flipX ? w - 1 - rx : rx);
				if (px < 0 || px >= src.Width)
					continue;
				int s4 = (srow + px) * 4;
				byte a = sp[s4 + 3];
				if (a != 0)
					BlendAt((drow + dx) * 4, sp[s4], sp[s4 + 1], sp[s4 + 2], a);
			}
		}
	}

	/// <summary>
	/// A region flipped across its diagonal (Tiled's order: diagonal, then horizontal, then vertical), so a square
	/// tile can show turned a quarter.
	/// </summary>
	void DrawRegionDiagonal(Image32 src, int sx, int sy, int w, int h, int x, int y, bool flipX, bool flipY)
	{
		var sp = src.Pixels;
		// the drawn region is h wide and w high
		for (int ry = 0; ry < w; ry++)
		{
			int dy = y + ry;
			if (dy < 0 || dy >= Height)
				continue;
			for (int rx = 0; rx < h; rx++)
			{
				int dx = x + rx;
				if (dx < 0 || dx >= Width)
					continue;
				int ux = flipX ? h - 1 - rx : rx, uy = flipY ? w - 1 - ry : ry;
				int px = sx + uy, py = sy + ux;
				if (px < 0 || py < 0 || px >= src.Width || py >= src.Height)
					continue;
				int s4 = (py * src.Width + px) * 4;
				if (sp[s4 + 3] != 0)
					BlendAt((dy * Width + dx) * 4, sp[s4], sp[s4 + 1], sp[s4 + 2], sp[s4 + 3]);
			}
		}
	}

	/// <summary>
	/// Draws a region of <paramref name="src"/> stretched to <paramref name="destW"/> × <paramref name="destH"/>,
	/// standing on its bottom centre at (<paramref name="anchorX"/>, <paramref name="anchorY"/>) in this image's
	/// pixels, turned clockwise by <paramref name="degrees"/> around that point (nearest pixel, alpha-blended).
	/// </summary>
	public void DrawTransformed(Image32 src, int sx, int sy, int sw, int sh, double anchorX, double anchorY,
		double destW, double destH, double degrees, bool flipX = false)
	{
		if (sw <= 0 || sh <= 0 || destW <= 0 || destH <= 0)
			return;
		double a = degrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
		// the corners of the box, turned, give the area to fill
		double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
		foreach (var (lx, ly) in new[] { (-destW / 2, -destH), (destW / 2, -destH), (destW / 2, 0.0), (-destW / 2, 0.0) })
		{
			double px = anchorX + lx * cos - ly * sin, py = anchorY + lx * sin + ly * cos;
			minX = Math.Min(minX, px);
			maxX = Math.Max(maxX, px);
			minY = Math.Min(minY, py);
			maxY = Math.Max(maxY, py);
		}
		int x0 = Math.Max(0, (int)Math.Floor(minX)), x1 = Math.Min(Width - 1, (int)Math.Ceiling(maxX));
		int y0 = Math.Max(0, (int)Math.Floor(minY)), y1 = Math.Min(Height - 1, (int)Math.Ceiling(maxY));
		var sp = src.Pixels;
		for (int y = y0; y <= y1; y++)
			for (int x = x0; x <= x1; x++)
			{
				// back into the box: turn the pixel centre the other way round the anchor
				double dx = x + 0.5 - anchorX, dy = y + 0.5 - anchorY;
				double lx = dx * cos + dy * sin, ly = -dx * sin + dy * cos;
				double u = (lx + destW / 2) / destW, v = (ly + destH) / destH;
				if (u < 0 || u >= 1 || v < 0 || v >= 1)
					continue;
				int px = (int)(u * sw), py = (int)(v * sh);
				if (flipX)
					px = sw - 1 - px;
				px += sx;
				py += sy;
				if (px < 0 || py < 0 || px >= src.Width || py >= src.Height)
					continue;
				int s4 = (py * src.Width + px) * 4;
				if (sp[s4 + 3] != 0)
					BlendAt((y * Width + x) * 4, sp[s4], sp[s4 + 1], sp[s4 + 2], sp[s4 + 3]);
			}
	}

	/// <summary>Composites a same-sized image over this one with an extra opacity factor.</summary>
	public void Composite(Image32 src, float opacity)
	{
		if (src.Width != Width || src.Height != Height)
			throw new ArgumentException("Images must be the same size", nameof(src));
		int o = (int)Math.Round(Math.Clamp(opacity, 0f, 1f) * 255);
		var p = src.Pixels;
		for (int i = 0; i < p.Length; i += 4)
		{
			int a = p[i + 3] * o / 255;
			if (a > 0)
				BlendAt(i, p[i], p[i + 1], p[i + 2], (byte)a);
		}
	}

	/// <summary>Multiplies every pixel by a colour (a tint: white leaves it, its alpha fades it).</summary>
	public void Multiply(Rgba c)
	{
		var p = Pixels;
		for (int i = 0; i < p.Length; i += 4)
		{
			if (p[i + 3] == 0)
				continue;
			p[i] = (byte)(p[i] * c.R / 255);
			p[i + 1] = (byte)(p[i + 1] * c.G / 255);
			p[i + 2] = (byte)(p[i + 2] * c.B / 255);
			p[i + 3] = (byte)(p[i + 3] * c.A / 255);
		}
	}

	public void Clear() => Array.Clear(Pixels);

	/// <summary>The average colour of the pixels that aren't fully transparent (grey for an empty image).</summary>
	public Rgba AverageColor()
	{
		long r = 0, g = 0, b = 0, n = 0;
		for (int i = 0; i < Pixels.Length; i += 4)
			if (Pixels[i + 3] > 0)
			{
				r += Pixels[i];
				g += Pixels[i + 1];
				b += Pixels[i + 2];
				n++;
			}
		return n == 0 ? new Rgba(128, 128, 128) : new Rgba((byte)(r / n), (byte)(g / n), (byte)(b / n));
	}

	/// <summary>Box-filter downscale (used for map overviews).</summary>
	public Image32 Downscale(int width, int height)
	{
		var dst = new Image32(width, height);
		for (int y = 0; y < height; y++)
		{
			int y0 = y * Height / height, y1 = Math.Max(y0 + 1, (y + 1) * Height / height);
			for (int x = 0; x < width; x++)
			{
				int x0 = x * Width / width, x1 = Math.Max(x0 + 1, (x + 1) * Width / width);
				long r = 0, g = 0, b = 0, a = 0, n = 0;
				for (int sy = y0; sy < y1; sy++)
				for (int sx = x0; sx < x1; sx++)
				{
					int i = (sy * Width + sx) * 4;
					r += Pixels[i];
					g += Pixels[i + 1];
					b += Pixels[i + 2];
					a += Pixels[i + 3];
					n++;
				}
				dst.Set(x, y, new Rgba((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n)));
			}
		}
		return dst;
	}

	public static int Mod(int a, int n) => ((a % n) + n) % n;
}
