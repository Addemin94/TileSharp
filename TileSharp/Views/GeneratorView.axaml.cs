using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TileSharp.Views;

public partial class GeneratorView : UserControl
{
	public GeneratorView()
	{
		InitializeComponent();
		Preview.ViewChanged += () => ZoomText.Text = Preview.ZoomText;
	}

	public Controls.GeneratorPreview PreviewControl => Preview;

	void OnZoomIn(object? sender, RoutedEventArgs e) => Preview.ZoomBy(1.5);
	void OnZoomOut(object? sender, RoutedEventArgs e) => Preview.ZoomBy(1 / 1.5);
	void OnFit(object? sender, RoutedEventArgs e) => Preview.Fit();
	void OnActualSize(object? sender, RoutedEventArgs e) => Preview.SetView(Preview.Center, 1);
}
