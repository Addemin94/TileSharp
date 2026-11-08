using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.ViewModels;

namespace TileSharp.Controls;

/// <summary>
/// The Extract view's image: the sheet with its grid and the selected areas, numbered in order.
/// Click or drag over cells to select (Ctrl adds, Ctrl+click on an area drops it, right-click drops it),
/// Alt+click picks the background colour. Wheel zooms, middle drag or Space+drag pans.
/// </summary>
public sealed class ExtractCanvas : Control
{
	static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#1E1F22"));
	static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
	static readonly Color Accent = Color.Parse("#3574F0");
	static readonly IPen AreaPen = new Pen(new SolidColorBrush(Accent), 1.5);
	static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.Parse("#F2C55C")), 2.5);
	static readonly IBrush AreaFill = new SolidColorBrush(Accent, 0.18);
	static readonly IPen HoverPen = new Pen(Brushes.White, 1);
	static readonly IPen ShadowPen = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3);
	static readonly Typeface Face = new("Inter");

	ExtractTabViewModel? _tab;
	MainViewModel? _vm;
	Point _mouse;
	bool _inside;
	// dragging: a selection (start pixel) or the camera
	(int x, int y)? _dragStart;
	bool _additive, _panning, _spaceDown, _moved;
	Point _panStart, _panCenter;

	public ExtractCanvas()
	{
		Focusable = true;
		ClipToBounds = true;
		RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
	}

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_vm != null)
			_vm.PropertyChanged -= OnVmChanged;
		_vm = DataContext as MainViewModel;
		if (_vm != null)
			_vm.PropertyChanged += OnVmChanged;
		Attach(_vm?.ActiveExtract);
	}

	void OnVmChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(MainViewModel.ActiveExtract))
			Attach(_vm?.ActiveExtract);
	}

	void Attach(ExtractTabViewModel? tab)
	{
		if (_tab != null)
			_tab.Changed -= InvalidateVisual;
		_tab = tab;
		if (tab != null)
		{
			tab.Changed += InvalidateVisual;
			if (!tab.CameraInitialised && Bounds.Width > 0)
				Fit();
		}
		_dragStart = null;
		InvalidateVisual();
	}

	protected override void OnSizeChanged(SizeChangedEventArgs e)
	{
		base.OnSizeChanged(e);
		if (_tab is { CameraInitialised: false })
			Fit();
	}

	/// <summary>Zooms so the whole sheet fits (whole-number zoom when it's bigger than 1).</summary>
	public void Fit()
	{
		if (_tab is not { } t || Bounds.Width <= 0)
			return;
		double z = Math.Min((Bounds.Width - 40) / t.Original.Width, (Bounds.Height - 40) / t.Original.Height);
		t.Zoom = Math.Clamp(z >= 1 ? Math.Floor(z) : z, 1 / 8.0, 32);
		t.Center = new Point(t.Original.Width / 2.0, t.Original.Height / 2.0);
		t.CameraInitialised = true;
		InvalidateVisual();
	}

	/// <summary>Sets the camera (tests and "zoom to").</summary>
	public void SetView(Point center, double zoom)
	{
		if (_tab is not { } t)
			return;
		t.Center = center;
		t.Zoom = zoom;
		t.CameraInitialised = true;
		InvalidateVisual();
	}

	double Zoom => _tab?.Zoom ?? 1;

	public Point ImageToScreen(Point p) => _tab is { } t
		? new Point((p.X - t.Center.X) * t.Zoom + Bounds.Width / 2, (p.Y - t.Center.Y) * t.Zoom + Bounds.Height / 2)
		: p;

	public Point ScreenToImage(Point p) => _tab is { } t
		? new Point((p.X - Bounds.Width / 2) / t.Zoom + t.Center.X, (p.Y - Bounds.Height / 2) / t.Zoom + t.Center.Y)
		: p;

	(int x, int y) PixelAt(Point screen)
	{
		var p = ScreenToImage(screen);
		return ((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
	}

	Rect ScreenRect(PixelArea a) => new(ImageToScreen(new Point(a.X, a.Y)), ImageToScreen(new Point(a.Right, a.Bottom)));

	// ------------------------------------------------------------------ drawing

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Backdrop, new Rect(Bounds.Size));
		if (_tab is not { } t)
			return;
		var img = new Rect(ImageToScreen(new Point(0, 0)), ImageToScreen(new Point(t.Original.Width, t.Original.Height)));
		ctx.FillRectangle(PixelCanvas.Checker(), img);
		ctx.DrawImage(t.Bitmap, new Rect(0, 0, t.Original.Width, t.Original.Height), img);

		var g = t.Grid;
		if (t.ShowGrid && g.IsValid && g.CellWidth * Zoom >= 4 && g.CellHeight * Zoom >= 4)
		{
			int cols = g.Columns(t.Original.Width), rows = g.Rows(t.Original.Height);
			var view = new Rect(Bounds.Size);
			for (int r = 0; r < rows; r++)
				for (int c = 0; c < cols; c++)
				{
					var cell = ScreenRect(g.Cell(c, r));
					if (cell.Intersects(view))
						ctx.DrawRectangle(null, GridPen, cell.Deflate(0.5));
				}
		}

		var areas = t.AreaList;
		bool numbers = areas.Count > 1;
		for (int i = 0; i < areas.Count; i++)
		{
			var r = ScreenRect(areas[i]);
			ctx.FillRectangle(AreaFill, r);
			ctx.DrawRectangle(null, t.SelectedArea?.Area == areas[i] ? SelectedPen : AreaPen, r);
			if (numbers && r.Width >= 14 && r.Height >= 12)
				Label(ctx, (i + 1).ToString(CultureInfo.InvariantCulture), r.TopLeft + new Point(2, 2));
		}

		if (_dragStart is { } start && _moved)
		{
			var a = DragArea(start, PixelAt(_mouse));
			foreach (var area in a)
				ctx.DrawRectangle(new SolidColorBrush(Colors.White, 0.12), HoverPen, ScreenRect(area));
		}
		else if (_inside && t.SnapToGrid && !_panning)
		{
			var (px, py) = PixelAt(_mouse);
			if (g.CellAt(px, py, t.Source.Width, t.Source.Height) is { } cell)
			{
				var r = ScreenRect(g.Cell(cell.column, cell.row));
				ctx.DrawRectangle(null, ShadowPen, r);
				ctx.DrawRectangle(null, HoverPen, r);
			}
		}
	}

	static void Label(DrawingContext ctx, string text, Point at)
	{
		var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Brushes.White);
		var r = new Rect(at, new Size(ft.Width + 6, ft.Height + 1));
		ctx.FillRectangle(new SolidColorBrush(Accent), r, 3);
		ctx.DrawText(ft, at + new Point(3, 0));
	}

	/// <summary>The areas a drag from one pixel to another selects: cells (each, or their span) or a free rectangle.</summary>
	List<PixelArea> DragArea((int x, int y) a, (int x, int y) b)
	{
		var t = _tab!;
		var g = t.Grid;
		int w = t.Source.Width, h = t.Source.Height;
		if (t.SnapToGrid && g.IsValid)
		{
			var ca = g.CellAt(Math.Clamp(a.x, 0, w - 1), Math.Clamp(a.y, 0, h - 1), w, h) ?? Nearest(a);
			var cb = g.CellAt(Math.Clamp(b.x, 0, w - 1), Math.Clamp(b.y, 0, h - 1), w, h) ?? Nearest(b);
			if (ca == null || cb == null)
				return [];
			return t.SplitCells ? g.CellsBetween(ca.Value, cb.Value).ToList() : [g.Span(ca.Value, cb.Value)];
		}
		var r = PixelArea.FromCorners(a.x, a.y, b.x, b.y).Intersect(new PixelArea(0, 0, w, h));
		return r.IsEmpty ? [] : [r];
	}

	/// <summary>The cell nearest a pixel (for drags ending in a gap or beyond the edge).</summary>
	(int column, int row)? Nearest((int x, int y) p)
	{
		var t = _tab!;
		var g = t.Grid;
		int cols = g.Columns(t.Source.Width), rows = g.Rows(t.Source.Height);
		if (cols == 0 || rows == 0)
			return null;
		int c = Math.Clamp((p.x - g.OffsetX) / (g.CellWidth + g.GapX), 0, cols - 1);
		int r = Math.Clamp((p.y - g.OffsetY) / (g.CellHeight + g.GapY), 0, rows - 1);
		return (c, r);
	}

	// ------------------------------------------------------------------ input

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		if (_tab is not { } t)
			return;
		var point = e.GetCurrentPoint(this);
		_mouse = point.Position;
		var px = PixelAt(_mouse);
		bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
		if (point.Properties.IsMiddleButtonPressed || (_spaceDown && point.Properties.IsLeftButtonPressed))
		{
			_panning = true;
			_panStart = _mouse;
			_panCenter = t.Center;
			e.Pointer.Capture(this);
			return;
		}
		if (point.Properties.IsRightButtonPressed)
		{
			if (t.AreaAt(px.x, px.y) is { } hit)
				t.RemoveArea(hit);
			return;
		}
		if (!point.Properties.IsLeftButtonPressed)
			return;
		if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
		{
			t.PickBackground(px.x, px.y);
			return;
		}
		_dragStart = px;
		_additive = ctrl || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
		_moved = false;
		e.Pointer.Capture(this);
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		_mouse = e.GetPosition(this);
		_inside = true;
		if (_tab is { } t)
		{
			if (_panning)
				t.Center = _panCenter - (_mouse - _panStart) / t.Zoom;
			else if (_dragStart is { } s && PixelAt(_mouse) != s)
				_moved = true;
			var (x, y) = PixelAt(_mouse);
			if (_vm != null)
				_vm.CursorText = x >= 0 && y >= 0 && x < t.Original.Width && y < t.Original.Height
					? $"{x}, {y}" + (t.Grid.CellAt(x, y, t.Original.Width, t.Original.Height) is { } c ? $"   cell {c.column}, {c.row}" : "")
					: "";
		}
		InvalidateVisual();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		_panning = false;
		if (_tab is not { } t || _dragStart is not { } start)
			return;
		_dragStart = null;
		var end = PixelAt(e.GetPosition(this));
		if (!_moved)
		{
			// a click on a selected area: Ctrl drops it, otherwise it's shown in the list
			if (t.AreaAt(start.x, start.y) is { } hit)
			{
				if (_additive)
					t.RemoveArea(hit);
				else
					t.SelectedArea = t.Areas.FirstOrDefault(a => a.Area == hit);
				InvalidateVisual();
				return;
			}
			if (!t.SnapToGrid)
			{
				if (!_additive)
					t.SetAreas([], "Clear selection");
				return;
			}
		}
		var areas = DragArea(start, end);
		if (_additive)
			t.AddAreas(areas);
		else
			t.SetAreas(areas);
		InvalidateVisual();
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_inside = false;
		InvalidateVisual();
	}

	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		if (_tab is not { } t)
			return;
		var pos = e.GetPosition(this);
		var before = ScreenToImage(pos);
		double zoom = Math.Clamp(t.Zoom * Math.Pow(1.25, e.Delta.Y), 1 / 8.0, 48);
		t.Center = new Point(before.X - (pos.X - Bounds.Width / 2) / zoom, before.Y - (pos.Y - Bounds.Height / 2) / zoom);
		t.Zoom = zoom;
		e.Handled = true;
		InvalidateVisual();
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
