using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TileSharp.Controls;

/// <summary>A small image shown crisp at the largest whole-number zoom that fits, over a checkerboard.</summary>
public sealed class PixelTile : Control
{
	public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<PixelTile, Bitmap?>(nameof(Source));

	static PixelTile() => AffectsRender<PixelTile>(SourceProperty);

	public PixelTile() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

	public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

	public override void Render(DrawingContext ctx)
	{
		if (Source is not { } src || src.PixelSize.Width == 0 || src.PixelSize.Height == 0)
			return;
		double scale = Math.Floor(Math.Min(Bounds.Width / src.PixelSize.Width, Bounds.Height / src.PixelSize.Height));
		if (scale < 1)
			scale = Math.Min(Bounds.Width / src.PixelSize.Width, Bounds.Height / src.PixelSize.Height);
		double w = src.PixelSize.Width * scale, h = src.PixelSize.Height * scale;
		var dst = new Rect(Math.Round((Bounds.Width - w) / 2), Math.Round((Bounds.Height - h) / 2), w, h);
		ctx.FillRectangle(PixelCanvas.Checker(), dst);
		ctx.DrawImage(src, new Rect(src.Size), dst);
	}
}
