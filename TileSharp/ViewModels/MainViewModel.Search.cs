using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Search Everywhere: one box for every command, tool, map, layer and project file.</summary>
public sealed partial class MainViewModel
{
	[RelayCommand]
	void SearchEverywhere()
	{
		if (Dialogs.OfType<SearchViewModel>().Any())
			return;
		ShowDialog(new SearchViewModel(this, SearchEntries()));
	}

	List<SearchEntry> SearchEntries()
	{
		var list = new List<SearchEntry>();
		void Command(string name, string? keys, string icon, Action run) => list.Add(new SearchEntry(name, "Command", keys, icon, run));
		void Run(System.Windows.Input.ICommand c, object? p = null)
		{
			if (c.CanExecute(p))
				c.Execute(p);
		}

		Command("New Map…", "Ctrl+N", "I.Map", () => Run(NewMapCommand));
		Command("New Project…", "Ctrl+Shift+N", "I.Folder", () => Run(NewProjectCommand));
		Command("Open Folder…", "Ctrl+O", "I.Folder", () => Run(OpenFolderCommand));
		Command("Save", "Ctrl+S", "I.Save", () => Run(SaveCommand));
		Command("Save All", "Ctrl+Shift+S", "I.Save", () => Run(SaveAllCommand));
		Command("Export Map", "Ctrl+E", "I.Export", () => Run(ExportCommand));
		Command("Export All Maps", null, "I.Export", () => Run(ExportAllCommand));
		Command("Project Settings", "Ctrl+Alt+S", "I.Settings", () => Run(ShowSettingsCommand, null));
		Command("Classes & Enums", null, "I.Settings", () => Run(ShowSettingsCommand, "Classes & enums"));
		Command("Export Profiles", null, "I.Settings", () => Run(ShowSettingsCommand, "Export profiles"));
		Command("Undo", "Ctrl+Z", "I.Undo", () => Run(UndoCommand));
		Command("Redo", "Ctrl+Shift+Z", "I.Redo", () => Run(RedoCommand));
		Command("Show Grid", "Ctrl+G", "I.Grid", () => Run(ToggleGridCommand));
		Command("Seamless View", "W", "I.Seamless", () => Run(ToggleSeamlessCommand));
		Command("Fit Map", "Home", "I.Fit", () => Run(FitCommand));
		Command("Highlight Current Layer", "Ctrl+H", "I.Highlight", () => Run(ToggleHighlightLayerCommand));
		Command("Minimap", "Ctrl+M", "I.Minimap", () => Run(ToggleMinimapCommand));
		Command("Preview Parallax", null, "I.Parallax", () => Run(TogglePreviewParallaxCommand));
		Command("Collision Mode", "Alt+C", "I.Collision", () => ShowCollision = !ShowCollision);
		Command("Play / Pause Animations", "Shift+P", "I.Play", () => Run(ToggleAnimationsCommand));
		Command("Automapping…", null, "I.Wand", () => Run(OpenAutomapCommand));
		Command("Run Automapping", "Ctrl+Shift+A", "I.Wand", () => Run(RunAutomapCommand));
		Command("New World…", null, "I.World", () => Run(NewWorldCommand));
		Command("Put Layer in a New Group", null, "I.Folder", () => Run(GroupLayerCommand));
		Command("Ungroup", null, "I.Folder", () => Run(UngroupCommand));
		Command("Duplicate Layer", null, "I.Duplicate", () => Run(DuplicateLayerCommand));
		Command("Delete Layer", null, "I.Trash", () => Run(DeleteLayerCommand));
		foreach (var t in LayerTypeItems)
			Command($"Add {t.Name.TrimEnd('…')}", null, "I.Plus", () => Run(AddLayerCommand, t.Id));

		// tools: picking one also picks its mode
		foreach (var tool in Plugins.EditorRegistry.Tools)
			list.Add(new SearchEntry(tool.DisplayName, $"Tool · {tool.Group}", tool.Shortcut?.ToString(), tool.Icon.StartsWith("I.") ? tool.Icon : "I.Select",
				() => SetToolCommand.Execute(tool.Id)));

		// maps, worlds, terrain sets, images...
		foreach (var item in ProjectItems)
			list.Add(new SearchEntry(item.Name, item.Kind switch
			{
				ProjectItemKind.Map => "Map",
				ProjectItemKind.World => "World",
				ProjectItemKind.TerrainSet => "Terrain set",
				ProjectItemKind.Surface => "Surface",
				ProjectItemKind.Tileset => "Tileset",
				_ => "Image",
			}, null, item.Kind switch
			{
				ProjectItemKind.Map => "I.Map",
				ProjectItemKind.World => "I.World",
				ProjectItemKind.TerrainSet => "I.Terrain",
				_ => "I.Image",
			}, () => OpenItemCommand.Execute(item)));

		// the current map's layers
		if (CurrentMap is { } map)
			foreach (var layer in map.Map.Layers)
				list.Add(new SearchEntry(layer.Name, $"Layer of {map.Map.Name}", null, "I.Layers", () =>
				{
					ActiveDocument = map;
					map.SelectLayer(layer);
				}));
		return list;
	}
}
