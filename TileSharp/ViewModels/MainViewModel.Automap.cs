using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;

namespace TileSharp.ViewModels;

/// <summary>Automapping: the rules tab, and running them on the current map.</summary>
public sealed partial class MainViewModel
{
	public AutomapTabViewModel? ActiveAutomap => ActiveDocument as AutomapTabViewModel;
	public bool HasAutomap => ActiveAutomap != null;

	/// <summary>Opens the automapping rules (one tab for the project).</summary>
	[RelayCommand]
	void OpenAutomap()
	{
		if (Session is not { } s)
			return;
		if (Documents.OfType<AutomapTabViewModel>().FirstOrDefault() is { } open)
		{
			ActiveDocument = open;
			return;
		}
		var tab = new AutomapTabViewModel(this, s);
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = "Automapping: rules like \"where a wall has nothing below it, put a shadow there\". Pick tiles in the palette and press Use; Run applies them to the current map (Ctrl+Shift+A).";
	}

	/// <summary>Runs the project's rules on the current map: one undo step.</summary>
	[RelayCommand]
	public void RunAutomap()
	{
		if (CurrentMap is not { } tab || Session is not { } s)
			return;
		if (!s.Project.AutoRules.Any(r => r.Enabled))
		{
			Status = "No automapping rules yet: Map › Automapping… makes some.";
			return;
		}
		var command = Automap.Run(tab.Map, s.Project, s.Project.AutoRules);
		if (command == null)
		{
			Status = "Automapping: nothing to change.";
			return;
		}
		tab.Editor.Record(command);
		tab.Editor.InvalidateAll();
		tab.RebuildLayers();
		Status = $"Automapped {tab.Map.Name}: {command.ChangedCells} cells changed{(command.Created.Count > 0 ? $", new layer {string.Join(", ", command.Created.Select(l => l.Name))}" : "")}. Ctrl+Z undoes it.";
		ActiveAutomap?.Refresh();
	}
}
