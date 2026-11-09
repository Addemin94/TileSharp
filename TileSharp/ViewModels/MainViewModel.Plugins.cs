using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Plugins;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>An entry of the Add Layer menu.</summary>
public sealed record LayerTypeItem(string Id, string Name, Geometry? Icon, MainViewModel Main);

/// <summary>The plugin side of the shell: menus, tool windows and layer types contributed by plugins.</summary>
public partial class MainViewModel
{
	public ObservableCollection<CommandItemViewModel> CommandItems { get; } = new();
	public ObservableCollection<ToolWindowViewModel> ToolWindowItems { get; } = new();
	public ObservableCollection<LayerTypeItem> LayerTypeItems { get; } = new();
	public bool HasCommands => CommandItems.Count > 0;
	public bool HasImporters => Registry.Importers.Count > 0;

	ToolWindowViewModel? _activeToolWindow;

	/// <summary>A plugin tool window shown in place of Properties on the right.</summary>
	public ToolWindowViewModel? ActiveToolWindow
	{
		get => _activeToolWindow;
		set
		{
			if (!SetProperty(ref _activeToolWindow, value))
				return;
			if (value != null)
				ShowProperties = false;
			foreach (var w in ToolWindowItems)
				w.Refresh();
			OnPropertyChanged(nameof(ShowToolWindow));
		}
	}

	public bool ShowToolWindow => ActiveToolWindow != null;

	partial void OnShowPropertiesChanged(bool value)
	{
		if (value)
			ActiveToolWindow = null;
		OnPropertyChanged(nameof(ShowPropertiesPanel));
	}

	/// <summary>Rebuilds everything plugins contribute (they may load after the window is up).</summary>
	void RebuildExtensions()
	{
		RebuildToolItems();
		CommandItems.Clear();
		foreach (var c in EditorRegistry.Commands)
			CommandItems.Add(new CommandItemViewModel(this, c));
		var open = ActiveToolWindow?.Window.Id;
		ToolWindowItems.Clear();
		foreach (var w in EditorRegistry.ToolWindows)
			ToolWindowItems.Add(new ToolWindowViewModel(this, w));
		_activeToolWindow = ToolWindowItems.FirstOrDefault(w => w.Window.Id == open);
		LayerTypeItems.Clear();
		foreach (var t in Registry.LayerTypes.Where(t => t.CanCreate))
			LayerTypeItems.Add(new LayerTypeItem(t.Id, t.DisplayName, Plugins.Icons.Resolve(t.Icon), this));
		foreach (var n in new[] { nameof(HasCommands), nameof(HasImporters), nameof(ShowToolWindow) })
			OnPropertyChanged(n);
		RefreshToolUi();
		Palette.Rebuild();
	}

	/// <summary>Opens a plugin tool window by id.</summary>
	public void OpenPluginWindow(string id)
	{
		if (ToolWindowItems.FirstOrDefault(w => w.Window.Id == id) is { } w)
			ActiveToolWindow = w;
	}

	// ---------------------------------------------------------------- prompts for plugins

	/// <summary>Asks for a line of text; null when cancelled.</summary>
	public Task<string?> AskText(string title, string label, string initial = "")
	{
		var tcs = new TaskCompletionSource<string?>();
		var dialog = new InputDialogViewModel(this, title, label, initial, "", text =>
		{
			tcs.TrySetResult(text);
			return Task.FromResult<string?>(null);
		});
		dialog.Cancelled += () => tcs.TrySetResult(null);
		ShowDialog(dialog);
		return tcs.Task;
	}

	/// <summary>Picks a project image; null when cancelled.</summary>
	public Task<string?> PickAssetAsync(string title)
	{
		var tcs = new TaskCompletionSource<string?>();
		if (Session == null)
			return Task.FromResult<string?>(null);
		var picker = new AssetPickerViewModel(this, title, null, path => tcs.TrySetResult(path));
		picker.Cancelled += () => tcs.TrySetResult(null);
		ShowDialog(picker);
		return tcs.Task;
	}

	// ---------------------------------------------------------------- project plugins

	/// <summary>Loads a project's plugins/ folder, asking first unless the project is trusted.</summary>
	async Task LoadProjectPluginsAsync(Workspace ws)
	{
		if (!PluginManager.CanLoadPlugins || ws.LocalPath is not { } root)
			return;
		var folder = Path.Combine(root, "plugins");
		if (!PluginManager.HasPlugins(folder))
			return;
		var settings = AppSettings.Load();
		if (!settings.TrustedProjects.Contains(root))
		{
			var answer = await Ask("Project plugins",
				$"{ws.Name} comes with plugins in its plugins folder. Plugins run code on your computer: only load them if you trust where this project came from.",
				"Trust and load", "Not now");
			if (answer != 0)
			{
				Status = "Project plugins not loaded.";
				return;
			}
			settings.TrustedProjects.Add(root);
			settings.Save();
		}
		var loaded = PluginManager.LoadFolder(folder, PluginSource.Project);
		var failed = loaded.Where(p => p.Error != null).ToList();
		Status = failed.Count > 0
			? $"Plugin {failed[0].Name} failed: {failed[0].Error}"
			: $"Loaded {loaded.Count(p => p.Loaded)} project plugin{(loaded.Count == 1 ? "" : "s")}";
	}

	// ---------------------------------------------------------------- import

	[RelayCommand]
	async Task ImportMap()
	{
		if (Session is not { } s || StorageProvider?.Invoke() is not { } sp)
			return;
		var importers = Registry.Importers;
		if (importers.Count == 0)
		{
			Status = "No importers installed. Plugins can add them.";
			return;
		}
		var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Import a map",
			AllowMultiple = false,
			FileTypeFilter = importers.Select(i => new FilePickerFileType(i.DisplayName) { Patterns = i.Extensions.Select(e => "*." + e).ToList() }).ToList(),
		});
		if (files.Count == 0)
			return;
		await using var stream = await files[0].OpenReadAsync();
		using var ms = new MemoryStream();
		await stream.CopyToAsync(ms);
		await ImportMapAsync(files[0].Name, ms.ToArray(), NeighbourReader(files[0]));
	}

	/// <summary>Reads files next to a picked one (tilesets and images a Tiled map refers to); desktop only.</summary>
	static Func<string, byte[]?>? NeighbourReader(IStorageFile file)
	{
		if (file.TryGetLocalPath() is not { } local || Path.GetDirectoryName(local) is not { } dir)
			return null;
		return rel =>
		{
			var path = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)));
			return File.Exists(path) ? File.ReadAllBytes(path) : null;
		};
	}

	/// <summary>A Tiled tileset (.tsx or .tsj) into the project, with its image, tile classes, animations and collision.</summary>
	[RelayCommand]
	async Task ImportTileset()
	{
		if (Session is not { } s || StorageProvider?.Invoke() is not { } sp)
			return;
		var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Import a Tiled tileset",
			AllowMultiple = false,
			FileTypeFilter = [new FilePickerFileType("Tiled tileset") { Patterns = ["*.tsx", "*.tsj", "*.json"] }],
		});
		if (files.Count == 0)
			return;
		await using var stream = await files[0].OpenReadAsync();
		using var ms = new MemoryStream();
		await stream.CopyToAsync(ms);
		await ImportTilesetAsync(files[0].Name, ms.ToArray(), NeighbourReader(files[0]));
	}

	public async Task<Tileset?> ImportTilesetAsync(string fileName, byte[] data, Func<string, byte[]?>? readFile)
	{
		if (Session is not { } s)
			return null;
		try
		{
			var ctx = new ImportContext { Project = s.Project, MapsFolder = s.Project.MapsFolder, ReadFile = readFile };
			var set = Core.Export.TiledImport.ImportTileset(data, fileName, ctx);
			foreach (var f in ctx.Files)
				await s.Workspace.WriteAsync(f.Path, f.Data);
			s.MarkChanged();
			await SaveProjectAsync();
			await s.Assets.EnsureAsync([set.Image]);
			Palette.Rebuild();
			await RefreshImageTreeAsync();
			Status = $"Imported the tileset {set.Name}{Warned(ctx)}";
			return set;
		}
		catch (Exception ex)
		{
			Status = $"Import failed: {ex.Message}";
			return null;
		}
	}

	static string Warned(ImportContext ctx) => ctx.Warnings.Count > 0 ? $" ({string.Join("; ", ctx.Warnings.Distinct())})" : "";

	/// <summary>Imports a file with the importer for its extension, writes the map (and any extra files) and opens it.</summary>
	public async Task<string?> ImportMapAsync(string fileName, byte[] data, Func<string, byte[]?>? readFile = null)
	{
		if (Session is not { } s)
			return null;
		var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
		if (Registry.Importers.FirstOrDefault(i => i.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) is not { } importer)
		{
			Status = $"No importer for .{ext} files.";
			return null;
		}
		try
		{
			var ctx = new ImportContext { Project = s.Project, MapsFolder = s.Project.MapsFolder, ReadFile = readFile };
			var map = importer.Import(data, fileName, ctx);
			var path = s.NewMapPath(Path.GetFileNameWithoutExtension(fileName));
			map.Id = Path.GetFileNameWithoutExtension(path);
			foreach (var f in ctx.Files)
				await s.Workspace.WriteAsync(f.Path, f.Data);
			await s.Workspace.WriteAsync(path, MapFile.Write(map));
			s.MarkChanged();
			await SaveProjectAsync();
			await RefreshMapsAsync();
			await OpenMapAsync(path);
			Status = $"Imported {fileName} with {importer.DisplayName}{Warned(ctx)}";
			return path;
		}
		catch (Exception ex)
		{
			Status = $"Import failed: {ex.Message}";
			return null;
		}
	}

	[RelayCommand]
	void OpenPluginsFolder()
	{
		if (PluginManager.UserPluginFolder is { } folder && Launcher?.Invoke() is { } launcher)
		{
			Directory.CreateDirectory(folder);
			_ = launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
		}
	}
}
