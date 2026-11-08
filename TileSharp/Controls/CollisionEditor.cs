using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.Controls;

/// <summary>
/// A tile or sprite frame shown big, with its collision shapes on top: red where it blocks, green for walkable.
/// Drag to draw a box or circle (<see cref="Mode"/>), or click a polygon's points (click the first one again,
/// double-click or press Enter to close it). A new shape replaces what's there, or joins it while
/// <see cref="Adding"/> is on or Shift is held. Right-click a shape to take it away. Everything snaps to whole pixels.
/// </summary>
public sealed class CollisionEditor : Control
{
	public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<CollisionEditor, Bitmap?>(nameof(Source));
	public static readonly StyledProperty<Rect> SourceRectProperty = AvaloniaProperty.Register<CollisionEditor, Rect>(nameof(SourceRect));
	public static readonly StyledProperty<Collision> ShapeProperty = AvaloniaProperty.Register<CollisionEditor, Collision>(nameof(Shape));
	public static readonly StyledProperty<string> ModeProperty = AvaloniaProperty.Register<CollisionEditor, string>(nameof(Mode), "box");
	public static readonly StyledProperty<bool> AddingProperty = AvaloniaProperty.Register<CollisionEditor, bool>(nameof(Adding));

	static readonly IBrush BlockFill = new SolidColorBrush(Color.FromArgb(110, 255, 50, 70));
	static readonly IPen BlockPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 80, 96)), 1.5);
	static readonly IBrush WalkFill = new SolidColorBrush(Color.FromArgb(80, 80, 220, 120));
	static readonly IPen WalkPen = new Pen(new SolidColorBrush(Color.FromRgb(90, 220, 130)), 1.5, new DashStyle([4, 3], 0));
	static readonly IPen DrawPen = new Pen(Brushes.White, 1, new DashStyle([3, 3], 0));
	static readonly IPen NewPen = new Pen(Brushes.White, 1.5);
	static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1);

	(double x, double y)? _dragStart;
	(double x, double y) _dragEnd;
	readonly List<Vector2> _polygon = new();
	(double x, double y) _hover;
	long _lastClick;
	KeyModifiers _modifiers;

	static CollisionEditor() => AffectsRender<CollisionEditor>(SourceProperty, SourceRectProperty, ShapeProperty, ModeProperty);

	public CollisionEditor()
	{
		RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
		ClipToBounds = true;
		Focusable = true;
		Cursor = new Cursor(StandardCursorType.Cross);
	}

	public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
	/// <summary>The tile or frame within <see cref="Source"/>, in image pixels.</summary>
	public Rect SourceRect { get => GetValue(SourceRectProperty); set => SetValue(SourceRectProperty, value); }
	public Collision Shape { get => GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
	/// <summary>What drawing makes: "box", "circle" or "polygon".</summary>
	public string Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
	/// <summary>New shapes join the ones there (Shift does the opposite).</summary>
	public bool Adding { get => GetValue(AddingProperty); set => SetValue(AddingProperty, value); }

	/// <summary>The collision after a shape was drawn or taken away (in the tile's or frame's pixels).</summary>
	public event Action<Collision>? Drawn;

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		// a polygon half drawn on another tile, or in another mode, goes
		if (change.Property == SourceRectProperty || change.Property == ModeProperty)
			_polygon.Clear();
	}

	/// <summary>Whole-number zoom that fits the tile or frame, and where it sits.</summary>
	(double scale, Point origin) Layout()
	{
		var r = SourceRect;
		if (r.Width <= 0 || r.Height <= 0)
			return (1, default);
		double scale = Math.Max(1, Math.Floor(Math.Min((Bounds.Width - 16) / r.Width, (Bounds.Height - 16) / r.Height)));
		return (scale, new Point(Math.Round((Bounds.Width - r.Width * scale) / 2), Math.Round((Bounds.Height - r.Height * scale) / 2)));
	}

	int TileW => (int)SourceRect.Width;
	int TileH => (int)SourceRect.Height;

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
		if (Source is not { } src || SourceRect is not { Width: > 0, Height: > 0 } r)
			return;
		var (scale, o) = Layout();
		var area = new Rect(o, new Size(r.Width * scale, r.Height * scale));
		ctx.FillRectangle(PixelCanvas.Checker(), area);
		ctx.DrawImage(src, r, area);
		if (scale >= 6)
		{
			for (int x = 1; x < r.Width; x++)
				ctx.DrawLine(GridPen, new Point(o.X + x * scale, area.Top), new Point(o.X + x * scale, area.Bottom));
			for (int y = 1; y < r.Height; y++)
				ctx.DrawLine(GridPen, new Point(area.Left, o.Y + y * scale), new Point(area.Right, o.Y + y * scale));
		}

		Point P(double x, double y) => new(o.X + x * scale, o.Y + y * scale);
		bool walk = Shape.Clears;
		// while a new shape replaces the others, they're dimmed
		using (ctx.PushOpacity((_dragStart != null || _polygon.Count > 0) && !WillAdd() ? 0.35 : 1))
			foreach (var part in Shape.Parts(TileW, TileH))
				DrawPart(ctx, part, P, scale, walk ? WalkFill : BlockFill, walk ? WalkPen : BlockPen);

		if (_dragStart is { } s)
		{
			var (x, y, w, h) = Box(s, _dragEnd);
			DrawPart(ctx, new TileShape(Mode == "circle" ? ShapeKind.Circle : ShapeKind.Box, x, y, w, h), P, scale, BlockFill, NewPen);
			ctx.DrawRectangle(null, DrawPen, area);
		}
		if (_polygon.Count > 0)
		{
			var geo = new StreamGeometry();
			using (var g = geo.Open())
			{
				g.BeginFigure(P(_polygon[0].X, _polygon[0].Y), false);
				foreach (var p in _polygon.Skip(1))
					g.LineTo(P(p.X, p.Y));
				g.LineTo(P(Math.Round(_hover.x), Math.Round(_hover.y)));
				g.EndFigure(false);
			}
			ctx.DrawGeometry(null, NewPen, geo);
			foreach (var p in _polygon)
				ctx.DrawRectangle(Brushes.White, null, new Rect(P(p.X, p.Y) - new Point(2.5, 2.5), new Size(5, 5)));
		}
	}

	static void DrawPart(DrawingContext ctx, TileShape part, Func<double, double, Point> at, double scale, IBrush fill, IPen pen)
	{
		switch (part.Kind)
		{
			case ShapeKind.Circle:
			{
				double r = Math.Min(part.W, part.H) / 2.0 * scale;
				ctx.DrawEllipse(fill, pen, at(part.X + part.W / 2.0, part.Y + part.H / 2.0), r, r);
				break;
			}
			case ShapeKind.Polygon when part.Points is { Length: >= 3 } pts:
			{
				var geo = new StreamGeometry();
				using (var g = geo.Open())
				{
					g.BeginFigure(at(pts[0].X, pts[0].Y), true);
					foreach (var p in pts.Skip(1))
						g.LineTo(at(p.X, p.Y));
					g.EndFigure(true);
				}
				ctx.DrawGeometry(fill, pen, geo);
				break;
			}
			default:
				ctx.DrawRectangle(fill, pen, new Rect(at(part.X, part.Y), at(part.X + part.W, part.Y + part.H)).Deflate(0.75));
				break;
		}
	}

	(double x, double y) PixelAt(Point p)
	{
		var (scale, o) = Layout();
		return (Math.Clamp((p.X - o.X) / scale, 0, SourceRect.Width), Math.Clamp((p.Y - o.Y) / scale, 0, SourceRect.Height));
	}

	/// <summary>The box between two points, grown to whole pixels (at least one).</summary>
	(float x, float y, float w, float h) Box((double x, double y) a, (double x, double y) b)
	{
		double x0 = Math.Floor(Math.Min(a.x, b.x)), y0 = Math.Floor(Math.Min(a.y, b.y));
		double x1 = Math.Max(x0 + 1, Math.Ceiling(Math.Max(a.x, b.x))), y1 = Math.Max(y0 + 1, Math.Ceiling(Math.Max(a.y, b.y)));
		x1 = Math.Min(x1, SourceRect.Width);
		y1 = Math.Min(y1, SourceRect.Height);
		return ((float)x0, (float)y0, (float)(x1 - x0), (float)(y1 - y0));
	}

	/// <summary>Whether a new shape joins the others (the Add toggle, flipped by Shift).</summary>
	bool WillAdd() => Adding != _modifiers.HasFlag(KeyModifiers.Shift);

	/// <summary>Shapes there now that a new one can join: drawn ones (not "solid" or "walk over").</summary>
	List<TileShape> Kept() => Shape.Kind is CollisionKind.Box or CollisionKind.Circle or CollisionKind.Shapes ? Shape.Parts(TileW, TileH).ToList() : [];

	void Finish(TileShape shape)
	{
		var shapes = WillAdd() ? Kept() : [];
		shapes.Add(shape);
		Drawn?.Invoke(Collision.Of(shapes));
	}

	void ClosePolygon()
	{
		if (_polygon.Count >= 3)
			Finish(TileShape.Polygon(_polygon.ToList()));
		_polygon.Clear();
		InvalidateVisual();
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		_modifiers = e.KeyModifiers;
		if (Source == null)
			return;
		var point = e.GetCurrentPoint(this);
		var at = PixelAt(e.GetPosition(this));
		if (point.Properties.IsRightButtonPressed)
		{
			if (_polygon.Count > 0)
			{
				// right-click while drawing takes back the last point
				_polygon.RemoveAt(_polygon.Count - 1);
				InvalidateVisual();
				return;
			}
			// takes away the topmost shape under the pointer
			var shapes = Shape.Parts(TileW, TileH).ToList();
			int hit = shapes.FindLastIndex(p => p.Contains((float)at.x, (float)at.y));
			if (hit >= 0 && Shape.Kind != CollisionKind.Walkable)
			{
				shapes.RemoveAt(hit);
				Drawn?.Invoke(Collision.Of(shapes));
			}
			return;
		}
		if (!point.Properties.IsLeftButtonPressed)
			return;
		if (Mode == "polygon")
		{
			var p = new Vector2((float)Math.Round(at.x), (float)Math.Round(at.y));
			long now = Environment.TickCount64;
			bool doubleClick = now - _lastClick < 350;
			_lastClick = now;
			var (scale, _) = Layout();
			// clicking the first point (or double-clicking) closes it
			if (_polygon.Count >= 3 && (doubleClick || Vector2.Distance(p, _polygon[0]) * scale < 8))
			{
				ClosePolygon();
				return;
			}
			if (_polygon.Count == 0 || _polygon[^1] != p)
				_polygon.Add(p);
			InvalidateVisual();
			return;
		}
		_dragStart = _dragEnd = at;
		e.Pointer.Capture(this);
		InvalidateVisual();
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		_modifiers = e.KeyModifiers;
		_hover = PixelAt(e.GetPosition(this));
		if (_dragStart != null)
			_dragEnd = _hover;
		if (_dragStart != null || _polygon.Count > 0)
			InvalidateVisual();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		_modifiers = e.KeyModifiers;
		if (_dragStart is not { } s)
			return;
		_dragStart = null;
		e.Pointer.Capture(null);
		var (x, y, w, h) = Box(s, PixelAt(e.GetPosition(this)));
		Finish(new TileShape(Mode == "circle" ? ShapeKind.Circle : ShapeKind.Box, x, y, w, h));
		InvalidateVisual();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		_modifiers = e.KeyModifiers;
		if (_polygon.Count == 0)
			return;
		switch (e.Key)
		{
			case Key.Enter:
				ClosePolygon();
				e.Handled = true;
				break;
			case Key.Escape:
				_polygon.Clear();
				InvalidateVisual();
				e.Handled = true;
				break;
			case Key.Back:
				_polygon.RemoveAt(_polygon.Count - 1);
				InvalidateVisual();
				e.Handled = true;
				break;
		}
	}
}
