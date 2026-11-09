using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.ViewModels;

namespace TileSharp.Controls;

/// <summary>
/// The pixel editor canvas. Left button draws with the primary colour, right with the secondary;
/// middle button or Space+drag pans and the wheel zooms around the cursor. With Seamless on,
/// strokes wrap inside the focused tile (or the whole image) so textures and tiles stay tileable.
/// </summary>
public sealed class PixelCanvas : Control
{
	MainViewModel? _vm;
	ImageTabViewModel? _tab;

	public MainViewModel? ViewModel
	{
		get => _vm;
		set
		{
			if (_vm != null)
			{
				_vm.PropertyChanged -= OnVmPropertyChanged;
				_vm.FitRequested -= Fit;
			}
			_vm = value;
			if (_vm != null)
			{
				_vm.PropertyChanged += OnVmPropertyChanged;
				_vm.FitRequested += Fit;
			}
			SwitchTab(_vm?.ActiveImage);
		}
	}

	ImageTabViewModel? Tab => _tab;
	PixelToolsViewModel? Tools => _vm?.Pixel;

	public double Zoom { get; private set; } = 8;
	public Point Center { get; private set; }

	bool _panning, _spaceDown, _mouseInside;
	Point _panStartScreen, _panStartCenter;
	Point _mouse;
	(int x, int y) _mousePixel;

	// stroke state
	PixelStroke? _stroke;
	Rgba _strokeColor;
	(int x, int y)? _lastPoint, _lastStrokeEnd;
	(int x, int y) _dragStart;
	PixelArea _strokeTile;
	bool _shapeDrag, _selecting, _movingSelection;
	(int x, int y) _moveGrab;

	static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#1E1F22"));
	static readonly IBrush PixelGrid = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
	static readonly IBrush TileGrid = new SolidColorBrush(Color.FromArgb(110, 53, 116, 240));
	static readonly IPen FocusPen = new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 2);
	static readonly IPen CursorPen = new Pen(Brushes.White, 1);
	static readonly IPen CursorShadow = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3);
	static readonly IPen MirrorPen = new Pen(new SolidColorBrush(Color.FromArgb(160, 242, 197, 92)), 1, new DashStyle([4, 4], 0));
	static ImageBrush? _checker;

	public PixelCanvas()
	{
		Focusable = true;
		ClipToBounds = true;
		RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
	}

	void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(MainViewModel.ActiveImage))
			SwitchTab(_vm?.ActiveImage);
	}

	void SwitchTab(ImageTabViewModel? tab)
	{
		if (_tab != null)
		{
			_tab.Center = Center;
			_tab.Zoom = Zoom;
			_tab.Changed -= InvalidateVisual;
			_tab.FocusAreaMoved -= FollowFocus;
		}
		_stroke = null;
		_tab = tab;
		if (tab != null)
		{
			tab.Changed += InvalidateVisual;
			tab.FocusAreaMoved += FollowFocus;
			if (!tab.CameraInitialised)
			{
				tab.CameraInitialised = true;
				if (Bounds.Width > 0)
					FitFocus();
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

	bool _fitOnLayout;

	/// <summary>In frame view the canvas moves along with the focused frame, so frames line up on screen.</summary>
	void FollowFocus(PixelArea from, PixelArea to)
	{
		if (_tab is { FrameView: true })
		{
			Center += new Vector(to.X - from.X, to.Y - from.Y);
			InvalidateVisual();
		}
	}

	protected override void OnSizeChanged(SizeChangedEventArgs e)
	{
		base.OnSizeChanged(e);
		if (_fitOnLayout && _tab != null && Bounds.Width > 0)
		{
			_fitOnLayout = false;
			FitFocus();
		}
	}

	// ------------------------------------------------------------- camera

	Point ScreenToImage(Point p) => new((p.X - Bounds.Width / 2) / Zoom + Center.X, (p.Y - Bounds.Height / 2) / Zoom + Center.Y);
	public Point ImageToScreen(Point p) => new((p.X - Center.X) * Zoom + Bounds.Width / 2, (p.Y - Center.Y) * Zoom + Bounds.Height / 2);

	/// <summary>Fits the whole image (Home / Fit).</summary>
	void Fit()
	{
		if (_tab is not { } t || Bounds.Width <= 0 || !IsEffectivelyVisible)
			return;
		FitArea(t.FrameView && t.Doc.HasTiles ? t.FocusArea : new PixelArea(0, 0, t.Width, t.Height));
	}

	/// <summary>Fits the focused tile of a tileset, or the whole image.</summary>
	void FitFocus()
	{
		if (_tab is not { } t)
			return;
		FitArea(t.Doc.HasTiles && (t.FrameView || t.FocusColumn + t.FocusRow > 0) ? t.FocusArea : new PixelArea(0, 0, t.Width, t.Height));
	}

	void FitArea(PixelArea a)
	{
		double z = Math.Min((Bounds.Width - 160) / a.Width, (Bounds.Height - 160) / a.Height);
		SetView(new Point(a.X + a.Width / 2.0, a.Y + a.Height / 2.0), Math.Max(1, Math.Floor(Math.Clamp(z, 1, 64))));
	}

	void SetView(Point center, double zoom)
	{
		Zoom = Math.Clamp(zoom, 0.5, 96);
		Center = center;
		UpdateZoomText();
		InvalidateVisual();
	}

	void UpdateZoomText()
	{
		if (_vm != null && _tab != null && _vm.ActiveImage == _tab)
			_vm.ZoomText = $"{Zoom * 100:0}%";
	}

	// ------------------------------------------------------------- drawing

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Backdrop, new Rect(Bounds.Size));
		if (_tab is not { } tab || Tools is not { } tools)
			return;
		var img = tab.Doc.Image;
		var transform = Matrix.CreateTranslation(-Center.X, -Center.Y) * Matrix.CreateScale(Zoom, Zoom)
			* Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2);
		var area = new Rect(0, 0, img.Width, img.Height);

		bool frameView = tab.FrameView && tab.Doc.HasTiles;
		using (ctx.PushTransform(transform))
		{
			if (frameView)
			{
				// just the focused frame, with the previous one faintly underneath (onion skin)
				var fa = tab.FocusArea;
				var r = new Rect(fa.X, fa.Y, fa.Width, fa.Height);
				ctx.FillRectangle(Checker(), r);
				DrawReference(ctx, tab, r);
				if (tab.OnionSkin && tab.PreviousFrameArea is { } prev)
					using (ctx.PushOpacity(0.3))
						ctx.DrawImage(tab.Bitmap, new Rect(prev.X, prev.Y, prev.Width, prev.Height), r);
				ctx.DrawImage(tab.Bitmap, r, r);
				using (ctx.PushClip(r))
				{
					if (tab.Floating is { } ff)
						DrawFloating(ctx, tab, ff);
					DrawShapePreview(ctx, tab, tools);
				}
			}
			else
			{
			// seamless: the image repeats around itself, dimmed, so seams show up while you draw
			if (tab.Seamless && !tab.Doc.HasTiles)
				using (ctx.PushOpacity(0.45))
					for (int ky = -1; ky <= 1; ky++)
						for (int kx = -1; kx <= 1; kx++)
							if (kx != 0 || ky != 0)
							{
								var r = area.Translate(new Vector(kx * img.Width, ky * img.Height));
								ctx.FillRectangle(Checker(), r);
								ctx.DrawImage(tab.Bitmap, r);
							}
			ctx.FillRectangle(Checker(), area);
			DrawReference(ctx, tab, area);
			ctx.DrawImage(tab.Bitmap, area);
			// tile animations: the previous frame's tile, faintly over the focused one
			if (tab.OnionSkin && tab.PreviousFrameArea is { } prev && tab.IsTileset)
			{
				var fa = tab.FocusArea;
				using (ctx.PushOpacity(0.3))
					ctx.DrawImage(tab.Bitmap, new Rect(prev.X, prev.Y, prev.Width, prev.Height), new Rect(fa.X, fa.Y, fa.Width, fa.Height));
			}
			if (tab.Floating is { } f)
				DrawFloating(ctx, tab, f);
			DrawShapePreview(ctx, tab, tools);
			}
		}

		if (frameView)
			DrawFrameGrid(ctx, tab);
		else
		{
			DrawGrids(ctx, tab);
			DrawAnimationBadges(ctx, tab);
		}
		DrawFocusAndSelection(ctx, tab);
		DrawCursor(ctx, tab, tools);
	}

	internal static ImageBrush Checker()
	{
		if (_checker != null)
			return _checker;
		var bmp = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
		using (var fb = bmp.Lock())
		{
			byte[] px = [0x3C, 0x3A, 0x38, 0xFF, 0x50, 0x4E, 0x4C, 0xFF, 0x50, 0x4E, 0x4C, 0xFF, 0x3C, 0x3A, 0x38, 0xFF];
			System.Runtime.InteropServices.Marshal.Copy(px, 0, fb.Address, 8);
			System.Runtime.InteropServices.Marshal.Copy(px, 8, fb.Address + fb.RowBytes, 8);
		}
		return _checker = new ImageBrush(bmp)
		{
			TileMode = TileMode.Tile,
			DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute),
		};
	}

	void DrawFloating(DrawingContext ctx, ImageTabViewModel tab, Image32 f)
	{
		_floatingBitmap ??= Services.AssetStore.ToBitmap(f);
		if (_floatingSource != f)
		{
			_floatingBitmap = Services.AssetStore.ToBitmap(f);
			_floatingSource = f;
		}
		ctx.DrawImage(_floatingBitmap, new Rect(tab.FloatingX, tab.FloatingY, f.Width, f.Height));
	}

	Bitmap? _floatingBitmap;
	Image32? _floatingSource;

	/// <summary>
	/// The reference picture behind the pixels: fitted into the area keeping its shape, centred, then zoomed round its
	/// centre and moved by its offset, faded.
	/// </summary>
	static void DrawReference(DrawingContext ctx, ImageTabViewModel tab, Rect area)
	{
		if (tab is not { ShowReference: true, Reference: { } bmp })
			return;
		double w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
		double k = Math.Min(area.Width / w, area.Height / h) * Math.Max(0.01, tab.ReferenceScale / 100);
		var fitted = new Rect(area.X + (area.Width - w * k) / 2 + tab.ReferenceX, area.Y + (area.Height - h * k) / 2 + tab.ReferenceY, w * k, h * k);
		using (ctx.PushClip(area))
		using (ctx.PushOpacity(Math.Clamp(tab.ReferencePercent / 100, 0, 1)))
		using (ctx.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
			ctx.DrawImage(bmp, new Rect(0, 0, w, h), fitted);
	}

	/// <summary>Line, rectangle and ellipse previews while dragging.</summary>
	void DrawShapePreview(DrawingContext ctx, ImageTabViewModel tab, PixelToolsViewModel tools)
	{
		if (!_shapeDrag)
			return;
		var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Max(_strokeColor.A, (byte)90), _strokeColor.R, _strokeColor.G, _strokeColor.B));
		foreach (var (x, y) in ShapePixels(tools))
			foreach (var (px, py) in Mirrored(tab, x, y))
			{
				var (wx, wy) = Wrap(tab, px, py);
				ctx.FillRectangle(brush, new Rect(wx, wy, 1, 1));
			}
	}

	void DrawGrids(DrawingContext ctx, ImageTabViewModel tab)
	{
		var img = tab.Doc.Image;
		var tl = ImageToScreen(new Point(0, 0));
		var br = ImageToScreen(new Point(img.Width, img.Height));
		if (tab.ShowPixelGrid && Zoom >= 8)
		{
			var pen = new Pen(PixelGrid, 1);
			for (int x = 1; x < img.Width; x++)
			{
				double sx = Math.Round(tl.X + x * Zoom) + 0.5;
				ctx.DrawLine(pen, new Point(sx, tl.Y), new Point(sx, br.Y));
			}
			for (int y = 1; y < img.Height; y++)
			{
				double sy = Math.Round(tl.Y + y * Zoom) + 0.5;
				ctx.DrawLine(pen, new Point(tl.X, sy), new Point(br.X, sy));
			}
		}
		var doc = tab.Doc;
		if (doc.HasTiles)
		{
			var pen = new Pen(TileGrid, 1);
			for (int r = 0; r < doc.Rows; r++)
				for (int c = 0; c < doc.Columns; c++)
				{
					var a = doc.TileRect(c, r);
					var p0 = ImageToScreen(new Point(a.X, a.Y));
					ctx.DrawRectangle(null, pen, new Rect(p0, new Size(a.Width * Zoom, a.Height * Zoom)));
				}
		}
		ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1), new Rect(tl, br));
	}

	/// <summary>Pixel grid and outline of the single frame shown in frame view.</summary>
	void DrawFrameGrid(DrawingContext ctx, ImageTabViewModel tab)
	{
		var a = tab.FocusArea;
		var tl = ImageToScreen(new Point(a.X, a.Y));
		var br = ImageToScreen(new Point(a.Right, a.Bottom));
		if (tab.ShowPixelGrid && Zoom >= 8)
		{
			var pen = new Pen(PixelGrid, 1);
			for (int x = 1; x < a.Width; x++)
			{
				double sx = Math.Round(tl.X + x * Zoom) + 0.5;
				ctx.DrawLine(pen, new Point(sx, tl.Y), new Point(sx, br.Y));
			}
			for (int y = 1; y < a.Height; y++)
			{
				double sy = Math.Round(tl.Y + y * Zoom) + 0.5;
				ctx.DrawLine(pen, new Point(tl.X, sy), new Point(br.X, sy));
			}
		}
		ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1), new Rect(tl, br));
	}

	/// <summary>A small play mark on every animated tile of a tileset.</summary>
	void DrawAnimationBadges(DrawingContext ctx, ImageTabViewModel tab)
	{
		if (tab.Tileset is not { Animations.Count: > 0 } ts)
			return;
		foreach (var id in ts.Animations.Keys)
		{
			var a = tab.Doc.TileRect(id % tab.Doc.Columns, id / tab.Doc.Columns);
			var p = ImageToScreen(new Point(a.Right, a.Y));
			DrawPlayBadge(ctx, p + new Point(-14, 3));
		}
	}

	internal static void DrawPlayBadge(DrawingContext ctx, Point at)
	{
		ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 30, 31, 34)), null, new Rect(at, new Size(11, 11)), 2, 2);
		var g = new StreamGeometry();
		using (var s = g.Open())
		{
			s.BeginFigure(at + new Point(3.5, 2.5), true);
			s.LineTo(at + new Point(8.5, 5.5));
			s.LineTo(at + new Point(3.5, 8.5));
			s.EndFigure(true);
		}
		ctx.DrawGeometry(new SolidColorBrush(Color.Parse("#3574F0")), null, g);
	}

	void DrawFocusAndSelection(DrawingContext ctx, ImageTabViewModel tab)
	{
		if (tab.FrameView && tab.Doc.HasTiles)
		{
			if (tab.Selection is { IsEmpty: false } fs)
			{
				var fr = new Rect(ImageToScreen(new Point(fs.X, fs.Y)), new Size(fs.Width * Zoom, fs.Height * Zoom));
				ctx.DrawRectangle(null, new Pen(Brushes.Black, 1), fr);
				ctx.DrawRectangle(null, new Pen(Brushes.White, 1, new DashStyle([4, 4], 0)), fr);
			}
			return;
		}
		if (tab.Doc.HasTiles)
		{
			var a = tab.FocusArea;
			ctx.DrawRectangle(null, FocusPen, new Rect(ImageToScreen(new Point(a.X, a.Y)), new Size(a.Width * Zoom, a.Height * Zoom)));
		}
		if (Tools is { MirrorX: true } or { MirrorY: true })
		{
			var a = tab.FocusArea;
			var tl = ImageToScreen(new Point(a.X, a.Y));
			var br = ImageToScreen(new Point(a.Right, a.Bottom));
			var mid = ImageToScreen(new Point(a.X + a.Width / 2.0, a.Y + a.Height / 2.0));
			if (Tools.MirrorX)
				ctx.DrawLine(MirrorPen, new Point(mid.X, tl.Y), new Point(mid.X, br.Y));
			if (Tools.MirrorY)
				ctx.DrawLine(MirrorPen, new Point(tl.X, mid.Y), new Point(br.X, mid.Y));
		}
		if (tab.Selection is { IsEmpty: false } s)
		{
			var r = new Rect(ImageToScreen(new Point(s.X, s.Y)), new Size(s.Width * Zoom, s.Height * Zoom));
			ctx.DrawRectangle(null, new Pen(Brushes.Black, 1), r);
			ctx.DrawRectangle(null, new Pen(Brushes.White, 1, new DashStyle([4, 4], 0)), r);
		}
	}


	void DrawCursor(DrawingContext ctx, ImageTabViewModel tab, PixelToolsViewModel tools)
	{
		if (tools.Tool == PixelTool.Pointer && _mouseInside && !_panning && tab.Doc.HasTiles && !tab.FrameView)
		{
			// the tile a click would select
			var (px, py) = _mousePixel;
			if (px >= 0 && py >= 0 && px < tab.Width && py < tab.Height)
			{
				var (c, row) = tab.Doc.TileAt(px, py);
				var t = tab.Doc.TileRect(c, row);
				var hover = new Rect(ImageToScreen(new Point(t.X, t.Y)), new Size(t.Width * Zoom, t.Height * Zoom));
				ctx.DrawRectangle(null, CursorShadow, hover);
				ctx.DrawRectangle(null, CursorPen, hover);
			}
			return;
		}
		if (!_mouseInside || _panning || tools.Tool is PixelTool.Select or PixelTool.Fill or PixelTool.Picker or PixelTool.Pointer || _shapeDrag)
			return;
		int size = tools.ShowSize ? tools.BrushSize : 1;
		var (x, y) = _mousePixel;
		var tl = ImageToScreen(new Point(x - size / 2, y - size / 2));
		var r = new Rect(tl, new Size(size * Zoom, size * Zoom));
		ctx.DrawRectangle(null, CursorShadow, r);
		ctx.DrawRectangle(null, CursorPen, r);
	}

	// ------------------------------------------------------------- tool helpers

	/// <summary>Keeps a point inside the stroke's tile (or the image) when Seamless is on.</summary>
	(int x, int y) Wrap(ImageTabViewModel tab, int x, int y)
	{
		if (!tab.Seamless)
			return (x, y);
		var a = _strokeTile.IsEmpty ? tab.FocusArea : _strokeTile;
		return (a.X + Image32.Mod(x - a.X, a.Width), a.Y + Image32.Mod(y - a.Y, a.Height));
	}

	/// <summary>
	/// The point and, with Mirror X / Mirror Y on, its reflections across the tile's (or image's) vertical and
	/// horizontal centre (both: four points).
	/// </summary>
	IEnumerable<(int x, int y)> Mirrored(ImageTabViewModel tab, int x, int y)
	{
		yield return (x, y);
		bool mirrorX = Tools?.MirrorX == true, mirrorY = Tools?.MirrorY == true;
		if (!mirrorX && !mirrorY)
			yield break;
		var a = _strokeTile.IsEmpty ? tab.FocusArea : _strokeTile;
		int mx = a.X + (a.Width - 1 - Image32.Mod(x - a.X, a.Width));
		int my = a.Y + (a.Height - 1 - Image32.Mod(y - a.Y, a.Height));
		if (mirrorX && mx != x)
			yield return (mx, y);
		if (mirrorY && my != y)
			yield return (x, my);
		if (mirrorX && mirrorY && mx != x && my != y)
			yield return (mx, my);
	}

	void Plot(ImageTabViewModel tab, int x, int y, Rgba c, int size)
	{
		foreach (var (bx, by) in PixelEditing.Brush(x, y, size))
			foreach (var (mx, my) in Mirrored(tab, bx, by))
			{
				var (wx, wy) = Wrap(tab, mx, my);
				// frame view: only the frame you see can change
				if (tab.FrameView && tab.Doc.HasTiles && !_strokeTile.Contains(wx, wy))
					continue;
				_stroke!.Set(wx, wy, c);
			}
	}

	IEnumerable<(int x, int y)> ShapePixels(PixelToolsViewModel tools)
	{
		var (x0, y0) = _dragStart;
		var (x1, y1) = _mousePixel;
		if (_shiftDown && tools.Tool is PixelTool.Rect or PixelTool.Ellipse)
		{
			int side = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
			x1 = x0 + Math.Sign(x1 - x0 == 0 ? 1 : x1 - x0) * side;
			y1 = y0 + Math.Sign(y1 - y0 == 0 ? 1 : y1 - y0) * side;
		}
		return tools.Tool switch
		{
			PixelTool.Line => PixelEditing.Line(x0, y0, x1, y1).SelectMany(p => PixelEditing.Brush(p.x, p.y, tools.BrushSize)).Distinct(),
			PixelTool.Rect => PixelEditing.Rect(PixelArea.FromCorners(x0, y0, x1, y1), tools.FillShapes),
			PixelTool.Ellipse => PixelEditing.Ellipse(PixelArea.FromCorners(x0, y0, x1, y1), tools.FillShapes),
			_ => [],
		};
	}

	bool _shiftDown;

	(int x, int y) PixelAt(Point screen)
	{
		var p = ScreenToImage(screen);
		return ((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
	}

	// ------------------------------------------------------------- input

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		var point = e.GetCurrentPoint(this);
		_mouse = point.Position;
		_mousePixel = PixelAt(_mouse);
		_shiftDown = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
		if (_tab is not { } tab || Tools is not { } tools)
			return;
		if (point.Properties.IsMiddleButtonPressed || (_spaceDown && point.Properties.IsLeftButtonPressed))
		{
			_panning = true;
			_panStartScreen = _mouse;
			_panStartCenter = Center;
			e.Pointer.Capture(this);
			return;
		}
		// Ctrl+drag moves the reference picture
		if (Ctrl(e.KeyModifiers) && point.Properties.IsLeftButtonPressed && tab is { HasReference: true, ShowReference: true })
		{
			_movingReference = true;
			_referenceGrab = _mouse;
			_referenceStart = new Point(tab.ReferenceX, tab.ReferenceY);
			e.Pointer.Capture(this);
			return;
		}
		bool right = point.Properties.IsRightButtonPressed;
		if (!right && !point.Properties.IsLeftButtonPressed)
			return;
		e.Pointer.Capture(this);
		var (x, y) = _mousePixel;
		var img = tab.Doc.Image;
		bool inside = x >= 0 && y >= 0 && x < img.Width && y < img.Height;

		// clicking a tile focuses it (tile operations, Seamless and Mirror work on the focused tile)
		if (inside && tab.Doc.HasTiles && tools.Tool != PixelTool.Select && !tab.FrameView)
		{
			var (c, r) = tab.Doc.TileAt(x, y);
			tab.FocusColumn = c;
			tab.FocusRow = r;
		}
		_strokeTile = tab.FocusArea;

		bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
		switch (alt ? PixelTool.Picker : tools.Tool)
		{
			case PixelTool.Pointer:
				// only selects the tile (above); never paints
				InvalidateVisual();
				return;
			case PixelTool.Picker:
				if (inside)
				{
					// where nothing is drawn, the reference picture's own colour (unfaded)
					var picked = img.Get(x, y);
					if (picked.A == 0 && ReferenceColor(tab, x, y) is { } underneath)
						picked = underneath;
					if (right)
						tools.Secondary = picked;
					else
						tools.Primary = picked;
				}
				return;
			case PixelTool.Fill:
			{
				if (!inside)
					return;
				var stroke = new PixelStroke(img, "Fill");
				var color = right ? tools.Secondary : tools.Primary;
				if (_shiftDown)
					PixelEditing.ReplaceColor(stroke, img.Get(x, y), color, tab.Doc.HasTiles ? _strokeTile : new PixelArea(0, 0, img.Width, img.Height));
				else
					PixelEditing.FloodFill(stroke, x, y, color, tab.Doc.HasTiles ? _strokeTile : new PixelArea(0, 0, img.Width, img.Height), tab.Seamless);
				Finish(tab, stroke);
				return;
			}
			case PixelTool.Select:
				if (tab.Selection is { IsEmpty: false } sel && (tab.Floating != null
					    ? new PixelArea(tab.FloatingX, tab.FloatingY, tab.Floating.Width, tab.Floating.Height).Contains(x, y)
					    : sel.Contains(x, y)))
				{
					tab.BeginMove();
					_movingSelection = true;
					_moveGrab = (x - tab.FloatingX, y - tab.FloatingY);
				}
				else
				{
					tab.Deselect();
					_selecting = true;
					_dragStart = (x, y);
					tab.Selection = new PixelArea(x, y, 1, 1);
				}
				InvalidateVisual();
				return;
			case PixelTool.Line or PixelTool.Rect or PixelTool.Ellipse:
				_strokeColor = right ? tools.Secondary : tools.Primary;
				_dragStart = (x, y);
				_shapeDrag = true;
				InvalidateVisual();
				return;
			default:
				// pencil / eraser
				_strokeColor = tools.Tool == PixelTool.Eraser ? Rgba.Transparent : right ? tools.Secondary : tools.Primary;
				_stroke = new PixelStroke(img, tools.Tool == PixelTool.Eraser ? "Erase" : "Draw");
				int size = tools.BrushSize;
				// Shift+click continues with a straight line from the end of the last stroke
				if (_shiftDown && _lastStrokeEnd is { } from)
					foreach (var (lx, ly) in PixelEditing.Line(from.x, from.y, x, y))
						Plot(tab, lx, ly, _strokeColor, size);
				else
					Plot(tab, x, y, _strokeColor, size);
				_lastPoint = (x, y);
				tab.RefreshBitmap(_stroke.Bounds);
				return;
		}
	}

	void Finish(ImageTabViewModel tab, PixelStroke stroke)
	{
		if (stroke.Count == 0)
			return;
		tab.RefreshBitmap(stroke.Bounds);
		tab.Commit(stroke);
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		_mouse = e.GetPosition(this);
		_mouseInside = true;
		_shiftDown = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
		var pixel = PixelAt(_mouse);
		bool moved = pixel != _mousePixel;
		_mousePixel = pixel;
		if (_vm != null && _tab != null)
			_vm.CursorText = $"{pixel.x}, {pixel.y}";
		if (_panning)
		{
			Center = _panStartCenter - (_mouse - _panStartScreen) / Zoom;
			InvalidateVisual();
			return;
		}
		if (_movingReference && _tab is { } dragged)
		{
			var by = (_mouse - _referenceGrab) / Zoom;
			dragged.ReferenceX = Math.Round(_referenceStart.X + by.X, 2);
			dragged.ReferenceY = Math.Round(_referenceStart.Y + by.Y, 2);
			return;
		}
		if (_tab is not { } tab || Tools is not { } tools || !moved)
		{
			InvalidateVisual();
			return;
		}
		if (_stroke != null && _lastPoint is { } last)
		{
			foreach (var (lx, ly) in PixelEditing.Line(last.x, last.y, pixel.x, pixel.y).Skip(1))
				Plot(tab, lx, ly, _strokeColor, tools.BrushSize);
			_lastPoint = pixel;
			tab.RefreshBitmap(_stroke.Bounds);
		}
		else if (_selecting)
		{
			var img = tab.Doc.Image;
			tab.Selection = PixelArea.FromCorners(_dragStart.x, _dragStart.y, pixel.x, pixel.y).Intersect(new PixelArea(0, 0, img.Width, img.Height));
		}
		else if (_movingSelection)
		{
			tab.FloatingX = pixel.x - _moveGrab.x;
			tab.FloatingY = pixel.y - _moveGrab.y;
			if (tab.Floating is { } f)
				tab.Selection = new PixelArea(tab.FloatingX, tab.FloatingY, f.Width, f.Height);
		}
		InvalidateVisual();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		_panning = false;
		_movingReference = false;
		if (_tab is not { } tab || Tools is not { } tools)
			return;
		if (_stroke != null)
		{
			var stroke = _stroke;
			_stroke = null;
			_lastStrokeEnd = _lastPoint;
			_lastPoint = null;
			if (stroke.Count > 0)
				tab.Commit(stroke);
		}
		if (_shapeDrag)
		{
			_shapeDrag = false;
			var stroke = new PixelStroke(tab.Doc.Image, tools.Tool.ToString());
			foreach (var (x, y) in ShapePixels(tools))
				foreach (var (mx, my) in Mirrored(tab, x, y))
				{
					var (wx, wy) = Wrap(tab, mx, my);
					if (tab.FrameView && tab.Doc.HasTiles && !_strokeTile.Contains(wx, wy))
						continue;
					stroke.Set(wx, wy, _strokeColor);
				}
			Finish(tab, stroke);
		}
		if (_selecting)
		{
			_selecting = false;
			if (tab.Selection is { Width: <= 1, Height: <= 1 })
				tab.Selection = null; // a click deselects
		}
		_movingSelection = false;
		_strokeTile = default;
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
		if (_tab == null)
			return;
		var pos = e.GetPosition(this);
		if (Ctrl(e.KeyModifiers) && _tab is { HasReference: true, ShowReference: true } tab)
		{
			ZoomReference(tab, ScreenToImage(pos), Math.Pow(1.1, e.Delta.Y));
			e.Handled = true;
			return;
		}
		var before = ScreenToImage(pos);
		// whole-number zoom steps keep pixels crisp
		double zoom = e.Delta.Y > 0 ? (Zoom < 1 ? 1 : Math.Min(96, Math.Round(Zoom * 1.25 + 0.5))) : (Zoom <= 1 ? 0.5 : Math.Max(1, Math.Round(Zoom / 1.25)));
		Center = new Point(before.X - (pos.X - Bounds.Width / 2) / zoom, before.Y - (pos.Y - Bounds.Height / 2) / zoom);
		Zoom = zoom;
		UpdateZoomText();
		e.Handled = true;
		InvalidateVisual();
	}

	static bool Ctrl(KeyModifiers m) => m.HasFlag(KeyModifiers.Control) || m.HasFlag(KeyModifiers.Meta);

	bool _movingReference;
	Point _referenceGrab, _referenceStart;

	/// <summary>Zooms the reference picture by a factor, keeping the image point <paramref name="at"/> (under the pointer) in place.</summary>
	public static void ZoomReference(ImageTabViewModel tab, Point at, double factor)
	{
		double scale = Math.Clamp(tab.ReferenceScale * factor, 1, 2000);
		double k = scale / tab.ReferenceScale;
		if (k == 1)
			return;
		var area = ReferenceArea(tab);
		// the picture is centred on the area's centre plus its offset; scale that centre's distance from the pointer
		var centre = new Point(area.Center.X + tab.ReferenceX, area.Center.Y + tab.ReferenceY);
		var moved = at - (at - centre) * k;
		tab.ReferenceScale = Math.Round(scale, 2);
		tab.ReferenceX = Math.Round(moved.X - area.Center.X, 2);
		tab.ReferenceY = Math.Round(moved.Y - area.Center.Y, 2);
	}

	/// <summary>The reference picture's colour under an image pixel's centre, or null where it isn't shown.</summary>
	public static Rgba? ReferenceColor(ImageTabViewModel tab, int x, int y)
	{
		if (tab is not { ShowReference: true, ReferencePixels: { } pic })
			return null;
		var area = ReferenceArea(tab);
		var at = new Point(x + 0.5, y + 0.5);
		if (!area.Contains(at))
			return null;
		// the same placement as drawing: fitted, centred, zoomed, moved
		double k = Math.Min(area.Width / pic.Width, area.Height / pic.Height) * Math.Max(0.01, tab.ReferenceScale / 100);
		double left = area.X + (area.Width - pic.Width * k) / 2 + tab.ReferenceX, top = area.Y + (area.Height - pic.Height * k) / 2 + tab.ReferenceY;
		int rx = (int)Math.Floor((at.X - left) / k), ry = (int)Math.Floor((at.Y - top) / k);
		return rx >= 0 && ry >= 0 && rx < pic.Width && ry < pic.Height ? pic.Get(rx, ry) : null;
	}

	/// <summary>Where the reference is fitted: the focused frame in frame view, else the whole image.</summary>
	static Rect ReferenceArea(ImageTabViewModel tab)
	{
		if (tab.FrameView && tab.Doc.HasTiles)
		{
			var fa = tab.FocusArea;
			return new Rect(fa.X, fa.Y, fa.Width, fa.Height);
		}
		return new Rect(0, 0, tab.Doc.Image.Width, tab.Doc.Image.Height);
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

/// <summary>A tile (or image) drawn 3 × 3 times, to check that it repeats seamlessly.</summary>
public sealed class TilePreview : Control
{
	public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<TilePreview, Bitmap?>(nameof(Source));
	public static readonly StyledProperty<Rect> AreaProperty = AvaloniaProperty.Register<TilePreview, Rect>(nameof(Area));
	public static readonly StyledProperty<int> RevisionProperty = AvaloniaProperty.Register<TilePreview, int>(nameof(Revision));
	public static readonly StyledProperty<int> RepeatProperty = AvaloniaProperty.Register<TilePreview, int>(nameof(Repeat), 3);

	static TilePreview() => AffectsRender<TilePreview>(SourceProperty, AreaProperty, RevisionProperty, RepeatProperty);

	public TilePreview() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

	public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
	public Rect Area { get => GetValue(AreaProperty); set => SetValue(AreaProperty, value); }
	public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }
	public int Repeat { get => GetValue(RepeatProperty); set => SetValue(RepeatProperty, value); }

	public override void Render(DrawingContext ctx)
	{
		if (Source is not { } src || Area.Width <= 0 || Area.Height <= 0)
			return;
		int n = Math.Max(1, Repeat);
		// whole-number scale for crisp pixels
		double scale = Math.Max(1, Math.Floor(Math.Min(Bounds.Width / (Area.Width * n), Bounds.Height / (Area.Height * n))));
		double w = Area.Width * scale, h = Area.Height * scale;
		double ox = (Bounds.Width - w * n) / 2, oy = (Bounds.Height - h * n) / 2;
		ctx.FillRectangle(new SolidColorBrush(Color.Parse("#3C3A38")), new Rect(ox, oy, w * n, h * n));
		for (int y = 0; y < n; y++)
			for (int x = 0; x < n; x++)
				ctx.DrawImage(src, Area, new Rect(ox + x * w, oy + y * h, w, h));
	}
}

/// <summary>Plays frames of an image (sprite sheet frames or a tile animation) at their durations.</summary>
public sealed class AnimatedPreview : Control
{
	public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<AnimatedPreview, Bitmap?>(nameof(Source));
	public static readonly StyledProperty<IReadOnlyList<Rect>?> FramesProperty = AvaloniaProperty.Register<AnimatedPreview, IReadOnlyList<Rect>?>(nameof(Frames));
	public static readonly StyledProperty<IReadOnlyList<int>?> DurationsProperty = AvaloniaProperty.Register<AnimatedPreview, IReadOnlyList<int>?>(nameof(Durations));
	public static readonly StyledProperty<int> RevisionProperty = AvaloniaProperty.Register<AnimatedPreview, int>(nameof(Revision));

	static AnimatedPreview() => AffectsRender<AnimatedPreview>(SourceProperty, FramesProperty, DurationsProperty, RevisionProperty);

	readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
	Avalonia.Threading.DispatcherTimer? _timer;
	int _shown = -1;

	public AnimatedPreview() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

	public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
	public IReadOnlyList<Rect>? Frames { get => GetValue(FramesProperty); set => SetValue(FramesProperty, value); }
	public IReadOnlyList<int>? Durations { get => GetValue(DurationsProperty); set => SetValue(DurationsProperty, value); }
	public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

	int CurrentFrame => Durations is { Count: > 0 } d ? Core.Model.Animation.FrameIndex(d, _clock.ElapsedMilliseconds) : 0;

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		_timer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(33), Avalonia.Threading.DispatcherPriority.Render, (_, _) =>
		{
			if (IsEffectivelyVisible && CurrentFrame != _shown)
				InvalidateVisual();
		});
		_timer.Start();
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		_timer?.Stop();
	}

	public override void Render(DrawingContext ctx)
	{
		if (Source is not { } src || Frames is not { Count: > 0 } frames)
			return;
		_shown = Math.Min(CurrentFrame, frames.Count - 1);
		var a = frames[_shown];
		double scale = Math.Max(1, Math.Floor(Math.Min(Bounds.Width / a.Width, Bounds.Height / a.Height)));
		double w = a.Width * scale, h = a.Height * scale;
		var dst = new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
		ctx.FillRectangle(new SolidColorBrush(Color.Parse("#3C3A38")), dst);
		ctx.DrawImage(src, a, dst);
	}
}
