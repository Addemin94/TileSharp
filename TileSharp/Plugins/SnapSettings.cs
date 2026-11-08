using TileSharp.Controls;

namespace TileSharp.Plugins;

/// <summary>
/// Where objects land when placed and dragged: on whole pixels, or on a fraction of a cell. Ctrl does the other one
/// (half cells while snapping is off, whole pixels while it's on). Remembered between runs.
/// </summary>
public static class SnapSettings
{
	public static readonly string[] Choices = ["Pixels", "¼ cell", "½ cell", "Cell"];
	static readonly int[] Divisions = [0, 4, 2, 1];

	/// <summary>Cell fractions to snap to (0: none, 4: quarters, 2: halves, 1: cells).</summary>
	public static int Division
	{
		get => _division ??= (int)(PanelSizes.Get("snap.division") ?? 0);
		set
		{
			_division = value;
			PanelSizes.Remember("snap.division", value);
		}
	}
	static int? _division;

	public static string Choice
	{
		get => Choices[Math.Max(0, Array.IndexOf(Divisions, Division))];
		set => Division = Divisions[Math.Max(0, Array.IndexOf(Choices, value))];
	}
}
