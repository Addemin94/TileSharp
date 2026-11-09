using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Services;

/// <summary>
/// Images of a project (textures, tilesets, sprites, image layers) by project-relative path.
/// Lookups never block: an unknown path starts loading in the background and
/// <see cref="Loaded"/> fires when it arrives, so views simply redraw.
/// </summary>
public sealed class AssetStore(Workspace workspace) : IMapAssets
{
	sealed class Entry
	{
		public Image32? Image;
		public Bitmap? Bitmap;
		public Task? Loading;
	}

	readonly Dictionary<string, Entry> _entries = new();
	readonly object _gate = new(); // chunks render on worker threads

	/// <summary>Raised on the UI thread after images finished loading.</summary>
	public event Action? Loaded;

	/// <summary>Where animations come from: the project's (each image's sidecar).</summary>
	public Func<string, SpriteSheet?>? Animations { get; set; }
	public SpriteSheet? Animation(string path) => Animations?.Invoke(path);

	public Image32? Image(string path)
	{
		var e = Get(path);
		return e.Image;
	}

	public Bitmap? Bitmap(string path)
	{
		var e = Get(path);
		if (e.Bitmap == null && e.Image != null)
			e.Bitmap = ToBitmap(e.Image);
		return e.Bitmap;
	}

	public (int w, int h) Size(string path) => Image(path) is { } img ? (img.Width, img.Height) : (16, 16);

	Entry Get(string path)
	{
		path = AssetCache.Normalize(path);
		lock (_gate)
		{
			if (_entries.TryGetValue(path, out var e))
				return e;
			_entries[path] = e = new Entry();
			// reads start on the UI thread (the browser's file access must run there)
			if (Dispatcher.UIThread.CheckAccess())
				e.Loading = LoadAsync(path, e, notify: true);
			else
				Dispatcher.UIThread.Post(() => e.Loading = LoadAsync(path, e, notify: true));
			return e;
		}
	}

	/// <summary>Loads the given images (if not loaded yet) and waits for them.</summary>
	public async Task EnsureAsync(IEnumerable<string> paths)
	{
		var tasks = new List<Task>();
		foreach (var p in paths.Select(AssetCache.Normalize).Distinct())
		{
			Entry? e;
			lock (_gate)
			{
				if (!_entries.TryGetValue(p, out e))
				{
					_entries[p] = e = new Entry();
					e.Loading = LoadAsync(p, e, notify: false);
				}
			}
			if (e.Loading is { IsCompleted: false } t)
				tasks.Add(t);
		}
		await Task.WhenAll(tasks);
	}

	/// <summary>
	/// Shows an image being edited everywhere it is used (maps, palettes) before it is saved.
	/// Call again after each change; <see cref="Reload"/> goes back to the file.
	/// </summary>
	public void SetLive(string path, Image32 image)
	{
		lock (_gate)
		{
			path = AssetCache.Normalize(path);
			if (!_entries.TryGetValue(path, out var e))
				_entries[path] = e = new Entry();
			e.Image = image;
			e.Bitmap = null;
			e.Loading = Task.CompletedTask;
		}
		Loaded?.Invoke();
	}

	/// <summary>Forgets an image so it is read again (e.g. after it changed on disk).</summary>
	public void Reload(string path)
	{
		lock (_gate)
			_entries.Remove(AssetCache.Normalize(path));
		Get(path); // starts reading it; Loaded fires when it arrives
	}

	public void Clear()
	{
		lock (_gate)
			_entries.Clear();
	}

	async Task LoadAsync(string path, Entry e, bool notify)
	{
		try
		{
			if (await workspace.ReadAsync(path) is { } bytes)
				e.Image = Png.Decode(bytes);
		}
		catch (Exception)
		{
			e.Image = null; // unreadable or unsupported PNG: treat as missing
		}
		if (notify)
			Dispatcher.UIThread.Post(() => Loaded?.Invoke());
	}

	/// <summary>Every image a map needs for rendering and export (each layer type knows its own).</summary>
	public static IEnumerable<string> PathsFor(MapDocument map, Project project) =>
		map.Layers.SelectMany(l => Core.Plugins.Registry.For(l).AssetPaths(l, project)).ToList();

	public static WriteableBitmap ToBitmap(Image32 img) => ToBitmap(img.Width, img.Height, ToPremultipliedBgra(img));

	/// <summary>Straight RGBA to the premultiplied BGRA the bitmaps use (safe to call on any thread).</summary>
	public static byte[] ToPremultipliedBgra(Image32 img)
	{
		var dst = new byte[img.Pixels.Length];
		ToPremultipliedBgra(img, dst);
		return dst;
	}

	/// <summary>The same into a buffer of the same size, every byte written (so a reused buffer needs no clearing).</summary>
	public static void ToPremultipliedBgra(Image32 img, byte[] dst)
	{
		var src = img.Pixels;
		for (int i = 0; i < src.Length; i += 4)
		{
			int a = src[i + 3];
			if (a == 255)
			{
				dst[i] = src[i + 2];
				dst[i + 1] = src[i + 1];
				dst[i + 2] = src[i];
				dst[i + 3] = 255;
			}
			else if (a != 0)
			{
				dst[i] = (byte)(src[i + 2] * a / 255);
				dst[i + 1] = (byte)(src[i + 1] * a / 255);
				dst[i + 2] = (byte)(src[i] * a / 255);
				dst[i + 3] = (byte)a;
			}
			else
				BitConverter.TryWriteBytes(dst.AsSpan(i), 0);
		}
	}

	public static WriteableBitmap ToBitmap(int width, int height, byte[] bgra)
	{
		var bmp = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
		CopyInto(bmp, bgra);
		return bmp;
	}

	/// <summary>Replaces a bitmap's pixels (premultiplied BGRA of its size), so a picture redrawn often keeps one bitmap.</summary>
	public static void CopyInto(WriteableBitmap bmp, byte[] bgra)
	{
		int width = bmp.PixelSize.Width, height = bmp.PixelSize.Height;
		using var fb = bmp.Lock();
		if (fb.RowBytes == width * 4)
			System.Runtime.InteropServices.Marshal.Copy(bgra, 0, fb.Address, width * height * 4);
		else
			for (int y = 0; y < height; y++)
				System.Runtime.InteropServices.Marshal.Copy(bgra, y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
	}
}
