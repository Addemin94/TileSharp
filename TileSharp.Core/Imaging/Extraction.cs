using TileSharp.Core.Editing;

namespace TileSharp.Core.Imaging;

/// <summary>A regular grid over an image: cell size, where the first cell starts and the gap between cells.</summary>
public readonly record struct ImageGrid(int CellWidth, int CellHeight, int OffsetX = 0, int OffsetY = 0, int GapX = 0, int GapY = 0)
{
	public bool IsValid => CellWidth > 0 && CellHeight > 0;
	int StepX => CellWidth + GapX;
	int StepY => CellHeight + GapY;

	public int Columns(int imageWidth) => IsValid ? Math.Max(0, (imageWidth - OffsetX + GapX) / StepX) : 0;
	public int Rows(int imageHeight) => IsValid ? Math.Max(0, (imageHeight - OffsetY + GapY) / StepY) : 0;

	public PixelArea Cell(int column, int row) => new(OffsetX + column * StepX, OffsetY + row * StepY, CellWidth, CellHeight);

	/// <summary>The cell containing a pixel, or null in a gap or outside the grid.</summary>
	public (int column, int row)? CellAt(int x, int y, int imageWidth, int imageHeight)
	{
		if (!IsValid || x < OffsetX || y < OffsetY)
			return null;
		int c = (x - OffsetX) / StepX, r = (y - OffsetY) / StepY;
		if (c >= Columns(imageWidth) || r >= Rows(imageHeight) || (x - OffsetX) % StepX >= CellWidth || (y - OffsetY) % StepY >= CellHeight)
			return null;
		return (c, r);
	}

	/// <summary>Every cell between two cells (inclusive), row by row.</summary>
	public IEnumerable<PixelArea> CellsBetween((int c, int r) a, (int c, int r) b)
	{
		for (int r = Math.Min(a.r, b.r); r <= Math.Max(a.r, b.r); r++)
			for (int c = Math.Min(a.c, b.c); c <= Math.Max(a.c, b.c); c++)
				yield return Cell(c, r);
	}

	/// <summary>The rectangle covering two cells and everything between them.</summary>
	public PixelArea Span((int c, int r) a, (int c, int r) b)
	{
		var tl = Cell(Math.Min(a.c, b.c), Math.Min(a.r, b.r));
		var br = Cell(Math.Max(a.c, b.c), Math.Max(a.r, b.r));
		return new PixelArea(tl.X, tl.Y, br.Right - tl.X, br.Bottom - tl.Y);
	}
}

/// <summary>
/// Cutting sprites, animation frames, textures and tiles out of a sheet: finding sprites, trimming
/// them, keying out a background colour, laying frames out as a sprite sheet and repacking tiles.
/// </summary>
public static class Extraction
{
	/// <summary>Whether every pixel of the area is (nearly) transparent.</summary>
	public static bool IsEmpty(Image32 img, PixelArea r, byte alphaThreshold = 0)
	{
		var a = r.Intersect(new PixelArea(0, 0, img.Width, img.Height));
		for (int y = a.Y; y < a.Bottom; y++)
			for (int x = a.X; x < a.Right; x++)
				if (img.Pixels[(y * img.Width + x) * 4 + 3] > alphaThreshold)
					return false;
		return true;
	}

	/// <summary>The smallest rectangle inside <paramref name="r"/> that holds all its visible pixels (empty if none).</summary>
	public static PixelArea Trim(Image32 img, PixelArea r)
	{
		var a = r.Intersect(new PixelArea(0, 0, img.Width, img.Height));
		int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
		for (int y = a.Y; y < a.Bottom; y++)
			for (int x = a.X; x < a.Right; x++)
				if (img.Pixels[(y * img.Width + x) * 4 + 3] > 0)
				{
					x0 = Math.Min(x0, x);
					y0 = Math.Min(y0, y);
					x1 = Math.Max(x1, x);
					y1 = Math.Max(y1, y);
				}
		return x1 < 0 ? default : new PixelArea(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
	}

	/// <summary>A copy of an area (parts outside the image stay transparent).</summary>
	public static Image32 Crop(Image32 img, PixelArea r)
	{
		var dst = new Image32(Math.Max(1, r.Width), Math.Max(1, r.Height));
		dst.DrawRegion(img, r.X, r.Y, r.Width, r.Height, 0, 0);
		return dst;
	}

	/// <summary>
	/// The colour to treat as background: the corner colour when the image has no transparency
	/// at all and at least three corners agree (old sprite rips often use magenta or teal), else null.
	/// </summary>
	public static Rgba? GuessBackground(Image32 img)
	{
		for (int i = 3; i < img.Pixels.Length; i += 4)
			if (img.Pixels[i] < 255)
				return null;
		var corners = new[] { img.Get(0, 0), img.Get(img.Width - 1, 0), img.Get(0, img.Height - 1), img.Get(img.Width - 1, img.Height - 1) };
		var best = corners.GroupBy(c => c).OrderByDescending(g => g.Count()).First();
		return best.Count() >= 3 ? best.Key : null;
	}

	/// <summary>A copy with every pixel of one colour made transparent.</summary>
	public static Image32 KeyOut(Image32 img, Rgba color)
	{
		var dst = new Image32(img.Width, img.Height, (byte[])img.Pixels.Clone());
		var p = dst.Pixels;
		for (int i = 0; i < p.Length; i += 4)
			if (p[i] == color.R && p[i + 1] == color.G && p[i + 2] == color.B)
				p[i] = p[i + 1] = p[i + 2] = p[i + 3] = 0;
		return dst;
	}

	/// <summary>
	/// Finds the separate sprites on a sheet: groups of touching visible pixels (diagonals count),
	/// merged when closer than <paramref name="gap"/> pixels (so a sword's glint stays with the sword),
	/// smaller than <paramref name="minSize"/> on both sides dropped. Returned in reading order.
	/// </summary>
	public static List<PixelArea> DetectSprites(Image32 img, int gap = 1, int minSize = 2)
	{
		int w = img.Width, h = img.Height;
		var seen = new bool[w * h];
		var boxes = new List<PixelArea>();
		var stack = new Stack<int>();
		for (int start = 0; start < w * h; start++)
		{
			if (seen[start] || img.Pixels[start * 4 + 3] == 0)
				continue;
			int x0 = w, y0 = h, x1 = -1, y1 = -1;
			seen[start] = true;
			stack.Push(start);
			while (stack.Count > 0)
			{
				int i = stack.Pop(), x = i % w, y = i / w;
				x0 = Math.Min(x0, x);
				y0 = Math.Min(y0, y);
				x1 = Math.Max(x1, x);
				y1 = Math.Max(y1, y);
				for (int dy = -1; dy <= 1; dy++)
					for (int dx = -1; dx <= 1; dx++)
					{
						int nx = x + dx, ny = y + dy;
						if (nx < 0 || ny < 0 || nx >= w || ny >= h)
							continue;
						int n = ny * w + nx;
						if (!seen[n] && img.Pixels[n * 4 + 3] != 0)
						{
							seen[n] = true;
							stack.Push(n);
						}
					}
			}
			boxes.Add(new PixelArea(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
		}

		// merge boxes that (nearly) touch, until nothing changes
		bool merged = true;
		while (merged)
		{
			merged = false;
			for (int i = 0; i < boxes.Count && !merged; i++)
				for (int j = i + 1; j < boxes.Count; j++)
				{
					var a = boxes[i];
					var b = boxes[j];
					if (a.X - gap > b.Right || b.X - gap > a.Right || a.Y - gap > b.Bottom || b.Y - gap > a.Bottom)
						continue;
					int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
					boxes[i] = new PixelArea(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
					boxes.RemoveAt(j);
					merged = true;
					break;
				}
		}
		boxes.RemoveAll(b => b.Width < minSize && b.Height < minSize);
		return ReadingOrder(boxes);
	}

	/// <summary>Sorts areas into rows (areas overlapping vertically share a row), each row left to right.</summary>
	public static List<PixelArea> ReadingOrder(IEnumerable<PixelArea> areas)
	{
		var rows = new List<List<PixelArea>>();
		foreach (var a in areas.OrderBy(a => a.Y))
		{
			var row = rows.LastOrDefault();
			if (row != null && a.Y < row.Max(r => r.Bottom) && a.Y + a.Height / 2 >= row.Min(r => r.Y))
				row.Add(a);
			else
				rows.Add([a]);
		}
		return rows.SelectMany(r => r.OrderBy(a => a.X)).ToList();
	}

	/// <summary>
	/// Lays animation frames out side by side as a sprite sheet. Frames of different sizes are put in
	/// equal cells (the largest frame's size), bottom-centred, so the character's feet stay put.
	/// </summary>
	public static Image32 Strip(Image32 img, IReadOnlyList<PixelArea> frames, out int frameWidth, out int frameHeight)
	{
		frameWidth = Math.Max(1, frames.Max(f => f.Width));
		frameHeight = Math.Max(1, frames.Max(f => f.Height));
		var sheet = new Image32(frameWidth * frames.Count, frameHeight);
		for (int i = 0; i < frames.Count; i++)
		{
			var f = frames[i];
			int x = i * frameWidth + (frameWidth - f.Width) / 2, y = frameHeight - f.Height;
			sheet.DrawRegion(img, f.X, f.Y, f.Width, f.Height, x, y);
		}
		return sheet;
	}

	/// <summary>Packs cells into a new tileset image, <paramref name="columns"/> wide, with no margin or spacing.</summary>
	public static Image32 Pack(Image32 img, IReadOnlyList<PixelArea> cells, int columns, int cellWidth, int cellHeight)
	{
		columns = Math.Max(1, Math.Min(columns, cells.Count));
		int rows = (cells.Count + columns - 1) / columns;
		var dst = new Image32(columns * cellWidth, Math.Max(1, rows) * cellHeight);
		for (int i = 0; i < cells.Count; i++)
			dst.DrawRegion(img, cells[i].X, cells[i].Y, Math.Min(cellWidth, cells[i].Width), Math.Min(cellHeight, cells[i].Height),
				i % columns * cellWidth, i / columns * cellHeight);
		return dst;
	}

	/// <summary>
	/// How visible the seams are when the area is repeated: the average colour jump across its
	/// left/right and top/bottom edges, compared with the jumps inside it. Around 1 or below tiles well.
	/// </summary>
	public static double SeamScore(Image32 img, PixelArea r)
	{
		if (r.Width < 2 || r.Height < 2)
			return 0;
		double Diff(int ax, int ay, int bx, int by)
		{
			var a = img.Get(ax, ay);
			var b = img.Get(bx, by);
			return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) + Math.Abs(a.A - b.A);
		}
		double edge = 0, inner = 0;
		for (int y = r.Y; y < r.Bottom; y++)
		{
			edge += Diff(r.Right - 1, y, r.X, y);
			inner += Diff(r.X + r.Width / 2 - 1, y, r.X + r.Width / 2, y);
		}
		for (int x = r.X; x < r.Right; x++)
		{
			edge += Diff(x, r.Bottom - 1, x, r.Y);
			inner += Diff(x, r.Y + r.Height / 2 - 1, x, r.Y + r.Height / 2);
		}
		return edge / Math.Max(1, inner);
	}
}
