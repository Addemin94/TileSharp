using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;

namespace TileSharp.Controls;

/// <summary>
/// The map view: camera, chunked rendering, object shapes and selection. Everything a click does is up
/// to the active <see cref="MapTool"/> (built-in or from a plugin). Along wrapping axes the map repeats
/// forever (when Seamless is on), so editing across the map's edge just works.
/// The middle mouse button (and the right one, unless the tool uses it) or Space+drag pans; the wheel zooms.
/// </summary>
public sealed class MapCanvas : Control
{
	MainViewModel? _vm;
	MapTabViewModel? _tab;

	public MainViewModel? ViewModel
	{
		get => _vm;
		set
		{
			if (_vm != null)
			{
				_vm.Redraw -= InvalidateVisual;
				_vm.FitRequested -= FitMap;
				_vm.PropertyChanged -= OnVmPropertyChanged;
			}
			_vm = value;
			if (_vm != null)
			{
				_vm.Redraw += InvalidateVisual;
				_vm.FitRequested += FitMap;
				_vm.PropertyChanged += OnVmPropertyChanged;
				_toolContext = new ToolContext(_vm, this);
			}
			SwitchTab(_vm?.ActiveTab);
		}
	}

	MapTabViewModel? Tab => _tab;
	MapEditor? Editor => _tab?.Editor;
	MapDocument? Map => _tab?.Map;
	AssetStore? Assets => _tab?.Session.Assets;

	public double Zoom { get; private set; } = 2;
	public Point Center { get; private set; }

	// interaction state
	bool _panning, _spaceDown, _mouseInside, _toolActive;
	Point _panStartScreen, _panStartCenter, _mouseWorld;
	KeyModifiers _modifiers;
	ToolContext? _toolContext;
	MapTool? _activeTool;

	/// <summary>Pointer position in map pixels, for tools.</summary>
	public Point MouseWorld => _mouseWorld;
	public bool MouseInside => _mouseInside && !_panning;
	public KeyModifiers Modifiers => _modifiers;

	static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#1E1F22"));
	static readonly IPen SeamPen = new Pen(new SolidColorBrush(Color.FromArgb(150, 242, 197, 92)), 1, new DashStyle([4, 4], 0));
	static readonly IPen HardEdgePen = new Pen(new SolidColorBrush(Color.FromArgb(220, 219, 92, 92)), 1.5);
	static readonly IBrush GridBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
	static readonly Color AccentColor = Color.Parse("#3574F0");
	static readonly IPen SelectPen = new Pen(new SolidColorBrush(AccentColor), 1.5);
	static readonly IBrush HandleFill = Brushes.White;
	static readonly IBrush LabelBack = new SolidColorBrush(Color.FromArgb(200, 30, 31, 34));
	static readonly Color CircleColor = Color.Parse("#4FC1E9"), PointColor = Color.Parse("#5FB865"), RectColor = Color.Parse("#E5A54B");
	static readonly Color PolygonColor = Color.Parse("#C77DDB"), PathColor = Color.Parse("#E8E06A");
	static readonly Typeface LabelFace = new("Inter");
	static ImageBrush? _checker;

	public MapCanvas()
	{
		Focusable = true;
		ClipToBounds = true;
		RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
	}

	void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(MainViewModel.ActiveTab))
			SwitchTab(_vm?.ActiveTab);
		else if (e.PropertyName == nameof(MainViewModel.Tool))
		{
			// a tool change abandons whatever the old tool was doing (also between clicks, e.g. a half-drawn polygon)
			if (_activeTool != null && _toolContext != null)
				_activeTool.Cancel(_toolContext);
			_toolActive = false;
			_activeTool = _vm?.Tool;
		}
	}

	void SwitchTab(MapTabViewModel? tab)
	{
		if (_tab != null)
		{
			_tab.Center = Center;
			_tab.Zoom = Zoom;
			_tab.Editor.Changed -= CollisionOutdated;
			_tab.Session.CollisionChanged -= CollisionOutdated;
		}
		CancelInteraction();
		_tab = tab;
		_collision = null;
		if (tab != null)
		{
			tab.Editor.Changed += CollisionOutdated;
			tab.Session.CollisionChanged += CollisionOutdated;
		}
		if (tab != null)
		{
			if (!tab.CameraInitialised)
			{
				tab.CameraInitialised = true;
				Center = new Point(tab.Map.PixelWidth / 2.0, tab.Map.PixelHeight / 2.0);
				Zoom = 2;
				if (Bounds.Width > 0)
					FitMap();
				else
					_fitOnLayout = true;
			}
			else
			{
				Center = tab.Center;
				Zoom = tab.Zoom;
			}
		}
		UpdateZoomText();
		InvalidateVisual();
	}

	void CancelInteraction()
	{
		if (_activeTool != null && _toolContext != null && _tab != null)
			_activeTool.Cancel(_toolContext);
		if (_tab != null)
			_tab.Editor.LiveObject = null;
		_toolActive = false;
		_panning = false;
	}

	// ------------------------------------------------------------- camera

	public Point ScreenToWorld(Point p) => new((p.X - Bounds.Width / 2) / Zoom + Center.X, (p.Y - Bounds.Height / 2) / Zoom + Center.Y);
	public Point WorldToScreen(Point w) => new((w.X - Center.X) * Zoom + Bounds.Width / 2, (w.Y - Center.Y) * Zoom + Bounds.Height / 2);

	/// <summary>Zooms so the whole map fits the view.</summary>
	public void FitMap()
	{
		if (Map is not { } m || Bounds.Width <= 0)
			return;
		double z = Math.Min((Bounds.Width - 120) / m.PixelWidth, (Bounds.Height - 120) / m.PixelHeight);
		// snap to a power of two for crisp pixels
		z = Math.Pow(2, Math.Floor(Math.Log2(Math.Max(z, 0.05))));
		SetView(new Point(m.PixelWidth / 2.0, m.PixelHeight / 2.0), z);
	}

	public void SetView(Point center, double zoom)
	{
		Zoom = Math.Clamp(zoom, 1 / 32.0, 16);
		Center = center;
		WrapCenter();
		UpdateZoomText();
		InvalidateVisual();
	}

	void UpdateZoomText()
	{
		if (_vm != null)
			_vm.ZoomText = _tab != null ? $"{Zoom * 100:0}%" : "";
	}

	bool _fitOnLayout;

	protected override void OnSizeChanged(SizeChangedEventArgs e)
	{
		base.OnSizeChanged(e);
		if (_fitOnLayout && _tab != null && Bounds.Width > 0)
		{
			_fitOnLayout = false;
			FitMap(); // the first layout pass after opening a map
		}
	}

	bool Seamless => _tab?.Seamless ?? true;

	/// <summary>Keeps the camera inside one copy of the map along wrapping axes (no float drift).</summary>
	void WrapCenter()
	{
		if (Map is not { } d)
			return;
		double x = Center.X, y = Center.Y;
		if (d.WrapX && Seamless)
			x = ((x % d.PixelWidth) + d.PixelWidth) % d.PixelWidth;
		if (d.WrapY && Seamless)
			y = ((y % d.PixelHeight) + d.PixelHeight) % d.PixelHeight;
		if (x != Center.X || y != Center.Y)
		{
			var shift = new Point(x - Center.X, y - Center.Y);
			Center = new Point(x, y);
			_mouseWorld += shift;
			_panStartCenter += shift;
		}
	}

	Rect VisibleWorld() => new(ScreenToWorld(new Point(0, 0)), ScreenToWorld(new Point(Bounds.Width, Bounds.Height)));

	/// <summary>Offsets (multiples of the map size) at which copies of the map are visible.</summary>
	/// <summary>The copies of something drawn <paramref name="shift"/> off its place (a layer's offset and parallax).</summary>
	IEnumerable<Point> Copies(Rect view, double margin, Vector shift) =>
		shift == default ? Copies(view, margin) : Copies(view.Translate(-shift), margin).Select(p => p + shift);

	/// <summary>
	/// How far a layer is drawn off its place: its offset (with its groups') and, while parallax is previewed, how far
	/// it has scrolled behind or ahead of the map. Tools work in the current layer's own place.
	/// </summary>
	public Vector LayerShift(Layer? layer)
	{
		if (layer == null || Editor is not { } ed)
			return default;
		var (ox, oy) = Core.Plugins.Registry.For(layer).DrawsOffset ? (0, 0) : layer.TotalOffset;
		var (px, py) = ed.ParallaxShift(layer, Center.X, Center.Y);
		return new Vector(ox + Math.Round(px), oy + Math.Round(py));
	}

	/// <summary>The current layer's shift: tools see the map from where that layer is drawn.</summary>
	public Vector ToolShift => LayerShift(Tab?.ActiveLayer);

	IEnumerable<Point> Copies(Rect view, double margin = 64)
	{
		var d = Map!;
		int kx0 = 0, kx1 = 0, ky0 = 0, ky1 = 0;
		if (d.WrapX && Seamless)
		{
			kx0 = (int)Math.Floor((view.Left - margin) / d.PixelWidth);
			kx1 = (int)Math.Floor((view.Right + margin) / d.PixelWidth);
		}
		if (d.WrapY && Seamless)
		{
			ky0 = (int)Math.Floor((view.Top - margin) / d.PixelHeight);
			ky1 = (int)Math.Floor((view.Bottom + margin) / d.PixelHeight);
		}
		for (int ky = ky0; ky <= ky1; ky++)
			for (int kx = kx0; kx <= kx1; kx++)
				yield return new Point(kx * d.PixelWidth, ky * d.PixelHeight);
	}

	// ------------------------------------------------------------- drawing

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Backdrop, new Rect(Bounds.Size));
		if (Editor is not { } ed || _vm is not { } vm || Tab is not { } tab)
			return;
		var d = ed.Map;
		var view = VisibleWorld();
		var transform = Matrix.CreateTranslation(-Center.X, -Center.Y) * Matrix.CreateScale(Zoom, Zoom)
			* Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2);

		using (ctx.PushTransform(transform))
		{
			DrawMapBackdrop(ctx, d, view);
			DrawChunks(ctx, ed, view);
			DrawSprites(ctx, tab, view);
			if (vm.ShowCollision && !UseOverview(ed, view))
				DrawCollision(ctx, tab, view);
			if (tab.ShowGrid && d.TileSize * Zoom >= 6)
				DrawGrid(ctx, d, view);
			DrawEdges(ctx, d, view);
			if (vm.Tool is { } tool && _toolContext != null && !_panning)
				using (ctx.PushTransform(Matrix.CreateTranslation(ToolShift)))
					tool.RenderWorld(_toolContext, ctx);
		}
		// overlays in screen space so lines and labels stay crisp at any zoom
		DrawShapes(ctx, tab, view);
		DrawSelection(ctx, tab, view);
		if (vm.Tool is { } overlayTool && _toolContext != null && !_panning)
			overlayTool.RenderOverlay(_toolContext, ctx);
		if (vm.ShowMinimap)
			DrawMinimap(ctx, ed, view);
	}

	// ------------------------------------------------------------- minimap

	static readonly IBrush MinimapBack = new SolidColorBrush(Color.FromArgb(220, 30, 31, 34));
	static readonly IPen MinimapFrame = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1);
	static readonly IPen MinimapView = new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 1.5);
	bool _minimapDrag;

	/// <summary>Where the minimap sits (top right), and the map's place in it.</summary>
	(Rect box, Rect map) MinimapLayout(MapDocument d)
	{
		const double max = 180;
		double k = Math.Min(max / d.Width, max / d.Height);
		double w = Math.Max(24, d.Width * k), h = Math.Max(24, d.Height * k);
		var box = new Rect(Bounds.Width - w - 20, 64, w + 8, h + 8);
		return (box, new Rect(box.X + 4, box.Y + 4, d.Width * k, d.Height * k));
	}

	/// <summary>The whole map, one pixel per cell, with the part in view outlined.</summary>
	void DrawMinimap(DrawingContext ctx, MapEditor ed, Rect view)
	{
		var d = ed.Map;
		var (box, map) = MinimapLayout(d);
		ctx.DrawRectangle(MinimapBack, MinimapFrame, box, 6, 6);
		using (ctx.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
			ctx.DrawImage(ed.Overview(), new Rect(0, 0, d.Width, d.Height), map);
		double kx = map.Width / Math.Max(1, d.PixelWidth), ky = map.Height / Math.Max(1, d.PixelHeight);
		// the view round its centre, wrapped into the map on wrapping axes
		double cx = d.WrapX ? Core.Imaging.Image32.Mod((int)Math.Floor(view.Center.X), d.PixelWidth) : view.Center.X;
		double cy = d.WrapY ? Core.Imaging.Image32.Mod((int)Math.Floor(view.Center.Y), d.PixelHeight) : view.Center.Y;
		var frame = new Rect(map.X + (cx - view.Width / 2) * kx, map.Y + (cy - view.Height / 2) * ky, view.Width * kx, view.Height * ky).Intersect(box.Deflate(1));
		if (frame.Width > 0 && frame.Height > 0)
			ctx.DrawRectangle(null, MinimapView, frame);
	}

	/// <summary>Centres the view on the map point under a minimap position; false when it's not on the minimap.</summary>
	bool MinimapJump(Point screen, bool force = false)
	{
		if (Editor is not { } ed || _vm is not { ShowMinimap: true })
			return false;
		var (box, map) = MinimapLayout(ed.Map);
		if (!force && !box.Contains(screen))
			return false;
		double fx = Math.Clamp((screen.X - map.X) / Math.Max(1, map.Width), 0, 1), fy = Math.Clamp((screen.Y - map.Y) / Math.Max(1, map.Height), 0, 1);
		Center = new Point(fx * ed.Map.PixelWidth, fy * ed.Map.PixelHeight);
		InvalidateVisual();
		return true;
	}

	void DrawMapBackdrop(DrawingContext ctx, MapDocument d, Rect view)
	{
		double x0 = d.WrapX && Seamless ? view.Left : 0, x1 = d.WrapX && Seamless ? view.Right : d.PixelWidth;
		double y0 = d.WrapY && Seamless ? view.Top : 0, y1 = d.WrapY && Seamless ? view.Bottom : d.PixelHeight;
		var area = new Rect(new Point(Math.Max(x0, view.Left), Math.Max(y0, view.Top)), new Point(Math.Min(x1, view.Right), Math.Min(y1, view.Bottom)));
		if (area.Width <= 0 || area.Height <= 0)
			return;
		if (d.Background is { } bg)
			ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(bg.A, bg.R, bg.G, bg.B)), area);
		else
			ctx.FillRectangle(Checker(), area);
	}

	static ImageBrush Checker()
	{
		if (_checker != null)
			return _checker;
		var bmp = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
		using (var fb = bmp.Lock())
		{
			byte[] a = [0x30, 0x2E, 0x2B, 0xFF], b = [0x38, 0x36, 0x33, 0xFF];
			var px = new byte[16];
			for (int i = 0; i < 4; i++)
				Array.Copy(i is 0 or 3 ? a : b, 0, px, i * 4, 4);
			System.Runtime.InteropServices.Marshal.Copy(px, 0, fb.Address, 8);
			System.Runtime.InteropServices.Marshal.Copy(px, 8, fb.Address + fb.RowBytes, 8);
		}
		_checker = new ImageBrush(bmp)
		{
			TileMode = TileMode.Tile,
			DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute),
		};
		return _checker;
	}

	/// <summary>Time per frame spent rendering chunks (leaving room for the rest of a 60 fps frame); the rest follow in the next frames.</summary>
	static readonly TimeSpan ChunkBudget = TimeSpan.FromMilliseconds(8);

	/// <summary>Draws each visible copy of the map from the chunk cache, cropping the last row/column at the map edge.</summary>
	/// <summary>Showing more chunks than this (or cells under a pixel) switches to the one-pixel-per-cell overview.</summary>
	const int MaxVisibleChunks = 360;

	void DrawChunks(DrawingContext ctx, MapEditor ed, Rect view)
	{
		var d = ed.Map;
		int cp = MapEditor.ChunkPixels;
		if (UseOverview(ed, view))
		{
			// far out on a big map: one picture, one pixel per cell, instead of hundreds of chunks
			var overview = ed.Overview();
			_visibleChunks = [];
			using (ctx.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
				foreach (var copy in Copies(view, 0))
					ctx.DrawImage(overview, new Rect(0, 0, d.Width, d.Height), new Rect(copy.X, copy.Y, d.PixelWidth, d.PixelHeight));
			return;
		}
		// each band (layers scrolling alike) bottom up, a parallax band drawn where it has scrolled to
		List<(double x, double y, int band, int cx, int cy)> ChunksIn(Rect area)
		{
			var found = new List<(double x, double y, int band, int cx, int cy)>();
			foreach (var band in ed.Bands)
			{
				var (sx, sy) = band.Moves ? ed.BandShift(band, Center.X, Center.Y) : (0, 0);
				var shift = new Vector(Math.Round(sx), Math.Round(sy));
				var bandView = area.Translate(-shift);
				foreach (var copy in Copies(bandView, 0))
				{
					int cx0 = Math.Max(0, (int)Math.Floor((bandView.Left - copy.X) / cp)), cx1 = Math.Min(ed.ChunksX - 1, (int)Math.Floor((bandView.Right - copy.X) / cp));
					int cy0 = Math.Max(0, (int)Math.Floor((bandView.Top - copy.Y) / cp)), cy1 = Math.Min(ed.ChunksY - 1, (int)Math.Floor((bandView.Bottom - copy.Y) / cp));
					for (int cy = cy0; cy <= cy1; cy++)
						for (int cx = cx0; cx <= cx1; cx++)
							found.Add((copy.X + cx * cp + shift.X, copy.Y + cy * cp + shift.Y, band.Index, cx, cy));
				}
			}
			return found;
		}
		var visible = ChunksIn(view);

		// bring chunks up to date, nearest the pointer (or the view centre) first; then a ring just
		// outside the view, so moving it finds them ready
		var focus = _mouseInside ? _mouseWorld : Center;
		double Distance(double x, double y) => Math.Abs(x + cp / 2.0 - focus.X) + Math.Abs(y + cp / 2.0 - focus.Y);
		var wanted = visible.OrderBy(v => Distance(v.x, v.y)).Select(v => (v.band, v.cx, v.cy)).ToList();
		_visibleChunks = wanted;
		var ahead = ChunksIn(view.Inflate(cp)).OrderBy(v => Distance(v.x, v.y)).Select(v => (v.band, v.cx, v.cy));
		if (ed.RenderPending(wanted, ChunkBudget, _vm?.AnimationTime ?? 0, ahead))
			Avalonia.Threading.Dispatcher.UIThread.Post(InvalidateVisual, Avalonia.Threading.DispatcherPriority.Background);

		foreach (var (x, y, band, cx, cy) in visible)
		{
			if (ed.Chunk(band, cx, cy) is not { } bmp)
				continue;
			double w = Math.Min(cp, d.PixelWidth - cx * cp), h = Math.Min(cp, d.PixelHeight - cy * cp);
			ctx.DrawImage(bmp, new Rect(0, 0, w, h), new Rect(x, y, w, h));
		}
	}

	/// <summary>Whether the view is so far out that chunks would cost too much (or show cells smaller than a pixel).</summary>
	bool UseOverview(MapEditor ed, Rect view)
	{
		var d = ed.Map;
		if (d.TileSize * Zoom < 1)
			return true;
		int cp = MapEditor.ChunkPixels;
		double cols = Math.Min(view.Width / cp + 1, d.WrapX && Seamless ? double.MaxValue : ed.ChunksX);
		double rows = Math.Min(view.Height / cp + 1, d.WrapY && Seamless ? double.MaxValue : ed.ChunksY);
		return cols * rows > MaxVisibleChunks;
	}

	/// <summary>True while the canvas shows the overview instead of chunks (tests).</summary>
	public bool ShowsOverview => Editor is { } ed && UseOverview(ed, VisibleWorld());

	// ------------------------------------------------------------- collision overlay

	static readonly IBrush CollisionFill = new SolidColorBrush(Color.FromArgb(120, 255, 40, 64));
	Geometry? _collision;
	(int x, int y, int w, int h, int version, int resolution) _collisionKey;
	int _collisionVersion;

	void CollisionOutdated() => _collisionVersion++;

	/// <summary>
	/// What blocks, in red; worked out for the visible cells only, again after edits. The grid is fine enough to follow
	/// the shapes on screen (sub-cells of 3 screen pixels at most), while the export keeps its own, coarser grid.
	/// </summary>
	void DrawCollision(DrawingContext ctx, MapTabViewModel tab, Rect view)
	{
		var d = tab.Map;
		int ts = d.TileSize;
		int x0 = (int)Math.Floor(view.Left / ts) - 1, y0 = (int)Math.Floor(view.Top / ts) - 1;
		int x1 = (int)Math.Ceiling(view.Right / ts) + 1, y1 = (int)Math.Ceiling(view.Bottom / ts) + 1;
		if (!d.WrapX || !Seamless)
		{
			x0 = Math.Max(0, x0);
			x1 = Math.Min(d.Width, x1);
		}
		if (!d.WrapY || !Seamless)
		{
			y0 = Math.Max(0, y0);
			y1 = Math.Min(d.Height, y1);
		}
		if (x1 <= x0 || y1 <= y0)
			return;
		// sub-cells per cell: a power of two keeping them at 3 screen pixels or less (so zooming out costs no more)
		int resolution = Math.Clamp((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Ceiling(ts * Zoom / 3)), 2, 8);
		// a little extra around the view, so panning a few cells doesn't rebuild it
		var key = (x0 - x0 % 8 - 8, y0 - y0 % 8 - 8, x1 - x0 + 24, y1 - y0 + 24, _collisionVersion, resolution);
		if (_collision == null || _collisionKey != key)
		{
			_collisionKey = key;
			var map = Core.Collisions.CollisionMap.Build(d, tab.Session.Project, tab.Session.Assets, resolution, key.Item1, key.Item2, key.Item3, key.Item4);
			// one geometry of the merged rectangles (they don't overlap), drawn in one go every frame
			var shape = new StreamGeometry();
			using (var g = shape.Open())
				foreach (var (x, y, w, h) in map.WorldRects())
				{
					g.BeginFigure(new Point(x, y), true);
					g.LineTo(new Point(x + w, y));
					g.LineTo(new Point(x + w, y + h));
					g.LineTo(new Point(x, y + h));
					g.EndFigure(true);
				}
			_collision = shape;
		}
		ctx.DrawGeometry(CollisionFill, null, _collision);
	}

	List<(int band, int x, int y)> _visibleChunks = new();
	Avalonia.Threading.DispatcherTimer? _animationTimer;

	/// <summary>While animations play, re-render visible chunks whose animations moved on to another frame.</summary>
	void AnimationTick()
	{
		if (Editor is not { } ed || _vm is not { PlayAnimations: true } vm || !IsEffectivelyVisible)
			return;
		if (ed.AdvanceAnimations(_visibleChunks, vm.AnimationTime) || ed.LiveObjects.Count > 0)
			InvalidateVisual();
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		_animationTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(33), Avalonia.Threading.DispatcherPriority.Render, (_, _) => AnimationTick());
		_animationTimer.Start();
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		_animationTimer?.Stop();
		_animationTimer = null;
	}

	Rect SpriteSource(MapTabViewModel tab, string path, Bitmap bmp) => SpriteSource(tab.Session.Project, path, bmp);

	/// <summary>The part of a sprite image to draw now: the current frame of a sheet, else all of it.</summary>
	public Rect SpriteSource(Project project, string path, Bitmap bmp)
	{
		if (project.SpriteSheet(path) is not { FrameCount: > 0 } sheet)
			return new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height);
		var (x, y, w, h) = sheet.FrameRect(sheet.FrameAt(_vm?.AnimationTime ?? 0), bmp.PixelSize.Width);
		return new Rect(x, y, w, h);
	}

	/// <summary>Only the sprites and tiles being dragged or turned are drawn live; everything else is part of the chunks.</summary>
	void DrawSprites(DrawingContext ctx, MapTabViewModel tab, Rect view)
	{
		if (tab.Editor.LiveObjects.Count == 0 || Assets is not { } assets)
			return;
		foreach (var o in tab.Editor.LiveObjects)
		{
			var layer = tab.Map.LayerOf(o);
			if (layer is { IsShown: false }
			    || Core.Rendering.MapRenderer.ImageSource(o, tab.Session.Project, assets, _vm?.AnimationTime ?? 0) is not { } source
			    || assets.Bitmap(source.image) is not { } bmp)
				continue;
			var src = new Rect(source.src.x, source.src.y, source.src.w, source.src.h);
			double w = source.size.w, h = source.size.h;
			using var _ = ctx.PushOpacity(layer?.TotalOpacity ?? 1);
			foreach (var copy in Copies(view, 128 + Math.Max(w, h), LayerShift(layer)))
			{
				var anchor = new Point(o.X + copy.X, o.Y + copy.Y);
				var rect = new Rect(Math.Round(anchor.X - w / 2), Math.Round(anchor.Y - h), w, h);
				var m = Matrix.Identity;
				if (o.Flip)
					m = Matrix.CreateTranslation(-rect.Center.X, 0) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(rect.Center.X, 0);
				if (o.Rotation != 0)
					m *= Matrix.CreateTranslation(-anchor.X, -anchor.Y) * Matrix.CreateRotation(o.Rotation * Math.PI / 180) * Matrix.CreateTranslation(anchor.X, anchor.Y);
				using (ctx.PushTransform(m))
					ctx.DrawImage(bmp, src, rect);
			}
		}
	}

	/// <summary>A line every <see cref="MainViewModel.GridEvery"/> cells, a stronger one every <see cref="MainViewModel.GridMajor"/>.</summary>
	void DrawGrid(DrawingContext ctx, MapDocument d, Rect view)
	{
		int every = Math.Max(1, _vm?.GridEvery ?? 1), major = Math.Max(0, _vm?.GridMajor ?? 0);
		double opacity = Math.Clamp(_vm?.GridOpacity ?? 1, 0.05, 1);
		var color = ((SolidColorBrush)GridBrush).Color;
		var pen = new Pen(new SolidColorBrush(color, color.A / 255.0 * opacity), 1 / Zoom);
		var strong = new Pen(new SolidColorBrush(color, Math.Min(1, color.A / 255.0 * opacity * 2.5)), 1.5 / Zoom);
		int ts = d.TileSize * every;
		double x0 = d.WrapX && Seamless ? view.Left : Math.Max(0, view.Left), x1 = d.WrapX && Seamless ? view.Right : Math.Min(d.PixelWidth, view.Right);
		double y0 = d.WrapY && Seamless ? view.Top : Math.Max(0, view.Top), y1 = d.WrapY && Seamless ? view.Bottom : Math.Min(d.PixelHeight, view.Bottom);
		bool Major(double at) => major > 0 && Math.Abs(Math.IEEERemainder(at / d.TileSize, major)) < 0.01;
		for (double x = Math.Ceiling(x0 / ts) * ts; x <= x1; x += ts)
			ctx.DrawLine(Major(x) ? strong : pen, new Point(x, y0), new Point(x, y1));
		for (double y = Math.Ceiling(y0 / ts) * ts; y <= y1; y += ts)
			ctx.DrawLine(Major(y) ? strong : pen, new Point(x0, y), new Point(x1, y));
	}

	/// <summary>Map edges: dashed where the map wraps (the seam), solid red where it ends.</summary>
	void DrawEdges(DrawingContext ctx, MapDocument d, Rect view)
	{
		var seam = new Pen(SeamPen.Brush, 1 / Zoom, new DashStyle([4, 4], 0));
		var hard = new Pen(HardEdgePen.Brush, 1.5 / Zoom);
		foreach (var copy in Copies(view, 0))
		{
			var r = new Rect(copy.X, copy.Y, d.PixelWidth, d.PixelHeight);
			ctx.DrawLine(d.WrapX ? seam : hard, r.TopLeft, r.BottomLeft);
			ctx.DrawLine(d.WrapX ? seam : hard, r.TopRight, r.BottomRight);
			ctx.DrawLine(d.WrapY ? seam : hard, r.TopLeft, r.TopRight);
			ctx.DrawLine(d.WrapY ? seam : hard, r.BottomLeft, r.BottomRight);
		}
	}

	/// <summary>Turns drawing round an object's anchor (screen point) by its rotation.</summary>
	static Matrix Turn(MapObject o, Point anchor) => o.CanRotate && o.Rotation != 0
		? Matrix.CreateTranslation(-anchor.X, -anchor.Y) * Matrix.CreateRotation(o.Rotation * Math.PI / 180) * Matrix.CreateTranslation(anchor.X, anchor.Y)
		: Matrix.Identity;

	/// <summary>A shape's colour: its class's, else its kind's.</summary>
	static Color ShapeColor(MapTabViewModel tab, MapObject o) =>
		tab.Session.Project.ObjectClass(o.Class) is { } c ? Color.FromRgb(c.Color.R, c.Color.G, c.Color.B)
		: o.Kind switch
		{
			ObjectKind.Circle or ObjectKind.Ellipse => CircleColor,
			ObjectKind.Rect or ObjectKind.Text => RectColor,
			ObjectKind.Polygon => PolygonColor,
			ObjectKind.Polyline => PathColor,
			_ => PointColor,
		};

	/// <summary>Shapes and text of visible object layers, turned by their rotation; the active layer's are brighter.</summary>
	void DrawShapes(DrawingContext ctx, MapTabViewModel tab, Rect view)
	{
		var d = tab.Map;
		var screen = new Rect(Bounds.Size);
		foreach (var layer in d.Layers.OfType<ObjectLayer>())
		{
			if (!layer.IsShown)
				continue;
			bool active = tab.ActiveLayer is { } current && layer.IsIn(current);
			// highlighting the current layer fades the others' shapes too
			using var _ = ctx.PushOpacity(active ? 1 : Editor?.Highlight != null ? 0.2 : 0.45);
			var shift = LayerShift(layer);
			foreach (var copy in Copies(view, 400, shift))
				foreach (var o in layer.Objects)
				{
					if (o.IsImage)
						continue;
					var (bx, by, bw, bh) = ObjectEditing.Bounds(o, tab.Session.SpriteSize);
					var box = new Rect(WorldToScreen(new Point(bx + copy.X, by + copy.Y)), new Size(bw * Zoom, bh * Zoom));
					if (!box.Inflate(60).Intersects(screen))
						continue;
					var p = WorldToScreen(new Point(o.X + copy.X, o.Y + copy.Y));
					var color = ShapeColor(tab, o);
					var fill = new SolidColorBrush(color, 0.1);
					using (ctx.PushTransform(Turn(o, p)))
						switch (o.Kind)
						{
							case ObjectKind.Circle:
							{
								double r = o.Radius * Zoom;
								ctx.DrawEllipse(fill, new Pen(new SolidColorBrush(color), 1.25, new DashStyle([5, 3], 0)), p, r, r);
								break;
							}
							case ObjectKind.Rect:
								ctx.DrawRectangle(fill, new Pen(new SolidColorBrush(color), 1.25), new Rect(p, new Size(o.Width * Zoom, o.Height * Zoom)));
								break;
							case ObjectKind.Ellipse:
							{
								var r = new Rect(p, new Size(o.Width * Zoom, o.Height * Zoom));
								ctx.DrawEllipse(fill, new Pen(new SolidColorBrush(color), 1.25), r.Center, r.Width / 2, r.Height / 2);
								break;
							}
							case ObjectKind.Text:
								DrawText(ctx, o, new Rect(p, new Size(o.Width * Zoom, o.Height * Zoom)), tab.IsSelected(o));
								break;
							case ObjectKind.Polygon or ObjectKind.Polyline:
							{
								if (o.Points.Count == 0)
									break;
								bool closed = o.Kind == ObjectKind.Polygon;
								ctx.DrawGeometry(closed ? fill : null, new Pen(new SolidColorBrush(color), closed ? 1.25 : 2), PolyGeometry(o, copy));
								if (!closed)
									foreach (var v in o.Points)
										ctx.DrawEllipse(new SolidColorBrush(color), null, WorldToScreen(new Point(o.X + v.X + copy.X, o.Y + v.Y + copy.Y)), 2.5, 2.5);
								break;
							}
							default:
								DrawPin(ctx, p, color);
								break;
						}
					// names (or classes) stay level
					var label = o.Name.Length > 0 ? o.Name : o.Class;
					if (label.Length > 0 && o.Kind != ObjectKind.Text)
						DrawLabel(ctx, label, o.Kind switch
						{
							ObjectKind.Point => p + new Point(0, 12),
							ObjectKind.Polyline => p + new Point(0, -14),
							_ => box.Center,
						}, color);
				}
		}
	}

	/// <summary>A text object: its text in its box (wrapped, aligned), and the box's outline when it's selected or empty.</summary>
	void DrawText(DrawingContext ctx, MapObject o, Rect box, bool selected)
	{
		if (selected || o.Text.Length == 0)
			ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1, new DashStyle([3, 3], 0)), box);
		if (o.Text.Length == 0 || o.FontSize * Zoom < 3)
			return;
		var face = new Typeface(LabelFace.FontFamily, FontStyle.Normal, o.Bold ? FontWeight.Bold : FontWeight.Normal);
		var ft = new FormattedText(o.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, o.FontSize * Zoom,
			new SolidColorBrush(Color.FromArgb(o.TextColor.A, o.TextColor.R, o.TextColor.G, o.TextColor.B)))
		{
			MaxTextWidth = Math.Max(1, box.Width),
			TextAlignment = o.Align switch { TextAlign.Center => TextAlignment.Center, TextAlign.Right => TextAlignment.Right, _ => TextAlignment.Left },
		};
		using (ctx.PushClip(box))
			ctx.DrawText(ft, box.TopLeft);
	}

	/// <summary>A polygon's or path's outline in screen space (unturned: callers turn it round its anchor).</summary>
	StreamGeometry PolyGeometry(MapObject o, Point copy)
	{
		var g = new StreamGeometry();
		using var s = g.Open();
		for (int i = 0; i < o.Points.Count; i++)
		{
			var p = WorldToScreen(new Point(o.X + o.Points[i].X + copy.X, o.Y + o.Points[i].Y + copy.Y));
			if (i == 0)
				s.BeginFigure(p, o.Kind == ObjectKind.Polygon);
			else
				s.LineTo(p);
		}
		s.EndFigure(o.Kind == ObjectKind.Polygon);
		return g;
	}

	static void DrawPin(DrawingContext ctx, Point p, Color color)
	{
		var g = new StreamGeometry();
		using (var s = g.Open())
		{
			s.BeginFigure(p, true);
			s.ArcTo(p + new Point(-7, -12), new Size(8, 8), 0, false, SweepDirection.Clockwise);
			s.ArcTo(p + new Point(7, -12), new Size(7, 7), 0, true, SweepDirection.Clockwise);
			s.ArcTo(p, new Size(8, 8), 0, false, SweepDirection.Clockwise);
			s.EndFigure(true);
		}
		ctx.DrawGeometry(new SolidColorBrush(color), new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 1), g);
		ctx.DrawEllipse(Brushes.White, null, p + new Point(0, -13), 2.5, 2.5);
	}

	/// <summary>
	/// Outlines of every selected object (turned like the object). One selected object also shows its handles: the
	/// round one above it turns it, the square ones resize or reshape it. Several show the box round them all.
	/// </summary>
	void DrawSelection(DrawingContext ctx, MapTabViewModel tab, Rect view)
	{
		if (tab.SelectedObjects.Count == 0 || Assets is null)
			return;
		var screen = new Rect(Bounds.Size);
		bool single = tab.SelectedObjects.Count == 1;
		var shift = ToolShift;
		double gx0 = double.MaxValue, gy0 = double.MaxValue, gx1 = double.MinValue, gy1 = double.MinValue;
		foreach (var o in tab.SelectedObjects)
		{
			var (bx, by, bw, bh) = ObjectEditing.Bounds(o, tab.Session.SpriteSize);
			gx0 = Math.Min(gx0, bx);
			gy0 = Math.Min(gy0, by);
			gx1 = Math.Max(gx1, bx + bw);
			gy1 = Math.Max(gy1, by + bh);
			foreach (var copy in Copies(view, 400, shift))
			{
				var box = new Rect(WorldToScreen(new Point(bx + copy.X, by + copy.Y)), new Size(bw * Zoom, bh * Zoom));
				if (!box.Inflate(40).Intersects(screen))
					continue;
				var p = WorldToScreen(new Point(o.X + copy.X, o.Y + copy.Y));
				using (ctx.PushTransform(Turn(o, p)))
					switch (o.Kind)
					{
						case ObjectKind.Circle:
							ctx.DrawEllipse(null, SelectPen, p, o.Radius * Zoom, o.Radius * Zoom);
							if (single)
								Handle(ctx, p + new Point(o.Radius * Zoom, 0));
							break;
						case ObjectKind.Ellipse:
						{
							var r = new Rect(p, new Size(o.Width * Zoom, o.Height * Zoom));
							ctx.DrawRectangle(null, new Pen(SelectPen.Brush, 1, new DashStyle([3, 3], 0)), r);
							ctx.DrawEllipse(null, SelectPen, r.Center, r.Width / 2, r.Height / 2);
							if (single)
								Handle(ctx, r.BottomRight);
							break;
						}
						case ObjectKind.Rect or ObjectKind.Text:
						{
							var r = new Rect(p, new Size(o.Width * Zoom, o.Height * Zoom));
							ctx.DrawRectangle(null, SelectPen, r);
							if (single)
								Handle(ctx, r.BottomRight);
							break;
						}
						case ObjectKind.Point:
							ctx.DrawEllipse(null, SelectPen, p + new Point(0, -8), 12, 12);
							break;
						case ObjectKind.Polygon or ObjectKind.Polyline when o.Points.Count > 0:
							ctx.DrawGeometry(null, SelectPen, PolyGeometry(o, copy));
							if (single)
								foreach (var v in o.Points)
									Handle(ctx, WorldToScreen(new Point(o.X + v.X + copy.X, o.Y + v.Y + copy.Y)));
							break;
						case ObjectKind.Sprite or ObjectKind.Tile:
						{
							var (w, h) = ObjectEditing.ImageSize(o, tab.Session.SpriteSize);
							var r = new Rect(p.X - w * Zoom / 2, p.Y - h * Zoom, w * Zoom, h * Zoom);
							ctx.DrawRectangle(null, SelectPen, r.Inflate(1.5), 2, 2);
							if (single && o.Kind == ObjectKind.Tile)
								Handle(ctx, r.TopRight);
							break;
						}
					}
				if (single && o.CanRotate)
				{
					// the turning handle, on a stalk above the object
					var handle = WorldToScreen(Plugins.ObjectToolBase.RotateHandle(o, tab.Session.SpriteSize, Zoom) + copy);
					var corners = ObjectEditing.LocalCorners(o, tab.Session.SpriteSize).ToList();
					var (tx, ty) = ObjectEditing.FromLocal(o, (corners.Min(c => c.x) + corners.Max(c => c.x)) / 2, corners.Min(c => c.y));
					ctx.DrawLine(SelectPen, WorldToScreen(new Point(o.X + tx + copy.X, o.Y + ty + copy.Y)), handle);
					ctx.DrawEllipse(HandleFill, SelectPen, handle, 5, 5);
				}
			}
		}
		if (!single)
			foreach (var copy in Copies(view, 400, shift))
			{
				var all = new Rect(WorldToScreen(new Point(gx0 + copy.X, gy0 + copy.Y)), WorldToScreen(new Point(gx1 + copy.X, gy1 + copy.Y)));
				if (all.Inflate(10).Intersects(screen))
					ctx.DrawRectangle(null, new Pen(SelectPen.Brush, 1, new DashStyle([4, 4], 0)), all.Inflate(4));
			}
	}

	static void Handle(DrawingContext ctx, Point p) =>
		ctx.DrawRectangle(HandleFill, SelectPen, new Rect(p.X - 4, p.Y - 4, 8, 8), 1.5, 1.5);

	void DrawLabel(DrawingContext ctx, string text, Point at, Color color)
	{
		var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 12, new SolidColorBrush(color));
		var r = new Rect(at.X - ft.Width / 2 - 5, at.Y - ft.Height / 2 - 1, ft.Width + 10, ft.Height + 2);
		ctx.FillRectangle(LabelBack, r, 4);
		ctx.DrawText(ft, new Point(r.X + 5, r.Y + 1));
	}

	// ------------------------------------------------------------- input

	ToolInput Input(PointerEventArgs e, PointerPointProperties props) =>
		new(_mouseWorld, e.GetPosition(this), props.IsLeftButtonPressed, props.IsRightButtonPressed, e.KeyModifiers);

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		var point = e.GetCurrentPoint(this);
		var pos = point.Position;
		_mouseWorld = ScreenToWorld(pos) - ToolShift;
		_modifiers = e.KeyModifiers;
		if (Tab == null || _vm is not { } vm || _toolContext == null)
			return;
		if (point.Properties.IsLeftButtonPressed && MinimapJump(pos))
		{
			_minimapDrag = true;
			e.Pointer.Capture(this);
			return;
		}
		var tool = vm.Tool;
		bool rightToTool = point.Properties.IsRightButtonPressed && tool?.UsesRightButton == true;
		if (point.Properties.IsMiddleButtonPressed || (point.Properties.IsRightButtonPressed && !rightToTool) || (_spaceDown && point.Properties.IsLeftButtonPressed))
		{
			_panning = true;
			_panStartScreen = pos;
			_panStartCenter = Center;
			e.Pointer.Capture(this);
			return;
		}
		if (tool == null || (!point.Properties.IsLeftButtonPressed && !rightToTool))
			return;
		e.Pointer.Capture(this);
		_activeTool = tool;
		_toolActive = true;
		try
		{
			tool.Press(_toolContext, Input(e, point.Properties));
		}
		catch (Exception ex)
		{
			ToolFailed(tool, ex);
		}
		InvalidateVisual();
	}

	/// <summary>A tool (most likely a plugin's) threw: report it instead of taking the editor down.</summary>
	void ToolFailed(MapTool tool, Exception ex)
	{
		_toolActive = false;
		try
		{
			tool.Cancel(_toolContext!);
		}
		catch (Exception)
		{
		}
		if (_vm != null)
			_vm.Status = $"The {tool.DisplayName} tool failed: {ex.Message}";
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		var point = e.GetCurrentPoint(this);
		var pos = point.Position;
		_mouseWorld = ScreenToWorld(pos) - ToolShift;
		_mouseInside = true;
		_modifiers = e.KeyModifiers;
		UpdateCursorText();
		if (_minimapDrag)
		{
			MinimapJump(pos, force: true);
			return;
		}
		if (_panning)
		{
			Center = _panStartCenter - (pos - _panStartScreen) / Zoom;
			WrapCenter();
		}
		else if (_toolActive && _activeTool != null && _toolContext != null)
		{
			try
			{
				_activeTool.Move(_toolContext, Input(e, point.Properties));
			}
			catch (Exception ex)
			{
				ToolFailed(_activeTool, ex);
			}
		}
		InvalidateVisual();
	}

	void UpdateCursorText()
	{
		if (_vm is not { } vm || Map is not { } d)
			return;
		var (mx, my) = d.WrapPosition((float)_mouseWorld.X, (float)_mouseWorld.Y);
		var (cx, cy) = TileEditing.CellAt(d, mx, my);
		vm.CursorText = $"{mx:0}, {my:0}   cell {cx}, {cy}";
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		_panning = false;
		_modifiers = e.KeyModifiers;
		if (_minimapDrag)
		{
			_minimapDrag = false;
			return;
		}
		if (_toolActive && _activeTool != null && _toolContext != null)
		{
			_toolActive = false;
			try
			{
				_activeTool.Release(_toolContext, Input(e, e.GetCurrentPoint(this).Properties));
			}
			catch (Exception ex)
			{
				ToolFailed(_activeTool, ex);
			}
		}
		InvalidateVisual();
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_mouseInside = false;
		InvalidateVisual();
	}

	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		if (Tab == null)
			return;
		var pos = e.GetPosition(this);
		var before = ScreenToWorld(pos);
		double zoom = Math.Clamp(Zoom * Math.Pow(1.25, e.Delta.Y), 1 / 32.0, 16);
		// keep the point under the cursor fixed
		Center = new Point(before.X - (pos.X - Bounds.Width / 2) / zoom, before.Y - (pos.Y - Bounds.Height / 2) / zoom);
		Zoom = zoom;
		WrapCenter();
		UpdateZoomText();
		e.Handled = true;
		InvalidateVisual();
	}

	/// <summary>Offers a key to the active tool first (Enter finishes a polygon, Esc cancels a drag...).</summary>
	public bool ToolKey(Key key, KeyModifiers modifiers)
	{
		if (Tab == null || _vm?.Tool is not { } tool || _toolContext == null)
			return false;
		try
		{
			if (!tool.KeyDown(_toolContext, key, modifiers))
				return false;
		}
		catch (Exception ex)
		{
			ToolFailed(tool, ex);
		}
		if (key == Key.Escape)
			_toolActive = false;
		InvalidateVisual();
		return true;
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (e.Key == Key.Space)
		{
			_spaceDown = true;
			e.Handled = true;
		}
	}

	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		if (e.Key == Key.Space)
			_spaceDown = false;
	}
}
