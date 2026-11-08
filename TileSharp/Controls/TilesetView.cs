using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using TileSharp.Core.Model;

namespace TileSharp.Controls;

/// <summary>
/// A tileset image with its tile grid. Click or drag to select a rectangle of tiles. Like the map view, the middle
/// button drags it around inside its scroll viewer, and Ctrl+wheel zooms around the pointer.
/// </summary>
public sealed class TilesetView : Control
{
	public static readonly StyledProperty<Bitmap?> SourceProperty =
		AvaloniaProperty.Register<TilesetView, Bitmap?>(nameof(Source));

	public static readonly StyledProperty<Tileset?> TilesetProperty =
		AvaloniaProperty.Register<TilesetView, Tileset?>(nameof(Tileset));

	public static readonly StyledProperty<PixelRect> SelectionProperty =
		AvaloniaProperty.Register<TilesetView, PixelRect>(nameof(Selection), new PixelRect(0, 0, 1, 1),
			defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

	public static readonly StyledProperty<double> ScaleProperty =
		AvaloniaProperty.Register<TilesetView, double>(nameof(Scale), 2);

	public static readonly StyledProperty<bool> IsReadOnlyProperty =
		AvaloniaProperty.Register<TilesetView, bool>(nameof(IsReadOnly));

	/// <summary>Shows each tile's collision shape (collision mode).</summary>
	public static readonly StyledProperty<bool> ShowCollisionProperty =
		AvaloniaProperty.Register<TilesetView, bool>(nameof(ShowCollision));

	/// <summary>Bumped by the owner when the tileset's geometry (tile size, margin...) changed.</summary>
	public static readonly StyledProperty<int> RevisionProperty =
		AvaloniaProperty.Register<TilesetView, int>(nameof(Revision));

	static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1);
	static readonly IPen SelectPen = new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 2);
	static readonly IBrush SelectFill = new SolidColorBrush(Color.FromArgb(50, 53, 116, 240));
	static readonly IBrush Back = new SolidColorBrush(Color.Parse("#25262A"));
	static readonly IBrush BlockFill = new SolidColorBrush(Color.FromArgb(100, 255, 50, 70));
	static readonly IPen BlockPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 80, 96)), 1);
	static readonly IBrush WalkFill = new SolidColorBrush(Color.FromArgb(70, 80, 220, 120));

	static TilesetView()
	{
		AffectsMeasure<TilesetView>(SourceProperty, ScaleProperty);
		AffectsRender<TilesetView>(SourceProperty, TilesetProperty, SelectionProperty, ScaleProperty, RevisionProperty, ShowCollisionProperty);
	}

	public TilesetView()
	{
		RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
		ClipToBounds = true;
	}

	public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
	public Tileset? Tileset { get => GetValue(TilesetProperty); set => SetValue(TilesetProperty, value); }
	public PixelRect Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
	public double Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
	public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
	public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }
	public bool ShowCollision { get => GetValue(ShowCollisionProperty); set => SetValue(ShowCollisionProperty, value); }

	(int x, int y)? _dragStart;
	// panning: the scroll viewer's offset and the pointer (in the viewer's coordinates) when it started
	ScrollViewer? _panViewer;
	Point _panStart;
	Vector _panOffset;

	static readonly double[] Zooms = [1, 1.5, 2, 3, 4, 6, 8];

	protected override Size MeasureOverride(Size availableSize) =>
		Source is { } s ? new Size(s.PixelSize.Width * Scale, s.PixelSize.Height * Scale) : new Size(0, 0);

	Rect TileRect(Tileset t, int x, int y) => new(
		(t.Margin + x * (t.TileWidth + t.Spacing)) * Scale, (t.Margin + y * (t.TileHeight + t.Spacing)) * Scale,
		t.TileWidth * Scale, t.TileHeight * Scale);

	public override void Render(DrawingContext ctx)
	{
		if (Source is not { } src)
			return;
		var size = new Size(src.PixelSize.Width * Scale, src.PixelSize.Height * Scale);
		ctx.FillRectangle(Back, new Rect(size));
		ctx.DrawImage(src, new Rect(size));
		if (Tileset is not { } t || t.TileWidth <= 0 || t.TileHeight <= 0)
			return;
		int cols = t.Columns(src.PixelSize.Width), rows = t.Rows(src.PixelSize.Height);
		var pen = GridPen;
		for (int y = 0; y < rows; y++)
			for (int x = 0; x < cols; x++)
				ctx.DrawRectangle(null, pen, TileRect(t, x, y).Deflate(0.5));
		foreach (var id in t.Animations.Keys)
		{
			var tr = TileRect(t, id % cols, id / cols);
			PixelCanvas.DrawPlayBadge(ctx, new Point(tr.Right - 12, tr.Y + 1));
		}
		if (ShowCollision)
			foreach (var (id, c) in t.Collisions)
			{
				if (c.Kind == CollisionKind.None || id / cols >= rows)
					continue;
				var tr = TileRect(t, id % cols, id / cols);
				if (c.Clears)
				{
					ctx.FillRectangle(WalkFill, tr);
					continue;
				}
				foreach (var part in c.Parts(t.TileWidth, t.TileHeight))
					switch (part.Kind)
					{
						case ShapeKind.Circle:
						{
							double radius = Math.Min(part.W, part.H) / 2 * Scale;
							ctx.DrawEllipse(BlockFill, BlockPen, new Point(tr.X + (part.X + part.W / 2) * Scale, tr.Y + (part.Y + part.H / 2) * Scale), radius, radius);
							break;
						}
						case ShapeKind.Polygon when part.Points is { Length: >= 3 } pts:
						{
							var geo = new StreamGeometry();
							using (var g = geo.Open())
							{
								g.BeginFigure(new Point(tr.X + pts[0].X * Scale, tr.Y + pts[0].Y * Scale), true);
								foreach (var p in pts.Skip(1))
									g.LineTo(new Point(tr.X + p.X * Scale, tr.Y + p.Y * Scale));
								g.EndFigure(true);
							}
							ctx.DrawGeometry(BlockFill, BlockPen, geo);
							break;
						}
						default:
							ctx.DrawRectangle(BlockFill, BlockPen, new Rect(tr.X + part.X * Scale, tr.Y + part.Y * Scale, part.W * Scale, part.H * Scale).Deflate(0.5));
							break;
					}
			}
		if (IsReadOnly)
			return;
		var s = Selection;
		var a = TileRect(t, s.X, s.Y);
		var b = TileRect(t, s.X + s.Width - 1, s.Y + s.Height - 1);
		var r = new Rect(a.TopLeft, b.BottomRight);
		ctx.FillRectangle(SelectFill, r);
		ctx.DrawRectangle(null, SelectPen, r);
	}

	(int x, int y)? TileAt(Point p)
	{
		if (Tileset is not { } t || Source is not { } src)
			return null;
		int cols = t.Columns(src.PixelSize.Width), rows = t.Rows(src.PixelSize.Height);
		int x = (int)Math.Floor((p.X / Scale - t.Margin) / (t.TileWidth + t.Spacing));
		int y = (int)Math.Floor((p.Y / Scale - t.Margin) / (t.TileHeight + t.Spacing));
		return (Math.Clamp(x, 0, cols - 1), Math.Clamp(y, 0, rows - 1));
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		var props = e.GetCurrentPoint(this).Properties;
		if (props.IsMiddleButtonPressed && this.FindAncestorOfType<ScrollViewer>() is { } viewer)
		{
			_panViewer = viewer;
			_panStart = e.GetPosition(viewer);
			_panOffset = viewer.Offset;
			Cursor = new Cursor(StandardCursorType.SizeAll);
			e.Pointer.Capture(this);
			e.Handled = true;
			return;
		}
		if (IsReadOnly || !props.IsLeftButtonPressed || TileAt(e.GetPosition(this)) is not { } tile)
			return;
		_dragStart = tile;
		Selection = new PixelRect(tile.x, tile.y, 1, 1);
		e.Pointer.Capture(this);
		e.Handled = true;
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		if (_panViewer is { } viewer)
		{
			// the content follows the pointer, like grabbing the map in the map view
			viewer.Offset = _panOffset - (e.GetPosition(viewer) - _panStart);
			return;
		}
		if (_dragStart is not { } s || TileAt(e.GetPosition(this)) is not { } t)
			return;
		Selection = new PixelRect(Math.Min(s.x, t.x), Math.Min(s.y, t.y), Math.Abs(s.x - t.x) + 1, Math.Abs(s.y - t.y) + 1);
	}

	/// <summary>A selection was made with the mouse (raised on release, with the keys held then).</summary>
	public event Action<PixelRect, KeyModifiers>? Picked;

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		if (_dragStart != null)
			Picked?.Invoke(Selection, e.KeyModifiers);
		_dragStart = null;
		if (_panViewer != null)
		{
			_panViewer = null;
			Cursor = null;
		}
		e.Pointer.Capture(null);
	}

	/// <summary>Ctrl+wheel zooms in steps, keeping the tile under the pointer where it is; the plain wheel scrolls.</summary>
	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || Source == null)
		{
			base.OnPointerWheelChanged(e);
			return;
		}
		e.Handled = true;
		int i = Array.FindIndex(Zooms, z => z >= Scale - 1e-6);
		if (i < 0)
			i = Zooms.Length - 1;
		double next = Zooms[Math.Clamp(i + (e.Delta.Y > 0 ? 1 : -1), 0, Zooms.Length - 1)];
		ZoomTo(next, e.GetPosition(this));
	}

	/// <summary>Sets the zoom, keeping the image point under <paramref name="at"/> (in this control's coordinates) in place.</summary>
	public void ZoomTo(double scale, Point at)
	{
		if (Math.Abs(scale - Scale) < 1e-6)
			return;
		var viewer = this.FindAncestorOfType<ScrollViewer>();
		var image = at / Scale;
		var onScreen = viewer != null ? this.TranslatePoint(at, viewer) ?? at : at;
		Scale = scale;
		if (viewer == null)
			return;
		viewer.UpdateLayout();
		// put the same image point back under the pointer
		var content = image * scale;
		var origin = this.TranslatePoint(new Point(0, 0), viewer.Presenter ?? (Visual)viewer) ?? default;
		viewer.Offset = new Vector(viewer.Offset.X + origin.X + content.X - onScreen.X, viewer.Offset.Y + origin.Y + content.Y - onScreen.Y);
	}
}
