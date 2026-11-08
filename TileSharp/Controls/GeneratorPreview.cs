using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;

namespace TileSharp.Controls;

/// <summary>
/// The Generate view's preview: look around the generated map. Wheel zooms around the pointer, dragging pans,
/// double-click (or Home) fits. Zoomed out it shows the overview (one pixel per cell); zoomed in, the visible
/// part is rendered for real in 256 px chunks, a few per frame, so even maps of millions of cells stay smooth.
/// Regenerating keeps the camera when the size didn't change, so you can tweak the rules while looking at one spot.
/// </summary>
public sealed class GeneratorPreview : Control
{
	public static readonly StyledProperty<GeneratorTabViewModel?> SourceProperty =
		AvaloniaProperty.Register<GeneratorPreview, GeneratorTabViewModel?>(nameof(Source));

	const int ChunkPixels = 256;
	const int MaxChunks = 300;
	static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(14);
	static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#1E1F22"));
	static readonly IPen EdgePen = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1);

	GeneratorTabViewModel? _source;
	MapDocument? _map;
	MapRenderer? _renderer;
	readonly Dictionary<(int, int), (Bitmap bitmap, long used)> _chunks = new();
	long _frame;
	(int w, int h, int ts) _lastSize;
	bool _fitted;
	Point _mouse;
	bool _inside, _panning;
	Point _panStart, _panCenter;

	public GeneratorPreview()
	{
		ClipToBounds = true;
		Focusable = true;
		Cursor = new Cursor(StandardCursorType.Hand);
	}

	public GeneratorTabViewModel? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

	/// <summary>Camera: the world pixel at the centre, and screen pixels per world pixel.</summary>
	public Point Center { get; private set; }
	public double Zoom { get; private set; } = 1;
	public int RenderedChunks => _chunks.Count;
	/// <summary>Whether the real rendering is shown (rather than the overview).</summary>
	public bool ShowsDetail => _map != null && _map.TileSize * Zoom >= 2;
	public string ZoomText => $"{Zoom * 100:0.#}%";

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property != SourceProperty)
			return;
		if (_source != null)
			_source.PropertyChanged -= OnSourceChanged;
		_source = Source;
		if (_source != null)
			_source.PropertyChanged += OnSourceChanged;
		TakeMap();
	}

	void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(GeneratorTabViewModel.Generated) or nameof(GeneratorTabViewModel.PreviewBitmap))
			TakeMap();
	}

	/// <summary>A new map was generated: drop the old chunks; fit only when its size changed.</summary>
	void TakeMap()
	{
		_map = _source?.Generated;
		_chunks.Clear();
		_renderer = _map != null && _source != null ? new MapRenderer(_map, _source.Session.Project, _source.Session.Assets) : null;
		if (_map != null)
		{
			var size = (_map.Width, _map.Height, _map.TileSize);
			if (size != _lastSize || !_fitted)
			{
				_lastSize = size;
				Fit();
			}
		}
		InvalidateVisual();
	}

	/// <summary>The whole map in view.</summary>
	public void Fit()
	{
		if (_map == null || Bounds.Width <= 0)
			return;
		Zoom = Math.Clamp(Math.Min((Bounds.Width - 40) / _map.PixelWidth, (Bounds.Height - 80) / _map.PixelHeight), 1 / 256.0, 8);
		Center = new Point(_map.PixelWidth / 2.0, _map.PixelHeight / 2.0);
		_fitted = true;
		Changed();
	}

	/// <summary>Sets the camera (zoom buttons, tests).</summary>
	public void SetView(Point center, double zoom)
	{
		Center = center;
		Zoom = Math.Clamp(zoom, 1 / 256.0, 8);
		_fitted = true;
		Changed();
	}

	/// <summary>Zooms by a factor around a screen point (the view's centre if none).</summary>
	public void ZoomBy(double factor, Point? around = null)
	{
		var at = around ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
		var before = ScreenToWorld(at);
		Zoom = Math.Clamp(Zoom * factor, 1 / 256.0, 8);
		Center = new Point(before.X - (at.X - Bounds.Width / 2) / Zoom, before.Y - (at.Y - Bounds.Height / 2) / Zoom);
		Changed();
	}

	/// <summary>Raised when the camera moves (the zoom readout follows it).</summary>
	public event Action? ViewChanged;

	void Changed()
	{
		ViewChanged?.Invoke();
		InvalidateVisual();
	}

	protected override void OnSizeChanged(SizeChangedEventArgs e)
	{
		base.OnSizeChanged(e);
		if (!_fitted)
			Fit();
	}

	Point WorldToScreen(Point p) => new((p.X - Center.X) * Zoom + Bounds.Width / 2, (p.Y - Center.Y) * Zoom + Bounds.Height / 2);
	Point ScreenToWorld(Point p) => new((p.X - Bounds.Width / 2) / Zoom + Center.X, (p.Y - Bounds.Height / 2) / Zoom + Center.Y);

	// ------------------------------------------------------------------ drawing

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Backdrop, new Rect(Bounds.Size));
		if (_map is not { } map || _source?.PreviewBitmap is not { } overview)
			return;
		var whole = new Rect(WorldToScreen(new Point(0, 0)), WorldToScreen(new Point(map.PixelWidth, map.PixelHeight)));
		// the overview first: everything, at one pixel per cell (also under chunks still being rendered)
		using (ctx.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = ShowsDetail ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
			ctx.DrawImage(overview, new Rect(0, 0, overview.PixelSize.Width, overview.PixelSize.Height), whole);
		if (ShowsDetail && _renderer != null)
			DrawDetail(ctx, map);
		ctx.DrawRectangle(null, EdgePen, whole);
	}

	/// <summary>Shows the cell under the pointer in the status line.</summary>
	void UpdateHover()
	{
		if (_source == null || _map is not { } map)
			return;
		var w = ScreenToWorld(_mouse);
		int cx = (int)Math.Floor(w.X / map.TileSize), cy = (int)Math.Floor(w.Y / map.TileSize);
		_source.HoverText = cx >= 0 && cy >= 0 && cx < map.Width && cy < map.Height ? $"cell {cx}, {cy}" : "";
	}

	void DrawDetail(DrawingContext ctx, MapDocument map)
	{
		_frame++;
		var tl = ScreenToWorld(new Point(0, 0));
		var br = ScreenToWorld(new Point(Bounds.Width, Bounds.Height));
		int cx0 = Math.Max(0, (int)Math.Floor(tl.X / ChunkPixels)), cy0 = Math.Max(0, (int)Math.Floor(tl.Y / ChunkPixels));
		int cx1 = Math.Min((map.PixelWidth - 1) / ChunkPixels, (int)Math.Floor(br.X / ChunkPixels));
		int cy1 = Math.Min((map.PixelHeight - 1) / ChunkPixels, (int)Math.Floor(br.Y / ChunkPixels));
		var visible = new List<(int x, int y)>();
		for (int y = cy0; y <= cy1; y++)
			for (int x = cx0; x <= cx1; x++)
				visible.Add((x, y));

		// render the missing ones nearest the middle first, in parallel, within the frame budget
		var focus = ScreenToWorld(_inside ? _mouse : new Point(Bounds.Width / 2, Bounds.Height / 2));
		var todo = visible.Where(k => !_chunks.ContainsKey(k))
			.OrderBy(k => Math.Abs((k.x + 0.5) * ChunkPixels - focus.X) + Math.Abs((k.y + 0.5) * ChunkPixels - focus.Y)).ToList();
		var clock = System.Diagnostics.Stopwatch.StartNew();
		int done = 0, batch = Math.Max(2, Environment.ProcessorCount);
		var renderer = _renderer!;
		while (done < todo.Count && (done == 0 || clock.Elapsed < Budget))
		{
			var slice = todo.Skip(done).Take(batch).ToArray();
			var pixels = new byte[slice.Length][];
			Parallel.For(0, slice.Length, i =>
			{
				var img = new Image32(ChunkPixels, ChunkPixels);
				renderer.Render(img, slice[i].x * ChunkPixels, slice[i].y * ChunkPixels, new Core.Rendering.RenderOptions { IncludeObjects = true });
				pixels[i] = AssetStore.ToPremultipliedBgra(img);
			});
			for (int i = 0; i < slice.Length; i++)
				_chunks[slice[i]] = (AssetStore.ToBitmap(ChunkPixels, ChunkPixels, pixels[i]), _frame);
			done += slice.Length;
		}
		if (done < todo.Count)
			Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Background);

		using (ctx.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = Zoom >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
			foreach (var key in visible)
			{
				if (!_chunks.TryGetValue(key, out var chunk))
					continue;
				_chunks[key] = (chunk.bitmap, _frame);
				double w = Math.Min(ChunkPixels, map.PixelWidth - key.x * ChunkPixels), h = Math.Min(ChunkPixels, map.PixelHeight - key.y * ChunkPixels);
				var dst = new Rect(WorldToScreen(new Point(key.x * ChunkPixels, key.y * ChunkPixels)), new Size(w * Zoom, h * Zoom));
				ctx.DrawImage(chunk.bitmap, new Rect(0, 0, w, h), dst);
			}

		// keep memory bounded while looking around a big map
		if (_chunks.Count > MaxChunks)
			foreach (var key in _chunks.OrderBy(kv => kv.Value.used).Take(_chunks.Count - MaxChunks * 3 / 4).Select(kv => kv.Key).ToList())
				_chunks.Remove(key);
	}

	// ------------------------------------------------------------------ input

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		if (e.ClickCount == 2)
		{
			Fit();
			return;
		}
		_panning = true;
		_panStart = e.GetPosition(this);
		_panCenter = Center;
		e.Pointer.Capture(this);
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		_mouse = e.GetPosition(this);
		_inside = true;
		if (_panning)
		{
			Center = _panCenter - (_mouse - _panStart) / Zoom;
			Changed();
		}
		UpdateHover();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		_panning = false;
		e.Pointer.Capture(null);
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_inside = false;
		if (_source != null)
			_source.HoverText = "";
		InvalidateVisual();
	}

	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		ZoomBy(Math.Pow(1.25, e.Delta.Y), e.GetPosition(this));
		e.Handled = true;
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		switch (e.Key)
		{
			case Key.Home:
				Fit();
				break;
			case Key.OemPlus or Key.Add:
				ZoomBy(1.25);
				break;
			case Key.OemMinus or Key.Subtract:
				ZoomBy(0.8);
				break;
			default:
				return;
		}
		e.Handled = true;
	}
}
