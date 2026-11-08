using TileSharp.Core.Imaging;

namespace TileSharp.Core.Templates;

/// <summary>Tiny drawing helpers for generating template art.</summary>
internal sealed class PixelArt(int width, int height)
{
	public Image32 Image { get; } = new(width, height);
	public int Width => width;
	public int Height => height;

	/// <summary>Colours used by the generated art (Endesga 32).</summary>
	public static class C
	{
		public static readonly Rgba Ink = Rgba.Parse("#181425");
		public static readonly Rgba Green0 = Rgba.Parse("#193c3e"), Green1 = Rgba.Parse("#265c42"), Green2 = Rgba.Parse("#3e8948"), Green3 = Rgba.Parse("#63c74d");
		public static readonly Rgba Brown0 = Rgba.Parse("#3e2731"), Brown1 = Rgba.Parse("#733e39"), Brown2 = Rgba.Parse("#b86f50"), Brown3 = Rgba.Parse("#e4a672"), Sand = Rgba.Parse("#ead4aa");
		public static readonly Rgba Grey0 = Rgba.Parse("#262b44"), Grey1 = Rgba.Parse("#3a4466"), Grey2 = Rgba.Parse("#5a6988"), Grey3 = Rgba.Parse("#8b9bb4"), Grey4 = Rgba.Parse("#c0cbdc");
		public static readonly Rgba Blue0 = Rgba.Parse("#124e89"), Blue1 = Rgba.Parse("#0099db"), Blue2 = Rgba.Parse("#2ce8f5"), White = Rgba.Parse("#ffffff");
		public static readonly Rgba Red0 = Rgba.Parse("#a22633"), Red1 = Rgba.Parse("#e43b44"), Orange = Rgba.Parse("#f77622"), Gold = Rgba.Parse("#feae34"), Yellow = Rgba.Parse("#fee761");
		public static readonly Rgba Purple = Rgba.Parse("#68386c"), Pink = Rgba.Parse("#b55088"), Rose = Rgba.Parse("#f6757a");
		public static readonly Rgba Rust = Rgba.Parse("#be4a2f"), Tan = Rgba.Parse("#d77643"), Clay = Rgba.Parse("#c28569"), Skin = Rgba.Parse("#e8b796");
	}

	public void Px(int x, int y, Rgba c)
	{
		if (x >= 0 && y >= 0 && x < width && y < height)
			Image.Set(x, y, c);
	}

	public Rgba Get(int x, int y) => x >= 0 && y >= 0 && x < width && y < height ? Image.Get(x, y) : Rgba.Transparent;

	public void Rect(int x, int y, int w, int h, Rgba c)
	{
		for (int j = y; j < y + h; j++)
			for (int i = x; i < x + w; i++)
				Px(i, j, c);
	}

	public void Ellipse(double cx, double cy, double rx, double ry, Rgba c)
	{
		for (int y = (int)Math.Floor(cy - ry); y <= (int)Math.Ceiling(cy + ry); y++)
			for (int x = (int)Math.Floor(cx - rx); x <= (int)Math.Ceiling(cx + rx); x++)
			{
				double nx = (x + 0.5 - cx) / rx, ny = (y + 0.5 - cy) / ry;
				if (nx * nx + ny * ny <= 1)
					Px(x, y, c);
			}
	}

	public void Line(int x0, int y0, int x1, int y1, Rgba c)
	{
		foreach (var (x, y) in Editing.PixelEditing.Line(x0, y0, x1, y1))
			Px(x, y, c);
	}

	/// <summary>Sprinkles colours over a rectangle (only on opaque pixels unless <paramref name="anywhere"/>).</summary>
	public void Speckle(Random rng, int x, int y, int w, int h, double density, bool anywhere, params Rgba[] colors)
	{
		for (int j = y; j < y + h; j++)
			for (int i = x; i < x + w; i++)
				if (rng.NextDouble() < density && (anywhere || Get(i, j).A > 0))
					Px(i, j, colors[rng.Next(colors.Length)]);
	}

	/// <summary>Draws a dark outline around the opaque shape (classic pixel-art look).</summary>
	public void Outline(Rgba? color = null)
	{
		var ink = color ?? C.Ink;
		var copy = PixelEditing_Copy();
		for (int y = 0; y < height; y++)
			for (int x = 0; x < width; x++)
			{
				if (copy.Get(x, y).A > 0)
					continue;
				bool edge = false;
				foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
				{
					int nx = x + dx, ny = y + dy;
					if (nx >= 0 && ny >= 0 && nx < width && ny < height && copy.Get(nx, ny).A > 0)
						edge = true;
				}
				if (edge)
					Image.Set(x, y, ink);
			}
	}

	Image32 PixelEditing_Copy() => Editing.PixelEditing.Copy(Image, new Editing.PixelArea(0, 0, width, height));

	/// <summary>Copies another canvas into this one at (x, y), skipping transparent pixels.</summary>
	public void Draw(PixelArt other, int x, int y)
	{
		for (int j = 0; j < other.Height; j++)
			for (int i = 0; i < other.Width; i++)
			{
				var c = other.Get(i, j);
				if (c.A > 0)
					Px(x + i, y + j, c);
			}
	}

	/// <summary>A filled box lit from the top-left: <paramref name="light"/> along the top and left, <paramref name="dark"/> along the bottom and right.</summary>
	public void Box(int x, int y, int w, int h, Rgba fill, Rgba light, Rgba dark)
	{
		Rect(x, y, w, h, fill);
		Rect(x, y, w, 1, light);
		Rect(x, y, 1, h, light);
		Rect(x, y + h - 1, w, 1, dark);
		Rect(x + w - 1, y, 1, h, dark);
	}

	/// <summary>A cell-sized piece of a larger picture (for multi-tile pieces like a well).</summary>
	public PixelArt Cut(int x, int y, int w, int h)
	{
		var a = new PixelArt(w, h);
		for (int j = 0; j < h; j++)
			for (int i = 0; i < w; i++)
				a.Px(i, j, Get(x + i, y + j));
		return a;
	}

	/// <summary>Makes every pixel of a colour transparent (cutting shapes out of a drawn tile).</summary>
	public void Erase(int x, int y, int w = 1, int h = 1) => Rect(x, y, w, h, Rgba.Transparent);

	public byte[] Png() => Imaging.Png.Encode(Image);
}
