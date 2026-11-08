using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;

namespace TileSharp.Tests;

public class PixelTests
{
	static readonly Rgba Red = new(255, 0, 0), Blue = new(0, 0, 255);

	[Fact]
	public void Stroke_is_one_undo_step_and_tracks_its_bounds()
	{
		var img = new Image32(8, 8);
		var stroke = new PixelStroke(img);
		foreach (var (x, y) in PixelEditing.Line(1, 1, 5, 3))
			stroke.Set(x, y, Red);
		stroke.Set(5, 3, Blue); // touched twice: undo still restores the original
		Assert.Equal(new PixelArea(1, 1, 5, 3), stroke.Bounds);
		var undo = new UndoStack();
		undo.Record(stroke);
		undo.Undo();
		Assert.All(Enumerable.Range(0, 64), i => Assert.Equal(0, img.Get(i % 8, i / 8).A));
		undo.Redo();
		Assert.Equal(Blue, img.Get(5, 3));
		Assert.Equal(Red, img.Get(1, 1));
	}

	[Fact]
	public void Shapes()
	{
		Assert.Equal(5, PixelEditing.Line(0, 0, 4, 2).Count());
		Assert.Equal(16, PixelEditing.Rect(new PixelArea(0, 0, 5, 5), filled: false).Count());
		Assert.Equal(25, PixelEditing.Rect(new PixelArea(0, 0, 5, 5), filled: true).Count());
		var disc = PixelEditing.Ellipse(new PixelArea(0, 0, 7, 7), filled: true).ToHashSet();
		Assert.Contains((3, 3), disc);
		Assert.DoesNotContain((0, 0), disc);
		var ring = PixelEditing.Ellipse(new PixelArea(0, 0, 7, 7), filled: false).ToHashSet();
		Assert.Contains((3, 0), ring);
		Assert.DoesNotContain((3, 3), ring);
		Assert.Equal([(4, 4)], PixelEditing.Brush(4, 4, 1));
		Assert.Equal(4, PixelEditing.Brush(4, 4, 2).Count());
	}

	[Fact]
	public void Flood_fill_stays_in_bounds_or_wraps_across_them()
	{
		// two 4x4 tiles side by side; a vertical wall splits the left tile
		var img = new Image32(8, 4);
		var setup = new PixelStroke(img);
		for (int y = 0; y < 4; y++)
			setup.Set(2, y, Blue);
		var leftTile = new PixelArea(0, 0, 4, 4);

		var plain = new PixelStroke(img);
		Assert.Equal(8, PixelEditing.FloodFill(plain, 0, 0, Red, leftTile, wrap: false)); // columns 0-1 only
		Assert.Equal(0, img.Get(3, 0).A);
		plain.Undo();

		var wrapped = new PixelStroke(img);
		Assert.Equal(12, PixelEditing.FloodFill(wrapped, 0, 0, Red, leftTile, wrap: true)); // reaches column 3 across the tile edge
		Assert.Equal(Red, img.Get(3, 2));
		Assert.Equal(0, img.Get(4, 0).A); // never leaks into the next tile
	}

	[Fact]
	public void Flip_rotate_copy_paste_and_resize()
	{
		var img = new Image32(4, 4);
		var s = new PixelStroke(img);
		s.Set(0, 0, Red);
		PixelEditing.Flip(s, new PixelArea(0, 0, 4, 4), horizontal: true);
		Assert.Equal(Red, img.Get(3, 0));
		PixelEditing.RotateClockwise(s, new PixelArea(0, 0, 4, 4));
		Assert.Equal(Red, img.Get(3, 3));
		var copy = PixelEditing.Copy(img, new PixelArea(2, 2, 2, 2));
		PixelEditing.Paste(s, copy, 0, 0);
		Assert.Equal(Red, img.Get(1, 1));

		var doc = new ImageDocument(img) { TileWidth = 2, TileHeight = 2 };
		Assert.Equal((2, 2), (doc.Columns, doc.Rows));
		Assert.Equal((1, 0), doc.TileAt(3, 1));
		var undo = new UndoStack();
		undo.Execute(new ReplaceImageCommand(doc, PixelEditing.Resized(img, 6, 4, 2, 0), "Add column"));
		Assert.Equal((3, 2), (doc.Columns, doc.Rows));
		Assert.Equal(Red, doc.Image.Get(5, 3));
		undo.Undo();
		Assert.Same(img, doc.Image);
	}

	[Fact]
	public void Used_colors_most_common_first()
	{
		var img = new Image32(3, 1);
		img.Set(0, 0, Blue);
		img.Set(1, 0, Red);
		img.Set(2, 0, Red);
		Assert.Equal([Red, Blue], PixelEditing.UsedColors(img));
	}
}
