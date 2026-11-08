using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Terrain sets: each in its own file, listed in the Project window and edited in the terrain set editor.</summary>
public partial class MainViewModel
{
	public ObservableCollection<TerrainSetEntry> TerrainSetEntries { get; } = new();
	public TerrainSetTabViewModel? ActiveTerrainSet => ActiveDocument as TerrainSetTabViewModel;
	public bool HasTerrainSet => ActiveTerrainSet != null;

	/// <summary>Rebuilds the Terrain sets group of the Project window.</summary>
	public Task RefreshTerrainSetListAsync()
	{
		TerrainSetEntries.Clear();
		if (Session is { } s)
			foreach (var set in s.Project.TerrainSets.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
				TerrainSetEntries.Add(new TerrainSetEntry(this, set));
		if (ActiveDocument != null && ProjectItems.FirstOrDefault(i => i.Path == ActiveDocument.Path) is { } item)
			SelectProjectItem(item);
		return Task.CompletedTask;
	}

	[RelayCommand]
	async Task OpenTerrainSet(TerrainSet? set)
	{
		if (set != null)
			await OpenTerrainSetAsync(set);
	}

	/// <summary>Opens a terrain set in the terrain set editor (or goes to its tab).</summary>
	public async Task<TerrainSetTabViewModel?> OpenTerrainSetAsync(TerrainSet set)
	{
		if (Session is not { } s)
			return null;
		if (Documents.OfType<TerrainSetTabViewModel>().FirstOrDefault(t => t.Set == set) is { } open)
		{
			ActiveDocument = open;
			return open;
		}
		var tab = new TerrainSetTabViewModel(this, s, set);
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = $"{set.Name}: pick a terrain at the top, then a pattern in the overview. Patterns are automatic until you give them static tiles from the tiles below.";
		await Task.CompletedTask;
		return tab;
	}

	/// <summary>Opens the terrain set of the current map's terrain layer, at the palette's terrain.</summary>
	[RelayCommand]
	async Task EditTerrainSet()
	{
		if (CurrentMap?.ActiveLayer is TerrainLayer layer && Session?.Project.TerrainSet(layer.TerrainSetId) is { } set)
		{
			var terrain = Palette.SelectedTerrain?.Value ?? 0;
			if (await OpenTerrainSetAsync(set) is { } tab && terrain > 0 && terrain <= tab.Terrains.Count)
				tab.SelectedTerrain = tab.Terrains[terrain - 1];
		}
		else if (Session?.Project.TerrainSets.FirstOrDefault() is { } first)
			await OpenTerrainSetAsync(first);
	}

	/// <summary>The palette's edit button: terrain sets open in their editor, everything else in Project Settings.</summary>
	[RelayCommand]
	async Task PaletteSettings(string? page)
	{
		if (page == "Terrain sets")
			await EditTerrainSet();
		else
			ShowSettings(page);
	}

	[RelayCommand]
	public async Task NewTerrainSetAsync()
	{
		if (Session is not { } s)
			return;
		var set = new TerrainSet
		{
			Id = Project.MakeId("terrain", s.Project.TerrainSets.Select(t => t.Id)),
			Name = UniqueSetName(s.Project, "New terrain set"),
			TileSize = CurrentMap?.Map.TileSize ?? s.Project.Tilesets.FirstOrDefault()?.TileWidth ?? TerrainSet.DefaultTileSize,
		};
		set.Terrains.Add(new TerrainDef { Name = "Grass", Color = new Rgba(76, 128, 64) });
		set.Terrains.Add(new TerrainDef { Name = "Dirt", Color = new Rgba(138, 108, 70), Rim = new Rgba(104, 84, 56) });
		s.AddSet(set);
		await s.SaveSetAsync(set);
		await RefreshTerrainSetListAsync();
		await OpenTerrainSetAsync(set);
		Status = $"Created {set.Path}. Terrain layers can paint with it now.";
	}

	static string UniqueSetName(Project project, string name)
	{
		var result = name;
		for (int i = 2; project.TerrainSets.Any(t => t.Name == result); i++)
			result = $"{name} {i}";
		return result;
	}

	async Task DuplicateTerrainSetAsync(TerrainSet set)
	{
		var s = Session!;
		var copy = set.Clone();
		copy.Id = Project.MakeId(set.Id + "_copy", s.Project.TerrainSets.Select(t => t.Id));
		copy.Name = UniqueSetName(s.Project, set.Name + " copy");
		s.AddSet(copy);
		await s.SaveSetAsync(copy);
		await RefreshTerrainSetListAsync();
		SelectByPath(copy.Path!);
		Status = $"Created {copy.Path}";
	}

	async Task RenameTerrainSetAsync(TerrainSet set, string name)
	{
		if (Documents.OfType<TerrainSetTabViewModel>().FirstOrDefault(t => t.Set == set) is { } tab)
		{
			// undoable, saved with the editor
			tab.SetName = name;
			return;
		}
		var s = Session!;
		bool wasDirty = s.IsSetDirty(set);
		await s.RenameSetAsync(set, name);
		if (!wasDirty)
			await s.SaveSetAsync(set);
		await RefreshTerrainSetListAsync();
	}

	/// <summary>Asks, then removes a terrain set and deletes its file. False when cancelled.</summary>
	public async Task<bool> DeleteTerrainSetAsync(TerrainSet set)
	{
		if (Session is not { } s)
			return false;
		if (await Ask("Delete terrain set", $"Delete {set.Name}{(set.Path != null ? $" ({set.Path})" : "")}? Terrain layers that paint with it will show nothing. This can't be undone.",
			    "Delete", null) != 0)
			return false;
		if (Documents.OfType<TerrainSetTabViewModel>().FirstOrDefault(t => t.Set == set) is { } tab)
			CloseWithoutSaving(tab);
		s.RemoveSet(set);
		await SaveProjectAsync();
		Status = $"Deleted terrain set {set.Name}";
		return true;
	}
}
