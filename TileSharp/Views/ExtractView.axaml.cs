using Avalonia.Controls;
using Avalonia.Interactivity;

namespace TileSharp.Views;

public partial class ExtractView : UserControl
{
	public ExtractView() => InitializeComponent();

	public Controls.ExtractCanvas Sheet => Canvas;

	void OnFit(object? sender, RoutedEventArgs e) => Canvas.Fit();
}
