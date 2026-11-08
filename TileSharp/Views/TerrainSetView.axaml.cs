using Avalonia.Controls;
using Avalonia.Input;
using TileSharp.ViewModels;

namespace TileSharp.Views;

/// <summary>The terrain set editor: terrains, the overview of their corner patterns and the tiles to pick from.</summary>
public partial class TerrainSetView : UserControl
{
	public TerrainSetView()
	{
		InitializeComponent();
		// a click or drag in the tile browser assigns tiles; Ctrl adds them as variants
		SourceView.Picked += (rect, keys) => (DataContext as TerrainSetTabViewModel)?.PickTiles(rect, keys.HasFlag(KeyModifiers.Control));
	}
}
