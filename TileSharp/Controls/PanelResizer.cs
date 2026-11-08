using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Plugins;

namespace TileSharp.Controls;

/// <summary>
/// Drag handle on the inner edge of a side panel: dragging it resizes <see cref="Target"/>, double-clicking
/// restores its default width. Dock it right after the panel, on the same side. It takes no room in the layout:
/// a few pixels either side of the border take the pointer, and the accent line shows while hovering or dragging.
/// With a <see cref="Key"/>, the width is remembered between runs (desktop).
/// </summary>
public sealed class PanelResizer : Control
{
	public static readonly StyledProperty<Control?> TargetProperty = AvaloniaProperty.Register<PanelResizer, Control?>(nameof(Target));
	public static readonly StyledProperty<string?> KeyProperty = AvaloniaProperty.Register<PanelResizer, string?>(nameof(Key));
	public static readonly StyledProperty<double> MinSizeProperty = AvaloniaProperty.Register<PanelResizer, double>(nameof(MinSize), 180);
	public static readonly StyledProperty<double> MaxSizeProperty = AvaloniaProperty.Register<PanelResizer, double>(nameof(MaxSize), 900);

	const double Grab = 7;
	static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#3574F0"));

	bool _hover, _dragging;
	double _startX, _startWidth, _default = double.NaN;
	Control? _watched;

	public PanelResizer()
	{
		Cursor = new Cursor(StandardCursorType.SizeWestEast);
		Width = Grab;
		// no room taken: the handle straddles the panel's border
		Margin = new Thickness(-Grab / 2, 0);
		ZIndex = 10;
	}

	/// <summary>The panel to resize.</summary>
	public Control? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
	/// <summary>Remembers the width under this name between runs.</summary>
	public string? Key { get => GetValue(KeyProperty); set => SetValue(KeyProperty, value); }
	public double MinSize { get => GetValue(MinSizeProperty); set => SetValue(MinSizeProperty, value); }
	public double MaxSize { get => GetValue(MaxSizeProperty); set => SetValue(MaxSizeProperty, value); }

	/// <summary>Raised when a drag (or a reset) finished, with the new width.</summary>
	public event Action<double>? Resized;

	/// <summary>Dragging right makes the panel wider when it sits on the left; narrower when on the right.</summary>
	bool PanelOnLeft => DockPanel.GetDock(this) == Avalonia.Controls.Dock.Left;

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == TargetProperty)
		{
			if (_watched != null)
				_watched.PropertyChanged -= OnTargetChanged;
			_watched = Target;
			if (_watched != null)
			{
				_watched.PropertyChanged += OnTargetChanged;
				_default = _watched.Width;
				IsVisible = _watched.IsVisible;
			}
			ApplySaved();
		}
		else if (change.Property == KeyProperty)
			ApplySaved();
	}

	/// <summary>The remembered width, once both the panel and the name are known (XAML sets them in either order).</summary>
	void ApplySaved()
	{
		if (_watched != null && Key is { } key && PanelSizes.Get(key) is { } saved)
			_watched.Width = Clamp(saved);
	}

	// the handle shows only with its panel
	void OnTargetChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property == IsVisibleProperty)
			IsVisible = _watched!.IsVisible;
	}

	double Clamp(double width)
	{
		double max = MaxSize;
		// keep room for the editor: a panel takes at most about half the window
		if (Parent is Control { Bounds.Width: > 0 } parent)
			max = Math.Min(max, Math.Max(MinSize, parent.Bounds.Width * 0.5));
		return Math.Clamp(width, MinSize, max);
	}

	public override void Render(DrawingContext ctx)
	{
		// transparent fill so the whole grab area takes the pointer; the accent line while hovering or dragging
		ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
		if (_hover || _dragging)
			ctx.FillRectangle(Accent, new Rect(Bounds.Width / 2 - 1, 0, 2, Bounds.Height));
	}

	protected override void OnPointerEntered(PointerEventArgs e)
	{
		base.OnPointerEntered(e);
		_hover = true;
		InvalidateVisual();
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_hover = false;
		InvalidateVisual();
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		if (Target is not { } target || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
			return;
		if (e.ClickCount == 2 && !double.IsNaN(_default))
		{
			target.Width = Clamp(_default);
			Finish();
			e.Handled = true;
			return;
		}
		_dragging = true;
		// measured against the window, which doesn't move while the handle does
		_startX = e.GetPosition(TopLevel.GetTopLevel(this)).X;
		_startWidth = target.Bounds.Width > 0 ? target.Bounds.Width : target.Width;
		e.Pointer.Capture(this);
		e.Handled = true;
		InvalidateVisual();
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		if (!_dragging || Target is not { } target)
			return;
		double dx = e.GetPosition(TopLevel.GetTopLevel(this)).X - _startX;
		target.Width = Math.Round(Clamp(_startWidth + (PanelOnLeft ? dx : -dx)));
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		if (!_dragging)
			return;
		_dragging = false;
		e.Pointer.Capture(null);
		Finish();
		InvalidateVisual();
	}

	void Finish()
	{
		if (Target is not { } target)
			return;
		if (Key is { } key)
			PanelSizes.Set(key, target.Width);
		Resized?.Invoke(target.Width);
	}
}

/// <summary>Panel widths remembered between runs, in the app settings (desktop only).</summary>
public static class PanelSizes
{
	static Dictionary<string, double>? _cache;

	public static double? Get(string key)
	{
		_cache ??= AppSettings.Load().PanelSizes;
		return _cache.TryGetValue(key, out var v) ? v : null;
	}

	public static void Set(string key, double width)
	{
		var settings = AppSettings.Load();
		settings.PanelSizes[key] = width;
		settings.Save();
		_cache = settings.PanelSizes;
	}

	/// <summary>
	/// Saves a preference for the next run without changing what this run reads (each window keeps its own while open).
	/// </summary>
	public static void Remember(string key, double value)
	{
		var settings = AppSettings.Load();
		settings.PanelSizes[key] = value;
		settings.Save();
	}

	/// <summary>Forgets what was read (tests switch the config folder).</summary>
	public static void Reload() => _cache = null;
}
