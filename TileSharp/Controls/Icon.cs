using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace TileSharp.Controls;

/// <summary>
/// A 16x16 line icon (see Themes/Icons.axaml). Strokes with the inherited Foreground,
/// so buttons recolour their icons through the normal foreground styles.
/// </summary>
public sealed class Icon : Control
{
	public static readonly StyledProperty<Geometry?> DataProperty =
		AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

	public static readonly StyledProperty<IBrush?> ForegroundProperty =
		TextElement.ForegroundProperty.AddOwner<Icon>();

	public static readonly StyledProperty<bool> FilledProperty =
		AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

	public static readonly StyledProperty<double> StrokeWidthProperty =
		AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), 1.25);

	static Icon()
	{
		AffectsRender<Icon>(DataProperty, ForegroundProperty, FilledProperty, StrokeWidthProperty);
	}

	public Icon()
	{
		Width = 16;
		Height = 16;
	}

	public Geometry? Data
	{
		get => GetValue(DataProperty);
		set => SetValue(DataProperty, value);
	}

	public IBrush? Foreground
	{
		get => GetValue(ForegroundProperty);
		set => SetValue(ForegroundProperty, value);
	}

	public bool Filled
	{
		get => GetValue(FilledProperty);
		set => SetValue(FilledProperty, value);
	}

	public double StrokeWidth
	{
		get => GetValue(StrokeWidthProperty);
		set => SetValue(StrokeWidthProperty, value);
	}

	public override void Render(DrawingContext ctx)
	{
		if (Data is not { } data || Foreground is not { } brush)
			return;
		double scale = Math.Min(Bounds.Width, Bounds.Height) / 16;
		var pen = new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
		using (ctx.PushTransform(Matrix.CreateScale(scale, scale)))
			ctx.DrawGeometry(Filled ? brush : null, pen, data);
	}
}

/// <summary>A collapsible inspector section with a chevron header (styled in Themes/Studio.axaml).</summary>
public sealed class Section : HeaderedContentControl
{
	public static readonly StyledProperty<bool> IsExpandedProperty =
		AvaloniaProperty.Register<Section, bool>(nameof(IsExpanded), true, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

	public bool IsExpanded
	{
		get => GetValue(IsExpandedProperty);
		set => SetValue(IsExpandedProperty, value);
	}
}

/// <summary>A labelled form row: label on the left, editor on the right.</summary>
public sealed class Field : HeaderedContentControl
{
}
