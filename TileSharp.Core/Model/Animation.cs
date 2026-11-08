namespace TileSharp.Core.Model;

/// <summary>One frame of a tile animation: which tile of the same tileset to show, and for how long.</summary>
public sealed record AnimationFrame(int TileId, int Duration);

/// <summary>
/// Something animated whose current frame depends only on the time. Renderers report these (with the frame
/// they drew) so the editor knows when a cached picture has gone out of date.
/// </summary>
public interface IFrameClock
{
	int FrameAt(long timeMs);
}

/// <summary>The surface of animated terrains: waves drifting and glints twinkling, the same for every one.</summary>
public sealed class WaveAnimation : IFrameClock
{
	public static readonly WaveAnimation Instance = new();
	public const int Frames = 8;
	public const int FrameMs = 180;

	WaveAnimation()
	{
	}

	public int FrameAt(long timeMs) => (int)(Math.Max(0, timeMs) / FrameMs % Frames);
}

/// <summary>A tileset tile that cycles through other tiles of its tileset (like Tiled's tile animations).</summary>
public sealed class TileAnimation : IFrameClock
{
	public List<AnimationFrame> Frames { get; } = new();

	public int FrameAt(long timeMs) => Animation.FrameIndex(Frames.Select(f => f.Duration).ToList(), timeMs);

	/// <summary>The tile to show at a time.</summary>
	public int TileAt(long timeMs) => Frames.Count == 0 ? 0 : Frames[FrameAt(timeMs)].TileId;

	public TileAnimation Clone()
	{
		var a = new TileAnimation();
		a.Frames.AddRange(Frames);
		return a;
	}
}

/// <summary>
/// An animated image: a sheet of equal frames (read left to right, top to bottom), each shown for its own
/// duration. Sprites, tiles from image libraries and terrain textures using the image animate; a sprite's size
/// is one frame. Kept in the image's sidecar (<see cref="AnimationFile"/>).
/// </summary>
public sealed class SpriteSheet : IFrameClock
{
	/// <summary>Project-relative image path.</summary>
	public string Path { get; set; } = "";
	public int FrameWidth { get; set; } = 16;
	public int FrameHeight { get; set; } = 16;
	/// <summary>Milliseconds per frame; the count is the number of frames.</summary>
	public List<int> Durations { get; set; } = new();

	public int FrameCount => Durations.Count;
	/// <summary>Kept in its own sidecar file (false: in the project file, from before sidecars; moved out on save).</summary>
	public bool InOwnFile { get; set; }
	public int Columns(int imageWidth) => Math.Max(1, imageWidth / Math.Max(1, FrameWidth));

	/// <summary>Pixel rectangle (x, y, w, h) of a frame in the sheet.</summary>
	public (int x, int y, int w, int h) FrameRect(int frame, int imageWidth)
	{
		int cols = Columns(imageWidth);
		return (frame % cols * FrameWidth, frame / cols * FrameHeight, FrameWidth, FrameHeight);
	}

	public int FrameAt(long timeMs) => Animation.FrameIndex(Durations, timeMs);

	public SpriteSheet Clone() => new() { Path = Path, FrameWidth = FrameWidth, FrameHeight = FrameHeight, Durations = Durations.ToList() };

	/// <summary>The frame showing at a time, kept inside an image of the given size.</summary>
	public (int x, int y, int w, int h) FrameAreaAt(long timeMs, int imageWidth, int imageHeight)
	{
		var (x, y, w, h) = FrameRect(FrameAt(timeMs), imageWidth);
		x = Math.Clamp(x, 0, Math.Max(0, imageWidth - 1));
		y = Math.Clamp(y, 0, Math.Max(0, imageHeight - 1));
		return (x, y, Math.Clamp(w, 1, Math.Max(1, imageWidth - x)), Math.Clamp(h, 1, Math.Max(1, imageHeight - y)));
	}
}

public static class Animation
{
	/// <summary>Which frame of a looping animation shows at a time (frame 0 for empty or zero-length animations).</summary>
	public static int FrameIndex(IReadOnlyList<int> durations, long timeMs)
	{
		long total = 0;
		foreach (var d in durations)
			total += Math.Max(1, d);
		if (durations.Count <= 1 || total <= 0)
			return 0;
		long t = ((timeMs % total) + total) % total;
		for (int i = 0; i < durations.Count; i++)
		{
			t -= Math.Max(1, durations[i]);
			if (t < 0)
				return i;
		}
		return durations.Count - 1;
	}
}
