using Avalonia.Media.Imaging;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;

namespace TileSharp.Services;

/// <summary>
/// One open map: the document, its undo history and the cache of rendered chunks that the
/// canvas draws. Chunks hold every layer, sprites included, so the canvas only blits bitmaps.
/// Invalidated chunks keep showing their old picture until they are re-rendered, and rendering
/// runs in parallel within a per-frame time budget, so editing and zooming never freeze the UI.
/// </summary>
public sealed class MapEditor
{
	public const int ChunkPixels = 256;

	public ProjectSession Session { get; }
	public MapDocument Map { get; }
	public string Path { get; set; }
	public UndoStack Undo { get; } = new();
	public MapRenderer Renderer { get; }

	sealed class ChunkEntry
	{
		public WriteableBitmap? Bitmap;
		public bool Dirty = true;
		/// <summary>When it was last shown (chunks not seen for a while are dropped when the cache is full).</summary>
		public long LastUsed;
		/// <summary>Animations drawn in this chunk and the frame each was drawn at.</summary>
		public (object key, int frame)[] Animations = [];
	}

	readonly Dictionary<(int band, int x, int y), ChunkEntry> _chunks = new();
	HashSet<MapObject> _live = new();
	long _useClock;

	/// <summary>Cached chunk pictures kept at most (256 KB each); the least recently shown go first.</summary>
	public const int MaxCachedChunks = 900;
	public int CachedChunks => _chunks.Count;

	/// <summary>The document changed in some way (redraw, refresh panels).</summary>
	public event Action? Changed;

	public MapEditor(ProjectSession session, MapDocument map, string path)
	{
		Session = session;
		Map = map;
		Path = path;
		Renderer = new MapRenderer(map, session.Project, session.Assets);
		UpdateBands();
		Undo.Applied += OnApplied;
		Undo.Changed += () => Changed?.Invoke();
		session.Assets.Loaded += InvalidateAll;
		session.ProjectChanged += InvalidateAll;
	}

	public void Detach()
	{
		Session.Assets.Loaded -= InvalidateAll;
		Session.ProjectChanged -= InvalidateAll;
	}

	public string FileName => System.IO.Path.GetFileName(Path);
	public bool IsDirty => Undo.IsDirty;

	// ---------------- editing ----------------

	public void Execute(IEditCommand command) => Undo.Execute(command);

	/// <summary>Records a command whose effect is already applied (and its chunks already invalidated).</summary>
	public void Record(IEditCommand command)
	{
		// strokes invalidate as they paint; object edits (drag, inspector) need their old and new spots redrawn
		if (command is IObjectCommand)
			OnApplied(command);
		Undo.Record(command);
	}

	void OnApplied(IEditCommand c)
	{
		switch (c)
		{
			case TerrainStroke t:
				InvalidateVertices(t.ChangedIndices, t.Layer);
				break;
			case TileStroke tl:
				InvalidateCells(tl.Layer, tl.ChangedIndices);
				break;
			case CompositeCommand composite:
				foreach (var inner in composite.Commands)
					OnApplied(inner);
				break;
			case IObjectCommand oc:
				foreach (var o in oc.AffectedStates)
					InvalidateObject(o);
				break;
			case IAffectsRendering { AffectsRendering: false }:
				break;
			case IDirtyCells dirty:
				foreach (var (x, y, w, h) in dirty.DirtyCells)
					InvalidateRect(x * Map.TileSize - Map.TileSize, y * Map.TileSize - Map.TileSize, (w + 2) * Map.TileSize, (h + 2) * Map.TileSize);
				break;
			default:
				InvalidateAll();
				break;
		}
	}

	// ---------------- bands: layers scrolling at their own speed ----------------

	/// <summary>
	/// A run of neighbouring layers that scroll alike, cached in chunks of its own so the canvas can move it with the
	/// camera (parallax). Without parallax (or with the preview off) there is one band holding every layer.
	/// </summary>
	public sealed record ChunkBand(int Index, (float x, float y) Parallax, IReadOnlySet<Layer>? Layers)
	{
		public bool Moves => Parallax is not (1f, 1f);
	}

	static readonly ChunkBand[] AllInOne = [new(0, (1f, 1f), null)];
	IReadOnlyList<ChunkBand> _bands = AllInOne;
	string _bandKey = "";

	/// <summary>Bands from the bottom up.</summary>
	public IReadOnlyList<ChunkBand> Bands => _bands;

	/// <summary>Shows parallax layers scrolling at their speed (otherwise everything scrolls like the map).</summary>
	public bool ParallaxPreview
	{
		get => _parallaxPreview;
		set
		{
			if (_parallaxPreview == value)
				return;
			_parallaxPreview = value;
			UpdateBands();
			Changed?.Invoke();
		}
	}
	bool _parallaxPreview = true;

	/// <summary>The layer (or group) shown at full strength while the others are faded (null: no highlight).</summary>
	public Layer? Highlight
	{
		get => _highlight;
		set
		{
			if (_highlight == value)
				return;
			_highlight = value;
			InvalidateAll();
		}
	}
	Layer? _highlight;

	/// <summary>How strong layers other than the highlighted one are drawn.</summary>
	public const float FadedOpacity = 0.25f;

	void UpdateBands()
	{
		var bands = new List<ChunkBand>();
		if (_parallaxPreview && Map.Layers.Any(l => l is not GroupLayer && l.HasParallax))
		{
			HashSet<Layer>? run = null;
			(float, float) speed = (1f, 1f);
			foreach (var layer in Map.Layers)
			{
				if (layer is GroupLayer)
					continue;
				var p = layer.TotalParallax;
				if (run == null || p != speed)
				{
					run = new HashSet<Layer>();
					speed = p;
					bands.Add(new ChunkBand(bands.Count, p, run));
				}
				run.Add(layer);
			}
		}
		var key = bands.Count == 0 ? "" : string.Join("|", bands.Select(b => $"{b.Parallax}:{string.Join(",", b.Layers!.Select(l => l.GetHashCode()))}"));
		if (key == _bandKey)
			return;
		_bandKey = key;
		_bands = bands.Count == 0 ? AllInOne : bands;
		_chunks.Clear();
	}

	/// <summary>How far a band is drawn off its place with the camera centred on <paramref name="center"/>.</summary>
	public (double x, double y) BandShift(ChunkBand band, double centerX, double centerY) => ParallaxShift(band.Parallax, centerX, centerY);

	/// <summary>How far a layer is drawn off its place by parallax (when previewed) with the camera centred there.</summary>
	public (double x, double y) ParallaxShift(Layer layer, double centerX, double centerY) =>
		_parallaxPreview ? ParallaxShift(layer.TotalParallax, centerX, centerY) : (0, 0);

	(double x, double y) ParallaxShift((float x, float y) parallax, double centerX, double centerY)
	{
		var (ox, oy) = Map.ParallaxOrigin;
		return ((centerX - ox) * (1 - parallax.x), (centerY - oy) * (1 - parallax.y));
	}

	// ---------------- chunk cache ----------------

	public int ChunksX => Math.Max(1, (Map.PixelWidth + ChunkPixels - 1) / ChunkPixels);
	public int ChunksY => Math.Max(1, (Map.PixelHeight + ChunkPixels - 1) / ChunkPixels);

	/// <summary>
	/// Sprites and tiles the canvas draws itself while they're dragged or turned; they're left out of the chunks.
	/// </summary>
	public IReadOnlyCollection<MapObject> LiveObjects => _live;

	public void SetLive(IEnumerable<MapObject> objects)
	{
		var next = objects.ToHashSet();
		if (next.SetEquals(_live))
			return;
		foreach (var o in _live)
			InvalidateObject(o);
		_live = next;
		foreach (var o in _live)
			InvalidateObject(o);
	}

	/// <summary>One object drawn live (null: none).</summary>
	public MapObject? LiveObject
	{
		get => _live.FirstOrDefault();
		set => SetLive(value != null ? [value] : []);
	}

	/// <summary>Maps chunk coordinates onto the map; false beyond a hard edge.</summary>
	public bool TryChunkKey(int chunkX, int chunkY, out (int x, int y) key)
	{
		if (Map.WrapX)
			chunkX = Image32.Mod(chunkX, ChunksX);
		if (Map.WrapY)
			chunkY = Image32.Mod(chunkY, ChunksY);
		key = (chunkX, chunkY);
		return chunkX >= 0 && chunkY >= 0 && chunkX < ChunksX && chunkY < ChunksY;
	}

	/// <summary>The last rendered picture of a chunk (possibly out of date), or null if it was never rendered.</summary>
	public WriteableBitmap? Chunk(int band, int chunkX, int chunkY)
	{
		if (!TryChunkKey(chunkX, chunkY, out var key) || !_chunks.TryGetValue((band, key.x, key.y), out var e))
			return null;
		e.LastUsed = _useClock;
		return e.Bitmap;
	}

	/// <summary>Drops the chunks shown longest ago once the cache holds too many (big maps, lots of panning).</summary>
	void TrimCache()
	{
		if (_chunks.Count <= MaxCachedChunks)
			return;
		foreach (var key in _chunks.OrderBy(kv => kv.Value.LastUsed).Take(_chunks.Count - MaxCachedChunks * 3 / 4).Select(kv => kv.Key).ToList())
			_chunks.Remove(key);
	}

	/// <summary>Picture and pixel buffers for rendering chunks, reused so panning and animations don't churn big arrays.</summary>
	readonly System.Collections.Concurrent.ConcurrentBag<(Image32 image, byte[] bgra)> _buffers = new();

	/// <summary>
	/// Renders missing or out-of-date chunks among <paramref name="wanted"/> (in order of priority),
	/// in parallel batches, until <paramref name="budget"/> runs out; then the never rendered ones among
	/// <paramref name="ahead"/> (just outside the view, so panning finds them ready). Returns true when some are still left.
	/// </summary>
	public bool RenderPending(IEnumerable<(int band, int x, int y)> wanted, TimeSpan budget, long time = 0,
		IEnumerable<(int band, int x, int y)>? ahead = null)
	{
		_useClock++;
		var todo = new List<(int band, int x, int y)>();
		var seen = new HashSet<(int, int, int)>();
		foreach (var (band, cx, cy) in wanted)
			if (band < _bands.Count && TryChunkKey(cx, cy, out var key) && seen.Add((band, key.x, key.y))
			    && (!_chunks.TryGetValue((band, key.x, key.y), out var e) || e.Dirty))
				todo.Add((band, key.x, key.y));
		foreach (var (band, cx, cy) in ahead ?? [])
			if (band < _bands.Count && TryChunkKey(cx, cy, out var key) && seen.Add((band, key.x, key.y))
			    && !_chunks.ContainsKey((band, key.x, key.y)))
				todo.Add((band, key.x, key.y));
		if (todo.Count == 0)
			return false;

		var clock = System.Diagnostics.Stopwatch.StartNew();
		// one chunk at a time on a single thread (the browser), so a frame overruns its budget by one chunk at most
		int batch = Math.Max(1, Environment.ProcessorCount);
		int done = 0;
		while (done < todo.Count && (done == 0 || clock.Elapsed < budget))
		{
			var slice = todo.Skip(done).Take(batch).ToArray();
			var buffers = new (Image32 image, byte[] bgra)[slice.Length];
			var animations = new (object, int)[slice.Length][];
			// the map is only read here, and the UI thread waits, so nothing edits it meanwhile
			Parallel.For(0, slice.Length, i =>
			{
				var seen = new Dictionary<object, int>();
				var band = _bands[slice[i].band];
				var highlight = _highlight;
				var options = new RenderOptions
				{
					IncludeObjects = true,
					SkipObject = _live.Count > 0 ? _live.Contains : null,
					Time = time,
					Animated = (key, frame) => seen[key] = frame,
					Layers = band.Layers != null ? band.Layers.Contains : null,
					Fade = highlight != null ? l => l.IsIn(highlight) ? 1f : FadedOpacity : null,
				};
				if (_buffers.TryTake(out var buffer))
					Array.Clear(buffer.image.Pixels);
				else
					buffer = (new Image32(ChunkPixels, ChunkPixels), new byte[ChunkPixels * ChunkPixels * 4]);
				Renderer.Render(buffer.image, slice[i].x * ChunkPixels, slice[i].y * ChunkPixels, options);
				AssetStore.ToPremultipliedBgra(buffer.image, buffer.bgra);
				buffers[i] = buffer;
				animations[i] = seen.Select(kv => (kv.Key, kv.Value)).ToArray();
			});
			for (int i = 0; i < slice.Length; i++)
			{
				if (!_chunks.TryGetValue(slice[i], out var e))
					_chunks[slice[i]] = e = new ChunkEntry();
				// a chunk drawn again (edits, animations) keeps its bitmap
				if (e.Bitmap != null)
					AssetStore.CopyInto(e.Bitmap, buffers[i].bgra);
				else
					e.Bitmap = AssetStore.ToBitmap(ChunkPixels, ChunkPixels, buffers[i].bgra);
				_buffers.Add(buffers[i]);
				e.Dirty = false;
				e.Animations = animations[i];
				e.LastUsed = _useClock;
			}
			done += slice.Length;
		}
		TrimCache();
		return done < todo.Count;
	}

	/// <summary>
	/// Marks visible chunks whose animations have moved on to another frame. Returns true when any of
	/// them is animated at all (so the caller keeps ticking).
	/// </summary>
	public bool AdvanceAnimations(IEnumerable<(int band, int x, int y)> visible, long time)
	{
		bool any = false;
		foreach (var (band, cx, cy) in visible)
		{
			if (!TryChunkKey(cx, cy, out var key) || !_chunks.TryGetValue((band, key.x, key.y), out var e) || e.Animations.Length == 0)
				continue;
			any = true;
			if (e.Dirty)
				continue;
			foreach (var (anim, frame) in e.Animations)
			{
				int now = anim is IFrameClock clock ? clock.FrameAt(time) : frame;
				if (now != frame)
				{
					e.Dirty = true;
					break;
				}
			}
		}
		return any;
	}

	void MarkDirty(int cx, int cy)
	{
		for (int band = 0; band < _bands.Count; band++)
			if (_chunks.TryGetValue((band, cx, cy), out var e))
				e.Dirty = true;
		// the same area of the overview (a chunk spans ChunkPixels / TileSize cells)
		int cells = Math.Max(1, ChunkPixels / Math.Max(1, Map.TileSize));
		MarkOverview(cx * cells, cy * cells, cells, cells);
	}

	// ---------------- overview: one pixel per cell, for zooming far out on big maps ----------------

	const int OverviewBlock = 64;
	WriteableBitmap? _overviewBitmap;
	bool[] _overviewDirty = [];
	int _overviewBlocksX;

	void MarkOverview(int cellX, int cellY, int w, int h)
	{
		if (_overviewBitmap == null || _overviewBlocksX == 0)
			return;
		int blocksY = _overviewDirty.Length / _overviewBlocksX;
		int bx0 = Math.Max(0, cellX / OverviewBlock), by0 = Math.Max(0, cellY / OverviewBlock);
		int bx1 = Math.Min(_overviewBlocksX - 1, (cellX + w - 1) / OverviewBlock), by1 = Math.Min(blocksY - 1, (cellY + h - 1) / OverviewBlock);
		for (int by = by0; by <= by1; by++)
			for (int bx = bx0; bx <= bx1; bx++)
				_overviewDirty[by * _overviewBlocksX + bx] = true;
	}

	/// <summary>
	/// The map at one pixel per cell, kept up to date: only the 64 x 64-cell blocks touched by edits are drawn again.
	/// The canvas shows it instead of chunks when zoomed far out.
	/// </summary>
	public WriteableBitmap Overview()
	{
		if (_overviewBitmap == null || _overviewBitmap.PixelSize.Width != Map.Width || _overviewBitmap.PixelSize.Height != Map.Height)
		{
			_overviewBlocksX = (Map.Width + OverviewBlock - 1) / OverviewBlock;
			_overviewDirty = new bool[_overviewBlocksX * ((Map.Height + OverviewBlock - 1) / OverviewBlock)];
			Array.Fill(_overviewDirty, true);
			_overviewBitmap = new WriteableBitmap(new Avalonia.PixelSize(Map.Width, Map.Height), new Avalonia.Vector(96, 96),
				Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
		}
		var dirty = Enumerable.Range(0, _overviewDirty.Length).Where(i => _overviewDirty[i]).ToList();
		if (dirty.Count == 0)
			return _overviewBitmap;
		var blocks = new (int x, int y, int w, int h, byte[] bgra)[dirty.Count];
		Parallel.For(0, dirty.Count, k =>
		{
			int i = dirty[k], x = i % _overviewBlocksX * OverviewBlock, y = i / _overviewBlocksX * OverviewBlock;
			var block = new Image32(Math.Min(OverviewBlock, Map.Width - x), Math.Min(OverviewBlock, Map.Height - y));
			Renderer.RenderOverview(block, x, y);
			blocks[k] = (x, y, block.Width, block.Height, AssetStore.ToPremultipliedBgra(block));
		});
		foreach (int i in dirty)
			_overviewDirty[i] = false;
		using var fb = _overviewBitmap.Lock();
		foreach (var (x, y, w, h, bgra) in blocks)
			for (int row = 0; row < h; row++)
				System.Runtime.InteropServices.Marshal.Copy(bgra, row * w * 4, fb.Address + (y + row) * fb.RowBytes + x * 4, w * 4);
		return _overviewBitmap;
	}

	/// <summary>Marks the chunks under a world rectangle (wrapping on wrapping axes) for re-rendering.</summary>
	public void InvalidateRect(double x, double y, double w, double h)
	{
		const int Step = 64;
		var keys = new HashSet<(int, int)>();
		for (double py = y; ; py = Math.Min(py + Step, y + h))
		{
			for (double px = x; ; px = Math.Min(px + Step, x + w))
			{
				int wx = (int)Math.Floor(px), wy = (int)Math.Floor(py);
				if (Map.WrapX)
					wx = Image32.Mod(wx, Map.PixelWidth);
				if (Map.WrapY)
					wy = Image32.Mod(wy, Map.PixelHeight);
				keys.Add((FloorDiv(wx, ChunkPixels), FloorDiv(wy, ChunkPixels)));
				if (px >= x + w)
					break;
			}
			if (py >= y + h)
				break;
		}
		foreach (var (cx, cy) in keys)
			MarkDirty(cx, cy);
		Changed?.Invoke();
	}

	/// <summary>Re-renders where an object (in the given state) is drawn.</summary>
	public void InvalidateObject(MapObject o)
	{
		if (!o.IsImage)
		{
			Changed?.Invoke(); // shapes are drawn live
			return;
		}
		var (x, y, w, h) = ObjectEditing.Bounds(o, Session.SpriteSize);
		// commands hand over copies of objects' states: find the layer by id (gone: anywhere it might have been)
		var layer = Map.LayerOf(o) ?? Map.LayersOf<ObjectLayer>().FirstOrDefault(l => l.Objects.Any(x => x.Id == o.Id));
		if (layer == null && Map.LayersOf<ObjectLayer>().Any(l => l.TotalOffset != (0, 0)))
		{
			foreach (var ol in Map.LayersOf<ObjectLayer>())
			{
				var (lx, ly) = ol.TotalOffset;
				InvalidateRect(x - 1 + lx, y - 1 + ly, w + 2, h + 2);
			}
			return;
		}
		var (ox, oy) = OffsetOf(layer);
		InvalidateRect(x - 1 + ox, y - 1 + oy, w + 2, h + 2);
	}

	/// <summary>How far a layer's pictures are drawn off their cells.</summary>
	static (int x, int y) OffsetOf(Layer? layer) =>
		layer == null || Core.Plugins.Registry.For(layer).DrawsOffset ? (0, 0) : layer.TotalOffset;

	/// <summary>Drops the chunks around changed vertices (a vertex affects the 4 cells touching it).</summary>
	public void InvalidateVertices(IEnumerable<int> vertexIndices, Layer? layer = null)
	{
		int ts = Map.TileSize;
		var (ox, oy) = OffsetOf(layer);
		if (ox != 0 || oy != 0)
		{
			foreach (var i in vertexIndices)
			{
				int vx = i % Map.CornersW, vy = i / Map.CornersW;
				InvalidateRect(vx * ts - ts + ox, vy * ts - ts + oy, 2 * ts, 2 * ts);
			}
			return;
		}
		foreach (var i in vertexIndices)
		{
			int vx = i % Map.CornersW, vy = i / Map.CornersW;
			for (int dy = -1; dy <= 0; dy++)
			for (int dx = -1; dx <= 0; dx++)
			{
				int cx = Map.WrapX ? Image32.Mod(vx + dx, Map.Width) : Math.Max(0, vx + dx);
				int cy = Map.WrapY ? Image32.Mod(vy + dy, Map.Height) : Math.Max(0, vy + dy);
				MarkDirty(cx * ts / ChunkPixels, cy * ts / ChunkPixels);
			}
		}
		Changed?.Invoke();
	}

	/// <summary>Drops the chunks a changed tile cell draws into (big tiles reach up and right).</summary>
	public void InvalidateCells(TileLayer layer, IEnumerable<int> cellIndices)
	{
		int ts = Map.TileSize;
		int maxW = ts, maxH = ts;
		foreach (var id in layer.Tilesets)
			if (Session.Project.Tileset(id) is { } set)
			{
				maxW = Math.Max(maxW, set.TileWidth);
				maxH = Math.Max(maxH, set.TileHeight);
			}
		var (ox, oy) = OffsetOf(layer);
		foreach (var i in cellIndices)
		{
			int cx = i % Map.Width, cy = i / Map.Width;
			int x0 = cx * ts + ox, x1 = x0 + maxW - 1, y1 = (cy + 1) * ts - 1 + oy, y0 = y1 - maxH + 1;
			for (int y = FloorDiv(y0, ChunkPixels); y <= FloorDiv(y1, ChunkPixels); y++)
				for (int x = FloorDiv(x0, ChunkPixels); x <= FloorDiv(x1, ChunkPixels); x++)
					MarkDirty(Map.WrapX ? Image32.Mod(x, ChunksX) : x, Map.WrapY ? Image32.Mod(y, ChunksY) : y);
		}
		Changed?.Invoke();
	}

	/// <summary>Everything needs re-rendering (old pictures stay up until then). A resize starts afresh.</summary>
	public void InvalidateAll()
	{
		Renderer.ForgetAverages();
		Array.Fill(_overviewDirty, true);
		UpdateBands();
		if (_chunks.Keys.Any(k => k.x >= ChunksX || k.y >= ChunksY))
			_chunks.Clear();
		foreach (var e in _chunks.Values)
			e.Dirty = true;
		Changed?.Invoke();
	}

	public void NotifyChanged() => Changed?.Invoke();

	static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

	// ---------------- files ----------------

	public async Task SaveAsync()
	{
		ObjectTemplates.RefreshOverrides(Map, Session.Project);
		await Session.Workspace.WriteAsync(Path, MapFile.Write(Map));
		Undo.MarkSaved();
	}

	/// <summary>Runs an export profile on this map and writes the files. Returns the written paths.</summary>
	public async Task<IReadOnlyList<string>> ExportAsync(ExportProfile profile)
	{
		await Session.Assets.EnsureAsync(AssetStore.PathsFor(Map, Session.Project));
		var files = Exporter.Run(profile, Map, Session.Project, Session.Assets);
		foreach (var f in files)
			await Session.Workspace.WriteAsync(f.Path, f.Data);
		return files.Select(f => f.Path).ToList();
	}
}
