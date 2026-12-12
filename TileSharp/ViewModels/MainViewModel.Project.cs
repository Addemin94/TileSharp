using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>
/// Project window file actions: open, rename, duplicate, copy / cut / paste, delete.
/// Renaming or moving an image updates everything that points at it (maps, tilesets, terrains).
/// </summary>
public partial class MainViewModel
{
	/// <summary>Set by the view: the system clipboard (for Copy Path) and the OS launcher (Show in File Manager).</summary>
	public Func<IClipboard?>? Clipboard { get; set; }
	public Func<ILauncher?>? Launcher { get; set; }

	[ObservableProperty] private ProjectItem? _selectedProjectItem;
	ProjectItem? _clipboardItem;
	bool _clipboardCut;

	public bool CanPaste => _clipboardItem != null;

	/// <summary>Every row of the Project window.</summary>
	public IEnumerable<ProjectItem> ProjectItems =>
		Maps.Cast<ProjectItem>().Concat(WorldEntries).Concat(TerrainSetEntries).Concat(SurfaceEntries).Concat(TilesetEntries).Concat(LibraryEntries.SelectMany(l => l.Sprites));

	public void SelectProjectItem(ProjectItem? item)
	{
		foreach (var i in ProjectItems)
			i.IsSelected = i == item;
		SelectedProjectItem = item;
	}

	// ---------------------------------------------------------------- new project

	[RelayCommand]
	void NewProject() => ShowDialog(new NewProjectDialogViewModel(this));

	/// <summary>Writes a template into a fresh folder and opens it.</summary>
	public async Task CreateProjectAsync(Services.Workspace ws, string name, string template)
	{
		IsBusy = true;
		try
		{
			var (_, files) = Core.Templates.ProjectTemplates.Create(name, template);
			foreach (var f in files)
				await ws.WriteAsync(f.Path, f.Data);
		}
		catch (Exception ex)
		{
			Status = $"Could not create the project: {ex.Message}";
			return;
		}
		finally
		{
			IsBusy = false;
		}
		await OpenWorkspaceAsync(ws);
		Status = template switch
		{
			Core.Templates.ProjectTemplate.Starter => $"Created {name} from the starter template: a sample village, tiles, props and animations to play with",
			Core.Templates.ProjectTemplate.Showcase => $"Created {name} from the showcase: three maps in a world, using every feature. The Project window lists them all.",
			_ => $"Created {name}. Start with New Map (Ctrl+N).",
		};
	}

	[RelayCommand]
	async Task OpenItem(ProjectItem? item)
	{
		if (item == null)
			return;
		SelectProjectItem(item);
		if (item is TerrainSetEntry set)
			await OpenTerrainSetAsync(set.Set);
		else if (item is WorldEntry world)
			await OpenWorldAsync(world.Path);
		else if (item is SurfaceEntry surface)
			await OpenSurfaceAsync(surface.Surface);
		else if (item.Kind == ProjectItemKind.Map)
			await OpenMapAsync(item.Path);
		else
			await OpenImageAsync(item.Path);
	}

	// ---------------------------------------------------------------- clipboard

	[RelayCommand]
	void CopyItem(ProjectItem? item) => PutOnClipboard(item, cut: false);

	[RelayCommand]
	void CutItem(ProjectItem? item) => PutOnClipboard(item, cut: true);

	void PutOnClipboard(ProjectItem? item, bool cut)
	{
		if (item == null || (cut && !item.CanCut))
			return;
		SelectProjectItem(item);
		_clipboardItem = item;
		_clipboardCut = cut;
		OnPropertyChanged(nameof(CanPaste));
		Status = $"{(cut ? "Cut" : "Copied")} {item.Path}. Paste it onto a section or an item.";
	}

	/// <summary>Pastes the clipboard item next to <paramref name="target"/> (an item, a sprite library or a section name).</summary>
	[RelayCommand]
	async Task PasteItem(object? target)
	{
		if (_clipboardItem is not { } clip || Session == null)
			return;
		try
		{
			switch (clip)
			{
				case SpriteEntry sprite:
					var folder = target switch
					{
						LibraryEntry l => l.Library.Folder,
						SpriteEntry s => s.Library.Library.Folder,
						_ => sprite.Library.Library.Folder,
					};
					if (_clipboardCut)
					{
						var to = await Session.Workspace.UniquePathAsync(folder, sprite.Name, ".png");
						if (FolderOf(sprite.Path) != folder.Trim('/'))
							await MoveImageAsync(sprite.Path, to);
						_clipboardItem = null;
						OnPropertyChanged(nameof(CanPaste));
					}
					else
						await DuplicateImageAsync(sprite.Path, folder);
					break;
				case MapEntry map:
					await DuplicateMapAsync(map.Path);
					break;
				case TerrainSetEntry set:
					await DuplicateTerrainSetAsync(set.Set);
					break;
				case SurfaceEntry surface:
					await DuplicateSurfaceAsync(surface.Surface);
					break;
				case TilesetEntry tileset:
					await DuplicateTilesetAsync(tileset.Tileset);
					break;
			}
		}
		catch (Exception ex)
		{
			Status = $"Paste failed: {ex.Message}";
		}
	}

	[RelayCommand]
	async Task DuplicateItem(ProjectItem? item)
	{
		if (item == null || Session == null)
			return;
		try
		{
			switch (item)
			{
				case MapEntry map:
					await DuplicateMapAsync(map.Path);
					break;
				case TilesetEntry t:
					await DuplicateTilesetAsync(t.Tileset);
					break;
				case TerrainSetEntry set:
					await DuplicateTerrainSetAsync(set.Set);
					break;
				case SurfaceEntry surface:
					await DuplicateSurfaceAsync(surface.Surface);
					break;
				case SpriteEntry s:
					await DuplicateImageAsync(s.Path, FolderOf(s.Path));
					break;
			}
		}
		catch (Exception ex)
		{
			Status = $"Duplicate failed: {ex.Message}";
		}
	}

	async Task DuplicateImageAsync(string path, string folder)
	{
		var s = Session!;
		var stem = Path.GetFileNameWithoutExtension(path);
		var to = await s.Workspace.UniquePathAsync(folder, FolderOf(path) == folder.Trim('/') ? stem + "_copy" : stem, ".png");
		await s.Workspace.CopyAsync(path, to);
		bool copied = false;
		if (s.Project.SpriteSheet(path) is { } sheet)
		{
			var copy = sheet.Clone();
			copy.Path = to;
			s.Project.SpriteSheets.Add(copy);
			copied = true;
		}
		// the copy blocks the same way
		if (s.Project.SpriteCollisions.TryGetValue(path, out var collision))
		{
			s.Project.SpriteCollisions[to] = collision;
			copied = true;
		}
		if (copied)
		{
			s.MarkChanged();
			await s.SaveAsync();
		}
		s.ForgetSpriteLists();
		await AfterFilesChangedAsync();
		SelectByPath(to);
		Status = $"Created {to}";
	}

	async Task DuplicateMapAsync(string path)
	{
		var s = Session!;
		var doc = MapFile.Read(await s.Workspace.ReadAsync(path) ?? throw new FileNotFoundException(path), s.Project, out _);
		var to = await s.Workspace.UniquePathAsync(FolderOf(path), Path.GetFileNameWithoutExtension(path) + "_copy", MapFile.Extension);
		doc.Id = Path.GetFileNameWithoutExtension(to);
		doc.Name += " (copy)";
		await s.Workspace.WriteAsync(to, MapFile.Write(doc));
		await RefreshMapsAsync();
		SelectByPath(to);
		Status = $"Created {to}";
	}

	async Task DuplicateTilesetAsync(Tileset t)
	{
		var s = Session!;
		var to = await s.Workspace.UniquePathAsync(FolderOf(t.Image), Path.GetFileNameWithoutExtension(t.Image) + "_copy", ".png");
		await s.Workspace.CopyAsync(t.Image, to);
		var copy = new Tileset
		{
			Id = Project.MakeId(t.Id + "_copy", s.Project.Tilesets.Select(x => x.Id)),
			Name = t.Name + " copy",
			Image = to,
			TileWidth = t.TileWidth,
			TileHeight = t.TileHeight,
			Margin = t.Margin,
			Spacing = t.Spacing,
		};
		s.Project.Tilesets.Add(copy);
		s.MarkChanged();
		await SaveProjectAsync();
		SelectByPath(to);
		Status = $"Created tileset {copy.Name}";
	}

	// ---------------------------------------------------------------- rename

	[RelayCommand]
	void RenameItem(ProjectItem? item)
	{
		if (item == null || Session is not { } s)
			return;
		SelectProjectItem(item);
		if (item is SurfaceEntry surfaceEntry)
		{
			ShowDialog(new InputDialogViewModel(this, "Rename surface", "Name", surfaceEntry.Surface.Name,
				"Renames the surface and its file. Terrains keep using it.",
				async name =>
				{
					name = name.Trim();
					if (name.Length == 0)
						return "Enter a name.";
					try
					{
						await RenameSurfaceAsync(surfaceEntry.Surface, name);
					}
					catch (Exception ex)
					{
						return ex.Message;
					}
					await RefreshSurfaceListAsync();
					return null;
				}));
			return;
		}
		if (item is TerrainSetEntry setEntry)
		{
			ShowDialog(new InputDialogViewModel(this, "Rename terrain set", "Name", setEntry.Set.Name,
				"Renames the terrain set and its file. Maps keep using it.",
				async name =>
				{
					name = name.Trim();
					if (name.Length == 0)
						return "Enter a name.";
					try
					{
						await RenameTerrainSetAsync(setEntry.Set, name);
					}
					catch (Exception ex)
					{
						return ex.Message;
					}
					await RefreshTerrainSetListAsync();
					SelectByPath(setEntry.Set.Path ?? setEntry.Path);
					return null;
				}));
			return;
		}
		var current = item is TilesetEntry te ? te.Tileset.Name : item.Name;
		ShowDialog(new InputDialogViewModel(this, $"Rename {item.Kind.ToString().ToLowerInvariant()}",
			item is TilesetEntry ? "Name" : "File name", current,
			item is TilesetEntry ? "Renames the tileset and its image file." : $"in {FolderOf(item.Path)}/",
			async name =>
			{
				name = name.Trim();
				if (name.Length == 0 || name.IndexOfAny(['/', '\\']) >= 0)
					return "Use a name without slashes.";
				if (name == current)
					return null;
				var ext = item.Kind == ProjectItemKind.Map ? MapFile.Extension : ".png";
				var file = item is TilesetEntry ? Project.MakeId(name, []) : name;
				var to = (FolderOf(item.Path).Length > 0 ? FolderOf(item.Path) + "/" : "") + file + ext;
				if (to != item.Path && await s.Workspace.ExistsAsync(to))
					return $"{to} already exists.";
				try
				{
					switch (item)
					{
						case MapEntry:
							await RenameMapAsync(item.Path, to);
							break;
						case TilesetEntry t:
							t.Tileset.Name = name;
							s.MarkChanged();
							if (to != item.Path)
								await MoveImageAsync(item.Path, to);
							else
								await SaveProjectAsync();
							break;
						default:
							await MoveImageAsync(item.Path, to);
							break;
					}
				}
				catch (Exception ex)
				{
					return ex.Message;
				}
				SelectByPath(to);
				return null;
			}));
	}

	async Task RenameMapAsync(string from, string to)
	{
		var s = Session!;
		var id = Path.GetFileNameWithoutExtension(to);
		if (MapTabs.FirstOrDefault(t => t.Path == from) is { } tab)
		{
			await s.Workspace.MoveAsync(from, to);
			tab.Editor.Path = to;
			tab.Set("Change map id", () => tab.Map.Id, v => tab.Map.Id = v, id, affectsRendering: false);
			tab.RefreshInspectors();
			OnTabChanged(tab);
		}
		else
		{
			var doc = MapFile.Read(await s.Workspace.ReadAsync(from) ?? throw new FileNotFoundException(from), s.Project, out _);
			doc.Id = id;
			await s.Workspace.WriteAsync(to, MapFile.Write(doc));
			await s.Workspace.DeleteAsync(from);
		}
		await RefreshMapsAsync();
		Status = $"Renamed {from} to {to}";
	}

	/// <summary>
	/// Moves an image and re-points everything at it: tilesets and terrain textures in the project,
	/// sprite objects and image layers in every map (open maps get an undoable change, closed ones are rewritten).
	/// </summary>
	async Task MoveImageAsync(string from, string to)
	{
		var s = Session!;
		await s.Workspace.MoveAsync(from, to);

		bool projectChanged = false;
		foreach (var t in s.Project.Tilesets.Where(t => t.Image == from))
		{
			t.Image = to;
			projectChanged = true;
		}
		foreach (var set in s.Project.TerrainSets)
		{
			bool setChanged = false;
			foreach (var def in set.Terrains.Where(d => d.Texture == from))
			{
				def.Texture = to;
				setChanged = true;
			}
			// static tiles cut from it
			foreach (var tiles in set.Tiles.Values)
				for (int i = 0; i < tiles.Count; i++)
					if (tiles[i].Image == from)
					{
						tiles[i] = tiles[i] with { Image = to };
						setChanged = true;
					}
			if (setChanged)
			{
				s.MarkSetChanged(set);
				projectChanged = true;
			}
		}
		foreach (var sheet in s.Project.SpriteSheets.Where(x => x.Path == from))
		{
			sheet.Path = to;
			projectChanged = true;
		}
		if (s.Project.SpriteCollisions.Remove(from, out var moved))
		{
			s.Project.SpriteCollisions[to] = moved;
			projectChanged = true;
		}
		if (projectChanged)
		{
			s.MarkChanged();
			await s.SaveAsync();
		}
		await Services.ReferenceStore.MoveAsync(s.Workspace, from, to);

		if (Documents.OfType<ImageTabViewModel>().FirstOrDefault(t => t.Path == from) is { } imageTab)
			imageTab.Rename(to);

		int maps = 0;
		foreach (var (path, doc, tab) in await AllMapsAsync())
		{
			var sprites = doc.AllObjects.Where(o => o.Sprite == from).ToList();
			var images = doc.LayersOf<ImageLayer>().Where(l => l.Image == from).ToList();
			if (sprites.Count + images.Count == 0)
				continue;
			maps++;
			void Point(string p)
			{
				foreach (var o in sprites)
					o.Sprite = p;
				foreach (var l in images)
					l.Image = p;
			}
			if (tab != null)
				tab.Execute(new ActionCommand($"Rename {Path.GetFileName(from)}", () => Point(to), () => Point(from)));
			else
			{
				Point(to);
				await s.Workspace.WriteAsync(path, MapFile.Write(doc));
			}
		}

		s.Assets.Reload(from);
		s.Assets.Reload(to);
		s.ForgetSpriteLists();
		await AfterFilesChangedAsync();
		Status = maps > 0 ? $"Moved {from} to {to} and updated {maps} map{(maps == 1 ? "" : "s")}" : $"Moved {from} to {to}";
	}

	// ---------------------------------------------------------------- delete

	[RelayCommand]
	async Task DeleteItem(ProjectItem? item)
	{
		if (item == null || Session is not { } s)
			return;
		SelectProjectItem(item);
		try
		{
			switch (item)
			{
				case MapEntry map:
				{
					if (await Ask("Delete map", $"Delete {map.Path}? This can't be undone.", "Delete", null) != 0)
						return;
					if (MapTabs.FirstOrDefault(t => t.Path == map.Path) is { } tab)
						CloseWithoutSaving(tab);
					await s.Workspace.DeleteAsync(map.Path);
					await RefreshMapsAsync();
					Status = $"Deleted {map.Path}";
					break;
				}
				case SpriteEntry sprite:
				{
					var (objects, maps) = await SpriteUsageAsync(sprite.Path);
					var usage = objects > 0 ? $" {objects} object{(objects == 1 ? "" : "s")} in {maps} map{(maps == 1 ? "" : "s")} use it; they will show nothing." : "";
					if (await Ask("Delete sprite", $"Delete {sprite.Path}?{usage} This can't be undone.", "Delete", null) != 0)
						return;
					await DeleteImageFileAsync(sprite.Path);
					Status = $"Deleted {sprite.Path}";
					break;
				}
				case TerrainSetEntry set:
					await DeleteTerrainSetAsync(set.Set);
					break;
				case SurfaceEntry surface:
					await DeleteSurfaceAsync(surface.Surface);
					break;
				case TilesetEntry t:
				{
					var answer = await Ask("Delete tileset", $"Remove {t.Tileset.Name} from the project? Tile layers that use it will show nothing there.",
						"Remove and delete the image", "Remove, keep the image");
					if (answer < 0)
						return;
					s.Project.Tilesets.Remove(t.Tileset);
					s.MarkChanged();
					if (answer == 0)
						await DeleteImageFileAsync(t.Path);
					await SaveProjectAsync();
					Status = $"Removed tileset {t.Tileset.Name}";
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Status = $"Delete failed: {ex.Message}";
		}
	}

	async Task DeleteImageFileAsync(string path)
	{
		var s = Session!;
		if (Documents.OfType<ImageTabViewModel>().FirstOrDefault(t => t.Path == path) is { } tab)
			CloseWithoutSaving(tab);
		await s.Workspace.DeleteAsync(path);
		if (s.Project.SpriteSheets.RemoveAll(x => x.Path == path) > 0 | s.Project.SpriteCollisions.Remove(path))
		{
			s.MarkChanged();
			await s.SaveAsync();
		}
		s.Assets.Reload(path);
		s.ForgetSpriteLists();
		await AfterFilesChangedAsync();
	}

	void CloseWithoutSaving(DocumentViewModel tab)
	{
		int index = Documents.IndexOf(tab);
		tab.Close();
		Documents.Remove(tab);
		if (ActiveDocument == tab)
			ActiveDocument = Documents.Count > 0 ? Documents[Math.Clamp(index, 0, Documents.Count - 1)] : null;
	}

	async Task<(int objects, int maps)> SpriteUsageAsync(string path)
	{
		int objects = 0, maps = 0;
		foreach (var (_, doc, _) in await AllMapsAsync())
		{
			int n = doc.AllObjects.Count(o => o.Sprite == path);
			objects += n;
			if (n > 0)
				maps++;
		}
		return (objects, maps);
	}

	// ---------------------------------------------------------------- misc

	[RelayCommand]
	async Task CopyItemPath(ProjectItem? item)
	{
		if (item != null && Clipboard?.Invoke() is { } cb)
		{
			await cb.SetTextAsync(item.Path);
			Status = $"Copied path {item.Path}";
		}
	}

	[RelayCommand]
	async Task RevealItem(ProjectItem? item)
	{
		if (item != null && Session?.Workspace.LocalFolderOf(item.Path) is { } dir && Launcher?.Invoke() is { } launcher)
			await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
	}

	/// <summary>Every map: open ones as they are in memory, the others read from disk.</summary>
	async Task<List<(string path, MapDocument doc, MapTabViewModel? tab)>> AllMapsAsync()
	{
		var s = Session!;
		var list = new List<(string, MapDocument, MapTabViewModel?)>();
		foreach (var m in Maps)
		{
			if (MapTabs.FirstOrDefault(t => t.Path == m.Path) is { } tab)
				list.Add((m.Path, tab.Map, tab));
			else if (await s.Workspace.ReadAsync(m.Path) is { } bytes)
				list.Add((m.Path, MapFile.Read(bytes, s.Project, out _), null));
		}
		return list;
	}

	async Task AfterFilesChangedAsync()
	{
		await RefreshImageTreeAsync();
		Palette.Rebuild();
		Redraw?.Invoke();
	}

	void SelectByPath(string path)
	{
		if (ProjectItems.FirstOrDefault(i => i.Path == path) is { } item)
			SelectProjectItem(item);
	}

	static string FolderOf(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
}

/// <summary>Asks for one line of text; the callback returns an error to show, or null when done.</summary>
public sealed partial class InputDialogViewModel(MainViewModel main, string title, string label, string text, string hint, Func<string, Task<string?>> apply)
	: DialogViewModel(main)
{
	public override string Title => title;
	public string Label => label;
	public string Hint => hint;
	[ObservableProperty] private string _text = text;
	[ObservableProperty] private string? _error;

	[RelayCommand]
	async Task Ok()
	{
		Error = await apply(Text);
		if (Error == null)
			Close();
	}

	/// <summary>Raised when the dialog is closed without OK.</summary>
	public event Action? Cancelled;

	[RelayCommand]
	void Cancel()
	{
		Close();
		Cancelled?.Invoke();
	}
}
