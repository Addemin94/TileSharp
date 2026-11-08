using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.ViewModels;

namespace TileSharp.Controls;

/// <summary>
/// A world's maps side by side, each as a picture of itself. Drag a map to move it (it snaps to its cells; Alt moves it
/// freely), double-click to open it, middle or right drag to pan, the wheel to zoom.
/// </summary>
public sealed class WorldCanvas : Control
{
	public static readonly StyledProperty<IEnumerable?> ItemsProperty = AvaloniaProperty.Register<WorldCanvas, IEnumerable?>(nameof(Items));
	public static readonly StyledProperty<WorldMapItem?> SelectedProperty = AvaloniaProperty.Register<WorldCanvas, WorldMapItem?>(nameof(Selected), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
	public static readonly StyledProperty<int> RevisionProperty = AvaloniaProperty.Register<WorldCanvas, int>(nameof(Revision));

	static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#1E1F22"));
	static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1);
	static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 2);
	static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), 1);
	static readonly IBrush LabelBack = new SolidColorBrush(Color.FromArgb(190, 30, 31, 34));
	static readonly Typeface Face = new(FontFamily.Default);

	Point _center;
	double _zoom = 0.5;
	bool _placed;
	Point? _panFrom;
	Point _panCenter;
	WorldMapItem? _dragging;
	Point _dragFrom;
	(int x, int y) _dragStart;

	static WorldCanvas() => AffectsRender<WorldCanvas>(ItemsProperty, SelectedProperty, RevisionProperty);

	public WorldCanvas()
	{
		ClipToBounds = true;
		Focusable = true;
		RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
	}

	public IEnumerable? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
	public WorldMapItem? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
	/// <summary>Bumped when maps move or change (redraw).</summary>
	public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

	/// <summary>A map was dragged from one place to another (pixels).</summary>
	public event Action<WorldMapItem, (int x, int y), (int x, int y)>? Moved;
	/// <summary>A map was double-clicked.</summary>
	public event Action<WorldMapItem>? Opened;

	IEnumerable<WorldMapItem> Maps => Items?.OfType<WorldMapItem>() ?? [];

	public Point WorldToScreen(Point w) => new((w.X - _center.X) * _zoom + Bounds.Width / 2, (w.Y - _center.Y) * _zoom + Bounds.Height / 2);
	public Point ScreenToWorld(Point s) => new((s.X - Bounds.Width / 2) / _zoom + _center.X, (s.Y - Bounds.Height / 2) / _zoom + _center.Y);

	/// <summary>Fits every map in view.</summary>
	public void Fit()
	{
		FitView();
		InvalidateVisual();
	}

	void FitView()
	{
		var maps = Maps.ToList();
		if (maps.Count == 0 || Bounds.Width <= 0)
			return;
		double x0 = maps.Min(m => m.X), y0 = maps.Min(m => m.Y), x1 = maps.Max(m => m.X + m.Width), y1 = maps.Max(m => m.Y + m.Height);
		_center = new Point((x0 + x1) / 2, (y0 + y1) / 2);
		_zoom = Math.Clamp(Math.Min((Bounds.Width - 80) / Math.Max(1, x1 - x0), (Bounds.Height - 80) / Math.Max(1, y1 - y0)), 0.02, 8);
	}

	public override void Render(DrawingContext ctx)
	{
		ctx.FillRectangle(Backdrop, new Rect(Bounds.Size));
		var maps = Maps.ToList();
		if (!_placed && maps.Count > 0 && Bounds.Width > 0)
		{
			_placed = true;
			FitView();
		}
		// a faint grid every 16 px when close enough, to line maps up by eye
		double step = 16 * _zoom;
		if (step >= 8)
		{
			var tl = ScreenToWorld(new Point(0, 0));
			for (double x = Math.Floor(tl.X / 16) * 16; ; x += 16)
			{
				double sx = WorldToScreen(new Point(x, 0)).X;
				if (sx > Bounds.Width)
					break;
				ctx.DrawLine(GridPen, new Point(sx, 0), new Point(sx, Bounds.Height));
			}
			for (double y = Math.Floor(tl.Y / 16) * 16; ; y += 16)
			{
				double sy = WorldToScreen(new Point(0, y)).Y;
				if (sy > Bounds.Height)
					break;
				ctx.DrawLine(GridPen, new Point(0, sy), new Point(Bounds.Width, sy));
			}
		}
		foreach (var m in maps)
		{
			var r = new Rect(WorldToScreen(new Point(m.X, m.Y)), new Size(m.Width * _zoom, m.Height * _zoom));
			if (m.Picture is { } pic)
				ctx.DrawImage(pic, new Rect(pic.Size), r);
			else
				ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), r);
			ctx.DrawRectangle(null, m == Selected ? SelectedPen : Border, r);
			var text = new FormattedText(m.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, Brushes.White);
			var label = new Rect(r.X + 6, r.Y + 6, text.Width + 10, text.Height + 4);
			ctx.FillRectangle(LabelBack, label, 4);
			ctx.DrawText(text, label.TopLeft + new Point(5, 2));
		}
	}

	WorldMapItem? HitTest(Point screen)
	{
		var w = ScreenToWorld(screen);
		return Maps.LastOrDefault(m => w.X >= m.X && w.X < m.X + m.Width && w.Y >= m.Y && w.Y < m.Y + m.Height);
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		Focus();
		var p = e.GetCurrentPoint(this);
		if (p.Properties.IsMiddleButtonPressed || p.Properties.IsRightButtonPressed)
		{
			_panFrom = p.Position;
			_panCenter = _center;
			e.Pointer.Capture(this);
			return;
		}
		if (!p.Properties.IsLeftButtonPressed)
			return;
		var hit = HitTest(p.Position);
		Selected = hit;
		if (hit == null)
			return;
		if (e.ClickCount >= 2)
		{
			Opened?.Invoke(hit);
			return;
		}
		_dragging = hit;
		_dragFrom = ScreenToWorld(p.Position);
		_dragStart = (hit.X, hit.Y);
		e.Pointer.Capture(this);
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		var pos = e.GetPosition(this);
		if (_panFrom is { } from)
		{
			_center = _panCenter - (pos - from) / _zoom;
			InvalidateVisual();
			return;
		}
		if (_dragging is not { } m)
			return;
		var w = ScreenToWorld(pos);
		double x = _dragStart.x + w.X - _dragFrom.X, y = _dragStart.y + w.Y - _dragFrom.Y;
		// snap to the map's cells, so neighbouring maps line up (Alt: free)
		int snap = e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 1 : Math.Max(1, m.CellSize);
		m.X = (int)(Math.Round(x / snap) * snap);
		m.Y = (int)(Math.Round(y / snap) * snap);
		InvalidateVisual();
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		_panFrom = null;
		if (_dragging is { } m)
		{
			_dragging = null;
			if ((m.X, m.Y) != _dragStart)
				Moved?.Invoke(m, _dragStart, (m.X, m.Y));
		}
	}

	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		var pos = e.GetPosition(this);
		var before = ScreenToWorld(pos);
		_zoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.2 : 1 / 1.2), 0.02, 8);
		var after = ScreenToWorld(pos);
		_center += before - after;
		InvalidateVisual();
		e.Handled = true;
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (e.Key == Key.Home)
		{
			Fit();
			e.Handled = true;
		}
	}
}
