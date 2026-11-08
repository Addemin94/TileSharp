using Avalonia.Controls;
using TileSharp.ViewModels;

namespace TileSharp.Views;

/// <summary>A world: its maps laid out on a canvas, and the project's other maps to add.</summary>
public partial class WorldView : UserControl
{
	public WorldView()
	{
		InitializeComponent();
		Canvas.Moved += (item, from, to) => (DataContext as WorldTabViewModel)?.Moved(item, from, to);
		Canvas.Opened += item => _ = (DataContext as WorldTabViewModel)?.Main.OpenMapAsync(item.Path);
	}
}
