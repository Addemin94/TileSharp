using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Worlds: maps laid out together, each world its own file.</summary>
public sealed partial class MainViewModel
{
	public ObservableCollection<WorldEntry> WorldEntries { get; } = new();
	public WorldTabViewModel? ActiveWorld => ActiveDocument as WorldTabViewModel;
	public bool HasWorld => ActiveWorld != null;

	/// <summary>Finds the project's world files for the Project window.</summary>
	public async Task RefreshWorldListAsync()
	{
		WorldEntries.Clear();
		if (Session is not { } s)
			return;
		foreach (var path in (await s.Workspace.FindFilesAsync(WorldFile.Extension)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
		{
			string name = System.IO.Path.GetFileNameWithoutExtension(path);
			try
			{
				if (await s.Workspace.ReadAsync(path) is { } bytes)
					name = WorldFile.Read(bytes).Name;
			}
			catch (Exception)
			{
			}
			WorldEntries.Add(new WorldEntry(this, path, name));
		}
	}

	/// <summary>A new world with the current map in it (Project window › Worlds, or the main menu).</summary>
	[RelayCommand]
	async Task NewWorld()
	{
		if (Session is not { } s)
			return;
		var name = await AskText("New world", "Name", "World");
		if (string.IsNullOrWhiteSpace(name))
			return;
		var world = new World { Name = name.Trim() };
		if (CurrentMap is { } map)
			world.Maps.Add(new WorldMap { Path = map.Path });
		var path = await s.Workspace.UniquePathAsync(WorldFile.Folder, Project.MakeId(world.Name, []), WorldFile.Extension);
		await s.Workspace.WriteAsync(path, WorldFile.Write(world));
		await RefreshWorldListAsync();
		await OpenWorldAsync(path);
	}

	/// <summary>Opens a world (or goes to its tab).</summary>
	public async Task<WorldTabViewModel?> OpenWorldAsync(string path)
	{
		if (Session is not { } s)
			return null;
		if (Documents.OfType<WorldTabViewModel>().FirstOrDefault(t => t.Path == path) is { } open)
		{
			ActiveDocument = open;
			return open;
		}
		World world;
		try
		{
			world = WorldFile.Read(await s.Workspace.ReadAsync(path) ?? throw new FileNotFoundException(path));
		}
		catch (Exception ex)
		{
			Status = $"Couldn't open {path}: {ex.Message}";
			return null;
		}
		var tab = new WorldTabViewModel(this, s, path, world);
		await tab.LoadAsync();
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = $"{world.Name}: drag maps into place (they snap to cells; Alt moves freely), double-click one to open it, add more on the right.";
		return tab;
	}
}
