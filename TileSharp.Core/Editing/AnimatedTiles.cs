using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

/// <summary>
/// Moving a grid tileset's animated tiles out into images of their own (frames side by side, timing in a
/// sidecar), so they can be kept, copied and edited like any other image, and painted from an image library.
/// </summary>
public static class AnimatedTiles
{
	/// <summary>An animated grid tile's frames side by side, and the animation for that strip.</summary>
	public static (Image32 strip, SpriteSheet sheet) Strip(Tileset set, Image32 image, TileAnimation animation, string path)
	{
		int w = set.TileWidth, h = set.TileHeight;
		var strip = new Image32(w * Math.Max(1, animation.Frames.Count), h);
		for (int i = 0; i < animation.Frames.Count; i++)
		{
			var (x, y) = set.TilePosition(animation.Frames[i].TileId, image.Width);
			strip.DrawRegion(image, x, y, w, h, i * w, 0);
		}
		var sheet = new SpriteSheet { Path = path, FrameWidth = w, FrameHeight = h, Durations = animation.Frames.Select(f => Math.Max(1, f.Duration)).ToList() };
		return (strip, sheet);
	}
}

/// <summary>
/// Points a map's tile cells from tiles of one tileset to tiles of another (flips kept), e.g. from animated grid
/// tiles to the images they were extracted to. Undo puts every tile layer back exactly.
/// </summary>
public sealed class RetargetTilesCommand(MapDocument map, string fromTileset, string toTileset, IReadOnlyDictionary<int, int> ids) : IEditCommand
{
	readonly List<(TileLayer layer, uint[] cells, List<string> tilesets)> _old = new();

	public string Name => "Use extracted tiles";

	/// <summary>Cells changed by the last <see cref="Do"/>.</summary>
	public int Changed { get; private set; }

	public void Do()
	{
		_old.Clear();
		Changed = 0;
		foreach (var layer in map.LayersOf<TileLayer>())
		{
			int from = layer.Tilesets.IndexOf(fromTileset);
			if (from < 0)
				continue;
			var oldCells = layer.Cells;
			var oldSets = layer.Tilesets.ToList();
			var cells = (uint[])oldCells.Clone();
			int to = -1, n = 0;
			for (int i = 0; i < cells.Length; i++)
			{
				uint c = cells[i];
				if (c == 0 || TileLayer.SetOf(c) != from || !ids.TryGetValue(TileLayer.TileOf(c), out int id))
					continue;
				if (to < 0)
					to = layer.LocalIndex(toTileset);
				cells[i] = TileLayer.Make(to, id, (c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
				n++;
			}
			if (n == 0)
				continue;
			_old.Add((layer, oldCells, oldSets));
			layer.Cells = cells;
			Changed += n;
		}
	}

	public void Undo()
	{
		foreach (var (layer, cells, tilesets) in _old)
		{
			layer.Cells = cells;
			layer.Tilesets.Clear();
			layer.Tilesets.AddRange(tilesets);
		}
	}
}
