using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Plugins;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>The application shell: project, open map tabs, tools, tool windows and dialogs.</summary>
public partial class MainViewModel : ViewModelBase
{
	/// <summary>Set by the view so commands can show the platform folder picker.</summary>
	public Func<IStorageProvider?>? StorageProvider { get; set; }

	[ObservableProperty] private ProjectSession? _session;
	[ObservableProperty] private DocumentViewModel? _activeDocument;
	[ObservableProperty] private string _status = "";
	[ObservableProperty] private string _cursorText = "";
	[ObservableProperty] private string _zoomText = "";
	[ObservableProperty] private int _brushSize = 1;
	[ObservableProperty] private bool _showProject;
	[ObservableProperty] private bool _showLayers = true;
	[ObservableProperty] private bool _showPalette = true;
	[ObservableProperty] private bool _showProperties = true;
	/// <summary>Collision mode: the map shows what blocks, and the palette edits tiles', sprites' and terrains' collision.</summary>
	[ObservableProperty] private bool _showCollision;

	partial void OnShowCollisionChanged(bool value)
	{
		Palette.OnCollisionModeChanged();
		Status = value
			? "Collision: red blocks, green is walkable over what's below. Select tiles or sprites in the palette to set their shape."
			: "";
		Redraw?.Invoke();
	}

	[RelayCommand]
	void ToggleCollision() => ShowCollision = !ShowCollision;

	[ObservableProperty] private ExportProfile? _selectedProfile;
	[ObservableProperty] private bool _isBusy;
	[ObservableProperty] private bool _playAnimations = true;

	readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
	/// <summary>Animation time in milliseconds; stands still while animations are paused.</summary>
	public long AnimationTime => _clock.ElapsedMilliseconds;

	partial void OnPlayAnimationsChanged(bool value)
	{
		if (value)
			_clock.Start();
		else
			_clock.Stop();
		Redraw?.Invoke();
	}

	[RelayCommand]
	void ToggleAnimations() => PlayAnimations = !PlayAnimations;

	/// <summary>Open editor tabs: maps and images.</summary>
	public ObservableCollection<DocumentViewModel> Documents { get; } = new();
	public IEnumerable<MapTabViewModel> MapTabs => Documents.OfType<MapTabViewModel>();
	public MapTabViewModel? ActiveTab => ActiveDocument as MapTabViewModel;
	public ImageTabViewModel? ActiveImage => ActiveDocument as ImageTabViewModel;
	public PixelToolsViewModel Pixel { get; }
	public ObservableCollection<MapEntry> Maps { get; } = new();
	public ObservableCollection<DialogViewModel> Dialogs { get; } = new();
	public ObservableCollection<ExportProfile> Profiles { get; } = new();
	public ObservableCollection<string> RecentProjects { get; } = new();
	public PaletteViewModel Palette { get; }

	/// <summary>The canvas should redraw (tool, selection or display options changed).</summary>
	public event Action? Redraw;
	/// <summary>The canvas should zoom to fit the whole map.</summary>
	public event Action? FitRequested;

	public MainViewModel()
	{
		Palette = new PaletteViewModel(this);
		Pixel = new PixelToolsViewModel(this);
		RebuildExtensions();
		EditorRegistry.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RebuildExtensions);
		Core.Plugins.Registry.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RebuildExtensions);
		foreach (var p in RecentProjectsStore.Load())
			RecentProjects.Add(p);
	}

	public bool HasProject => Session != null;
	public bool HasTab => ActiveTab != null;
	public bool HasImage => ActiveImage != null;
	public bool HasDocument => ActiveDocument != null;
	public bool HasDialog => Dialogs.Count > 0;
	public bool HasRecent => RecentProjects.Count > 0;
	public bool IsBrowser => OperatingSystem.IsBrowser();
	public string ProjectName => Session?.Name ?? "TileSharp";
	public string ProjectInitials => string.Concat(ProjectName.Split(' ', '_', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
	public string Title => ActiveDocument is { } d ? $"{d.FileName}{(d.IsDirty ? " •" : "")} – {ProjectName} – TileSharp" : Session != null ? $"{ProjectName} – TileSharp" : "TileSharp";
	public string MapWidgetText => CurrentMap?.Title ?? "No map open";
	public bool CanUndo => ActiveDocument?.Undo.CanUndo == true;
	public bool CanRedo => ActiveDocument?.Undo.CanRedo == true;
	public string UndoTip => ActiveDocument?.Undo.UndoName is { } n ? $"Undo {n} (Ctrl+Z)" : "Undo (Ctrl+Z)";
	public string RedoTip => ActiveDocument?.Undo.RedoName is { } n ? $"Redo {n} (Ctrl+Shift+Z)" : "Redo (Ctrl+Shift+Z)";
	public string SavedText => ActiveDocument == null ? "" : ActiveDocument.IsDirty || Session?.IsDirty == true ? "Modified" : "Saved";
	public string WrapText => ActiveTab?.Map is { } m ? $"Wrap {(m.WrapX ? "X" : "–")}{(m.WrapY ? "Y" : "–")}" : ActiveImage?.StatusText ?? "";
	public string Breadcrumb => ActiveDocument?.Breadcrumb ?? "";

	// ---------------------------------------------------------------- tools

	MapTool? _tool;
	readonly Dictionary<string, MapTool> _lastToolIn = new();

	/// <summary>The active map tool (built-in or from a plugin). Picking one also switches to its mode.</summary>
	public MapTool? Tool
	{
		get => _tool;
		set
		{
			if (!SetProperty(ref _tool, value))
				return;
			if (value != null)
			{
				_lastToolIn[value.Group] = value;
				if (ActiveToolGroup != value.Group)
				{
					ActiveToolGroup = value.Group;
					RebuildToolItems();
				}
			}
			RefreshToolUi();
			Redraw?.Invoke();
		}
	}

	/// <summary>The palette's mode switcher: Draw, Sprites, Shapes, Structures and plugin modes.</summary>
	public System.Collections.ObjectModel.ObservableCollection<ToolGroupViewModel> ToolGroups { get; } = new();
	/// <summary>The tool palette: the tools of the active mode.</summary>
	public System.Collections.ObjectModel.ObservableCollection<ToolItemViewModel> ToolItems { get; } = new();
	/// <summary>The active tool's options (floating options bar).</summary>
	public System.Collections.ObjectModel.ObservableCollection<SettingViewModel> ToolOptions { get; } = new();
	public string ToolHint => Tool?.Hint(new EditorContext(this)) ?? "";
	public bool HasToolOptions => ToolOptions.Count > 0;

	/// <summary>Id of the mode whose tools the palette shows.</summary>
	public string ActiveToolGroup { get; private set; } = Plugins.ToolGroups.Draw;

	void RebuildToolItems()
	{
		var groups = EditorRegistry.ToolGroups;
		if (groups.All(g => g.Id != ActiveToolGroup) && groups.Count > 0)
			ActiveToolGroup = groups[0].Id;
		if (ToolGroups.Select(g => g.Group).SequenceEqual(groups))
			foreach (var g in ToolGroups)
				g.Refresh();
		else
		{
			ToolGroups.Clear();
			for (int i = 0; i < groups.Count; i++)
				ToolGroups.Add(new ToolGroupViewModel(this, groups[i], i < 9 ? i + 1 : null));
		}
		ToolItems.Clear();
		foreach (var t in EditorRegistry.ToolsIn(ActiveToolGroup))
			ToolItems.Add(new ToolItemViewModel(this, t, false));
		Tool ??= EditorRegistry.Tool(Plugins.SelectCellsTool.ToolId);
		OnPropertyChanged(nameof(ActiveToolGroup));
		Palette.OnModeChanged();
	}

	/// <summary>Switches mode: back to the tool last used there, or the first one that suits the active layer.</summary>
	[RelayCommand]
	public void SelectToolGroup(string id)
	{
		var tools = EditorRegistry.ToolsIn(id);
		if (tools.Count == 0)
			return;
		var last = _lastToolIn.GetValueOrDefault(id);
		var pick = last != null && last.WorksOn(ActiveLayer) ? last
			: tools.FirstOrDefault(t => t.WorksOn(ActiveLayer)) ?? last ?? tools[0];
		SetTool(pick.Id);
		if (Tool?.Group != id)
		{
			// no layer for this mode's tools: still show them, so it's clear what's missing
			ActiveToolGroup = id;
			RebuildToolItems();
		}
	}

	/// <summary>The tool for a single-key shortcut: the active mode's first, then the other modes in order.</summary>
	public MapTool? ToolForKey(Avalonia.Input.Key key) =>
		EditorRegistry.ToolsIn(ActiveToolGroup).FirstOrDefault(t => t.Shortcut == key)
		?? EditorRegistry.ToolGroups.SelectMany(g => EditorRegistry.ToolsIn(g.Id)).FirstOrDefault(t => t.Shortcut == key);

	/// <summary>Refreshes the palette highlight, options and hint (tool, layer or palette changed).</summary>
	public void RefreshToolUi()
	{
		foreach (var i in ToolItems)
			i.Refresh();
		foreach (var g in ToolGroups)
			g.Refresh();
		ToolOptions.Clear();
		if (Tool != null)
		{
			try
			{
				foreach (var o in Tool.Options(new EditorContext(this)))
					ToolOptions.Add(new SettingViewModel(o, main: this));
			}
			catch (Exception ex)
			{
				Status = $"{Tool.DisplayName}: {ex.Message}";
			}
		}
		OnPropertyChanged(nameof(ToolHint));
		OnPropertyChanged(nameof(HasToolOptions));
	}

	[RelayCommand]
	void SetTool(string id)
	{
		if (EditorRegistry.Tool(id) is not { } tool)
			return;
		if (!tool.WorksOn(ActiveLayer))
		{
			// jump to a layer the tool works on
			var target = ActiveTab?.Layers.FirstOrDefault(l => tool.WorksOn(l.Layer));
			if (target == null)
			{
				Status = $"There's no layer the {tool.DisplayName} tool works on.";
				return;
			}
			ActiveTab!.SelectedLayer = target;
		}
		Tool = tool;
	}

	/// <summary>
	/// A tool for a newly selected layer: the current one if it fits; else the active mode's last or first
	/// fitting tool; else the other modes', in order.
	/// </summary>
	MapTool? ToolFor(Layer? layer)
	{
		if (layer == null || (Tool != null && Tool.WorksOn(layer)))
			return Tool;
		var groups = EditorRegistry.ToolGroups.Select(g => g.Id).OrderBy(g => g == ActiveToolGroup ? 0 : 1);
		foreach (var g in groups)
		{
			if (_lastToolIn.GetValueOrDefault(g) is { } last && last.WorksOn(layer))
				return last;
			if (EditorRegistry.ToolsIn(g).FirstOrDefault(t => t.WorksOn(layer)) is { } first)
				return first;
		}
		return Tool;
	}

	Layer? ActiveLayer => ActiveTab?.ActiveLayer;

	public void ChangeBrush(int delta)
	{
		if (Tool is { Group: Plugins.ToolGroups.Sprites })
		{
			// sprite brushes measure their radius in pixels
			Plugins.SpriteSettings.Radius = Math.Clamp(Plugins.SpriteSettings.Radius + delta * 8, 8, 256);
			RefreshToolUi();
			Redraw?.Invoke();
			return;
		}
		BrushSize = Math.Clamp(BrushSize + delta, 0, 12);
	}

	partial void OnBrushSizeChanged(int value)
	{
		foreach (var o in ToolOptions)
			o.Refresh();
		Redraw?.Invoke();
	}

	// ---------------------------------------------------------------- notifications from tabs

	internal void OnTabChanged(DocumentViewModel tab)
	{
		if (tab != ActiveDocument)
			return;
		foreach (var n in new[] { nameof(Title), nameof(CanUndo), nameof(CanRedo), nameof(UndoTip), nameof(RedoTip), nameof(SavedText), nameof(WrapText), nameof(Breadcrumb), nameof(MapWidgetText), nameof(History) })
			OnPropertyChanged(n);
		UndoCommand.NotifyCanExecuteChanged();
		RedoCommand.NotifyCanExecuteChanged();
	}

	internal void OnActiveLayerChanged()
	{
		Tool = ToolFor(ActiveLayer);
		Palette.Rebuild();
		OnPropertyChanged(nameof(Breadcrumb));
		OnPropertyChanged(nameof(CanUngroup));
		RefreshToolUi();
		Redraw?.Invoke();
	}

	internal void OnPaletteChanged()
	{
		RefreshToolUi();
		Redraw?.Invoke();
	}

	internal void OnProjectRenamed()
	{
		OnPropertyChanged(nameof(ProjectName));
		OnPropertyChanged(nameof(ProjectInitials));
		OnPropertyChanged(nameof(Title));
	}

	partial void OnActiveDocumentChanged(DocumentViewModel? value)
	{
		if (value is MapTabViewModel map)
			CurrentMap = map;
		Remember(value);
		OnPropertyChanged(nameof(IsAwayFromMap));
		Pixel.RefreshImageColors();
		foreach (var n in new[] { nameof(ActiveTab), nameof(ActiveImage), nameof(ActiveExtract), nameof(ActiveGenerator), nameof(ActiveTerrainSet), nameof(ActiveSurface), nameof(HasSurface), nameof(HasTab), nameof(HasImage), nameof(HasExtract), nameof(HasGenerator), nameof(HasTerrainSet), nameof(HasDocument), nameof(ShowMapPalette), nameof(HasNonMapDocument), nameof(ActiveAutomap), nameof(HasAutomap), nameof(ActiveWorld), nameof(HasWorld), nameof(HasOwnSidePanel), nameof(HasProperties), nameof(ShowPropertiesPanel) })
			OnPropertyChanged(n);
		ActiveAutomap?.Refresh();
		// like Rider's "autoscroll from source": the open file is selected in the Project window
		if (value != null && ProjectItems.FirstOrDefault(i => i.Path == value.Path) is { } item)
			SelectProjectItem(item);
		OnActiveLayerChanged();
		if (value != null)
			OnTabChanged(value);
		else
			foreach (var n in new[] { nameof(Title), nameof(CanUndo), nameof(CanRedo), nameof(SavedText), nameof(WrapText), nameof(Breadcrumb), nameof(MapWidgetText) })
				OnPropertyChanged(n);
		UndoCommand.NotifyCanExecuteChanged();
		RedoCommand.NotifyCanExecuteChanged();
	}

	partial void OnSessionChanged(ProjectSession? value)
	{
		OnPropertyChanged(nameof(HasProject));
		OnProjectRenamed();
	}

	// tool windows: Project and Layers share the top-left slot
	partial void OnShowProjectChanged(bool value)
	{
		if (value)
			ShowLayers = false;
		OnPropertyChanged(nameof(ShowLeft));
	}

	partial void OnShowLayersChanged(bool value)
	{
		if (value)
			ShowProject = false;
		OnPropertyChanged(nameof(ShowLeft));
	}

	partial void OnShowPaletteChanged(bool value) => OnPropertyChanged(nameof(ShowLeft));

	public bool ShowLeft => ShowProject || ShowLayers || ShowPalette;
	public bool ShowLeftTop => ShowProject || ShowLayers;

	/// <summary>Views that keep their settings in a side panel of their own: Extract, Generate, World and Automapping.</summary>
	public bool HasOwnSidePanel => HasExtract || HasGenerator || HasWorld || HasAutomap;
	/// <summary>Properties has something to show: a map, an image, a terrain set or a surface is open.</summary>
	public bool HasProperties => HasDocument && !HasOwnSidePanel;
	/// <summary>Properties shows while it's on and has something to show; it comes back with the next map or image.</summary>
	public bool ShowPropertiesPanel => ShowProperties && HasProperties;

	[RelayCommand]
	void TogglePanel(string name)
	{
		switch (name)
		{
			case "project":
				ShowProject = !ShowProject;
				break;
			case "layers":
				ShowLayers = !ShowLayers;
				break;
			case "palette":
				ShowPalette = !ShowPalette;
				break;
			case "properties":
				ShowProperties = !ShowProperties;
				break;
		}
		OnPropertyChanged(nameof(ShowLeft));
		OnPropertyChanged(nameof(ShowLeftTop));
	}

	// ---------------------------------------------------------------- project

	[RelayCommand]
	async Task OpenFolder()
	{
		var sp = StorageProvider?.Invoke();
		if (sp == null || !sp.CanPickFolder)
		{
			Status = "This browser can't open folders. Use Chrome or Edge.";
			return;
		}
		var picked = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open a project folder", AllowMultiple = false });
		if (picked.Count == 0)
			return;
		await OpenWorkspaceAsync(Workspace.FromFolder(picked[0]));
	}

	[RelayCommand]
	async Task OpenRecent(string path)
	{
		if (!Directory.Exists(path))
		{
			RecentProjects.Remove(path);
			RecentProjectsStore.Save(RecentProjects);
			OnPropertyChanged(nameof(HasRecent));
			Status = $"{path} no longer exists.";
			return;
		}
		await OpenWorkspaceAsync(Workspace.FromPath(path));
	}

	public async Task OpenWorkspaceAsync(Workspace ws, string? mapToOpen = null)
	{
		if (!await ConfirmCloseAllAsync())
			return;
		foreach (var t in Documents.ToList())
			t.Close();
		Documents.Clear();
		ActiveDocument = null;
		CurrentMap = null;
		_history.Clear();
		_historyAt = -1;
		PluginManager.UnloadProjectPlugins();
		IsBusy = true;
		try
		{
			// project plugins may add layer types its maps use, so they load before any map
			await LoadProjectPluginsAsync(ws);
			var session = await ProjectSession.OpenAsync(ws);
			if (Session != null)
			{
				Session.Assets.Loaded -= OnAssetsLoaded;
				Session.Workspace.ChangedOutside -= OnChangedOutside;
				Session.Workspace.StopWatching();
			}
			Session = session;
			session.Assets.Loaded += OnAssetsLoaded;
			session.Workspace.ChangedOutside += OnChangedOutside;
			session.Workspace.StartWatching();
			RefreshProfiles();
			RebuildMapList();
			await RefreshTerrainSetListAsync();
			await RefreshWorldListAsync();
			await RefreshSurfaceListAsync();
			await RefreshImageTreeAsync();
			Status = session.LoadErrors.Count > 0 ? $"Opened {session.Name}, but couldn't read {string.Join("; ", session.LoadErrors)}"
				: !session.HasProjectFile ? $"Opened {ws.Name}: new project (saved with the first save)"
				: session.Project.TerrainSets.Any(t => t.Path == null) ? $"Opened {session.Name}. Its terrain sets move to their own files in {TerrainSetFile.Folder}/ with the next save."
				: $"Opened {session.Name}";
			if (ws.LocalPath != null)
			{
				RecentProjects.Remove(ws.LocalPath);
				RecentProjects.Insert(0, ws.LocalPath);
				while (RecentProjects.Count > 8)
					RecentProjects.RemoveAt(RecentProjects.Count - 1);
				RecentProjectsStore.Save(RecentProjects);
				OnPropertyChanged(nameof(HasRecent));
			}
			var first = mapToOpen != null ? Maps.FirstOrDefault(m => m.Path.EndsWith(mapToOpen, StringComparison.OrdinalIgnoreCase)) : Maps.FirstOrDefault();
			if (first != null)
				await OpenMapAsync(first.Path);
			else
				ShowProject = true;
		}
		catch (Exception ex)
		{
			Status = $"Could not open {ws.Name}: {ex.Message}";
		}
		finally
		{
			IsBusy = false;
		}
	}

	void OnAssetsLoaded()
	{
		Palette.OnAssetsLoaded();
		foreach (var lib in LibraryEntries)
			foreach (var sprite in lib.Sprites)
				sprite.Refresh();
		Redraw?.Invoke();
	}

	public async Task RefreshMapsAsync()
	{
		if (Session == null)
			return;
		await Session.RefreshMapsAsync();
		RebuildMapList();
	}

	void RebuildMapList()
	{
		Maps.Clear();
		if (Session == null)
			return;
		foreach (var p in Session.Maps)
			Maps.Add(new MapEntry(this, p));
		foreach (var world in Documents.OfType<WorldTabViewModel>())
			world.RefreshCandidates();
	}

	public void RefreshProfiles()
	{
		var keep = SelectedProfile?.Id;
		Profiles.Clear();
		if (Session == null)
			return;
		foreach (var p in Session.Project.ExportProfiles)
			Profiles.Add(p);
		SelectedProfile = Profiles.FirstOrDefault(p => p.Id == keep)
			?? Profiles.FirstOrDefault(p => p.Id == Session.Project.DefaultExportProfile)
			?? Profiles.FirstOrDefault();
	}

	public async Task SaveProjectAsync()
	{
		if (Session is { IsDirty: true } or { HasProjectFile: false })
		{
			await Session.SaveAsync();
			Status = "Project settings saved";
		}
		OnPropertyChanged(nameof(SavedText));
		Palette.Rebuild();
		await RefreshTerrainSetListAsync();
		await RefreshSurfaceListAsync();
		await RefreshImageTreeAsync();
		ActiveTab?.RefreshInspectors();
		foreach (var t in MapTabs)
			foreach (var l in t.Layers)
				l.Refresh();
	}

	[RelayCommand]
	void ShowSettings(string? page)
	{
		if (Session == null)
			return;
		ShowDialog(new SettingsViewModel(this, page));
	}

	// ---------------------------------------------------------------- maps

	[RelayCommand]
	async Task OpenMap(string? path)
	{
		if (path != null)
			await OpenMapAsync(path);
	}

	public async Task OpenMapAsync(string path)
	{
		if (Session is not { } s)
			return;
		if (Documents.FirstOrDefault(t => t.Path == path) is { } open)
		{
			ActiveDocument = open;
			return;
		}
		try
		{
			bool wasDirty = s.IsDirty;
			var map = await s.ReadMapAsync(path);
			await s.Assets.EnsureAsync(AssetStore.PathsFor(map, s.Project));
			var tab = new MapTabViewModel(this, new MapEditor(s, map, path));
			tab.Editor.Changed += () => Redraw?.Invoke();
			Documents.Add(tab);
			ActiveDocument = tab;
			Status = s.IsDirty && !wasDirty
				? $"Opened {path}, upgraded from TileSharp 1: its terrains are now a project terrain set. Save to keep it."
				: $"Opened {path}";
		}
		catch (Exception ex)
		{
			Status = $"Could not open {path}: {ex.Message}";
		}
	}

	[RelayCommand]
	void NewMap()
	{
		if (Session != null)
			ShowDialog(new NewMapDialogViewModel(this));
	}

	public async Task CreateMapAsync(NewMapDialogViewModel d)
	{
		if (Session is not { } s)
			return;
		var path = s.NewMapPath(d.Name);
		var map = new MapDocument(d.Width, d.Height, d.WrapX, d.WrapY)
		{
			Id = Path.GetFileNameWithoutExtension(path),
			Name = d.Name.Trim().Length > 0 ? d.Name.Trim() : "New map",
			TileSize = d.TileSize,
		};
		if (d.TerrainSet is { } set)
		{
			var layer = map.NewTerrainLayer("Ground", set.Id);
			Array.Fill(layer.Corners, (byte)1);
			map.Layers.Add(layer);
		}
		else
			map.Layers.Add(map.NewTileLayer("Tiles"));
		if (d.AddObjectLayer)
			map.Layers.Add(new ObjectLayer { Name = "Objects" });
		await s.Workspace.WriteAsync(path, MapFile.Write(map));
		await RefreshMapsAsync();
		await OpenMapAsync(path);
		FitRequested?.Invoke();
	}

	[RelayCommand]
	async Task CloseTab(DocumentViewModel? tab)
	{
		tab ??= ActiveDocument;
		if (tab == null)
			return;
		if (tab.IsDirty)
		{
			var answer = await Ask("Unsaved changes", $"Save changes to {tab.FileName} before closing?", "Save", "Don't save");
			if (answer < 0)
				return;
			if (answer == 0)
				await SaveTabAsync(tab);
		}
		int index = Documents.IndexOf(tab);
		tab.Close();
		Documents.Remove(tab);
		Forget(tab);
		if (ActiveDocument == tab || ActiveDocument == null)
		{
			// back to where you came from, else the neighbouring tab
			var previous = _history.LastOrDefault(d => Documents.Contains(d));
			ActiveDocument = previous ?? (Documents.Count > 0 ? Documents[Math.Clamp(index, 0, Documents.Count - 1)] : null);
		}
		if (CurrentMap == tab)
			CurrentMap = ActiveTab ?? _history.OfType<MapTabViewModel>().LastOrDefault(Documents.Contains) ?? Documents.OfType<MapTabViewModel>().LastOrDefault();
	}

	/// <summary>Asks about every unsaved map; false when the user cancelled.</summary>
	public async Task<bool> ConfirmCloseAllAsync()
	{
		foreach (var tab in Documents.Where(t => t.IsDirty).ToList())
		{
			ActiveDocument = tab;
			var answer = await Ask("Unsaved changes", $"Save changes to {tab.FileName}?", "Save", "Don't save");
			if (answer < 0)
				return false;
			if (answer == 0)
				await SaveTabAsync(tab);
		}
		if (Session is { IsDirty: true })
		{
			var answer = await Ask("Unsaved project settings", "Save the project settings?", "Save", "Don't save");
			if (answer < 0)
				return false;
			if (answer == 0)
				await Session.SaveAsync();
		}
		return true;
	}

	public bool HasUnsavedChanges => Documents.Any(t => t.IsDirty) || Session?.IsDirty == true;

	async Task SaveTabAsync(DocumentViewModel tab)
	{
		await tab.SaveAsync();
		if (Session is { IsDirty: true } or { HasProjectFile: false })
			await Session.SaveAsync();
		if (tab is MapTabViewModel && !Maps.Any(m => m.Path == tab.Path))
			await RefreshMapsAsync();
	}

	[RelayCommand]
	async Task Save()
	{
		if (ActiveDocument is not { } tab)
		{
			await SaveProjectAsync();
			return;
		}
		try
		{
			await SaveTabAsync(tab);
			Status = $"Saved {tab.Path}";
		}
		catch (Exception ex)
		{
			Status = $"Save failed: {ex.Message}";
		}
		OnTabChanged(tab);
	}

	[RelayCommand]
	async Task SaveAll()
	{
		try
		{
			foreach (var t in Documents.Where(t => t.IsDirty))
				await t.SaveAsync();
			await SaveProjectAsync();
			Status = "Saved all";
		}
		catch (Exception ex)
		{
			Status = $"Save failed: {ex.Message}";
		}
		if (ActiveDocument != null)
			OnTabChanged(ActiveDocument);
	}

	[RelayCommand]
	async Task Export()
	{
		// the current map: exporting works from any tab
		if (CurrentMap is not { } tab || SelectedProfile is not { } profile)
		{
			Status = SelectedProfile == null ? "Add an export profile in Project Settings first." : "Open a map to export it.";
			return;
		}
		IsBusy = true;
		try
		{
			var files = await tab.Editor.ExportAsync(profile);
			Status = $"Exported {tab.FileName} with \"{profile.Name}\": {string.Join(", ", files)}";
		}
		catch (Exception ex)
		{
			Status = $"Export failed: {ex.Message}";
		}
		finally
		{
			IsBusy = false;
		}
	}

	[RelayCommand]
	async Task ExportAll()
	{
		if (Session is not { } s || SelectedProfile is not { } profile)
			return;
		IsBusy = true;
		int n = 0;
		try
		{
			foreach (var m in Maps)
			{
				var editor = MapTabs.FirstOrDefault(t => t.Editor.Path == m.Path)?.Editor;
				if (editor == null)
				{
					editor = new MapEditor(s, await s.ReadMapAsync(m.Path), m.Path);
					editor.Detach();
				}
				await editor.ExportAsync(profile);
				n++;
			}
			Status = $"Exported {n} map{(n == 1 ? "" : "s")} with \"{profile.Name}\"";
		}
		catch (Exception ex)
		{
			Status = $"Export failed after {n} maps: {ex.Message}";
		}
		finally
		{
			IsBusy = false;
		}
	}

	[RelayCommand(CanExecute = nameof(CanUndo))]
	void Undo()
	{
		ActiveDocument?.Undo.Undo();
		Redraw?.Invoke();
	}

	[RelayCommand(CanExecute = nameof(CanRedo))]
	void Redo()
	{
		ActiveDocument?.Undo.Redo();
		Redraw?.Invoke();
	}

	[RelayCommand]
	void Fit() => FitRequested?.Invoke();

	[RelayCommand]
	void ToggleGrid()
	{
		if (ActiveTab != null)
			ActiveTab.ShowGrid = !ActiveTab.ShowGrid;
		if (ActiveImage != null)
			ActiveImage.ShowPixelGrid = !ActiveImage.ShowPixelGrid;
	}

	[RelayCommand]
	void ToggleSeamless()
	{
		if (ActiveTab is { CanSeamless: false })
			Status = ActiveTab.SeamlessTip;
		else if (ActiveTab != null)
			ActiveTab.Seamless = !ActiveTab.Seamless;
		if (ActiveImage != null)
			ActiveImage.Seamless = !ActiveImage.Seamless;
	}

	// ---------------------------------------------------------------- layers

	[RelayCommand]
	void AddLayer(string kind)
	{
		if (CurrentMap is not { } tab || Session is not { } s)
			return;
		var map = tab.Map;
		// new layers go above the selected one, in its group (into a selected open group, at the top)
		var (index, parent) = tab.ActiveLayer switch
		{
			GroupLayer { Collapsed: false } g => (map.Layers.IndexOf(g), g),
			{ } current => (map.Layers.IndexOf(current) + 1, current.Parent),
			null => (map.Layers.Count, (GroupLayer?)null),
		};
		if (kind == "image")
		{
			PickAsset("Choose the layer's image", null, path =>
			{
				var il = new ImageLayer { Name = UniqueLayerName(map, Path.GetFileNameWithoutExtension(path)), Image = path, Parent = parent };
				tab.Execute(new AddLayerCommand(map, il, index));
				tab.SelectLayer(il);
			});
			return;
		}
		if (Core.Plugins.Registry.LayerType(kind) is not { } type)
			return;
		Layer? layer;
		string? error;
		try
		{
			layer = type.Create(map, s.Project, out error);
		}
		catch (Exception ex)
		{
			layer = null;
			error = ex.Message;
		}
		if (layer == null)
		{
			Status = error ?? $"Couldn't create a {type.DisplayName}.";
			if (kind == "terrain")
				ShowSettings("Terrain sets");
			return;
		}
		layer.Name = UniqueLayerName(map, layer.Name);
		layer.Parent = parent;
		tab.Execute(new AddLayerCommand(map, layer, index));
		tab.SelectLayer(layer);
	}

	static string UniqueLayerName(MapDocument map, string baseName)
	{
		var name = baseName;
		for (int i = 2; map.Layers.Any(l => l.Name == name); i++)
			name = $"{baseName} {i}";
		return name;
	}

	[RelayCommand]
	void DeleteLayer()
	{
		if (CurrentMap is not { ActiveLayer: { } layer } tab)
			return;
		if (layer is GroupLayer)
			ChangeLayers(tab, $"Delete group {layer.Name}", map => LayerTree.Remove(map, layer));
		else
			tab.Execute(new RemoveLayerCommand(tab.Map, layer));
	}

	[RelayCommand]
	void DuplicateLayer()
	{
		if (CurrentMap is not { ActiveLayer: { } layer } tab)
			return;
		var map = tab.Map;
		var (start, end) = map.BlockOf(layer);
		// a group comes with copies of everything in it, each in the copy of its own group
		var copies = new Dictionary<Layer, Layer>();
		foreach (var original in map.Layers.GetRange(start, end - start + 1))
		{
			var copy = CloneLayer(map, original);
			copy.Parent = original.Parent is { } p && copies.TryGetValue(p, out var pc) ? (GroupLayer)pc : original.Parent;
			copies[original] = copy;
		}
		var top = copies[layer];
		top.Name = UniqueLayerName(map, layer.Name + " copy");
		ChangeLayers(tab, $"Duplicate {layer.Name}", m => m.Layers.InsertRange(end + 1, copies.Values));
		tab.SelectLayer(top);
	}

	/// <summary>Changes the layer list's order or groups as one undo step (nothing when it changed nothing).</summary>
	internal bool ChangeLayers(MapTabViewModel tab, string name, Action<MapDocument> change)
	{
		var command = new LayerTreeCommand(tab.Map, name, change);
		command.Do();
		if (!command.Changed)
			return false;
		tab.Editor.Record(command);
		tab.Editor.InvalidateAll();
		tab.RebuildLayers();
		return true;
	}

	static Layer CloneLayer(MapDocument map, Layer layer) => Core.Plugins.Registry.For(layer).Clone(layer, map);

	/// <summary>
	/// Moves the current layer one step up or down the Layers panel: past its neighbour, into an open group it meets,
	/// or out of its group at the group's top or bottom.
	/// </summary>
	[RelayCommand]
	void MoveLayer(string direction)
	{
		if (CurrentMap is not { ActiveLayer: { } layer } tab)
			return;
		var group = layer.Parent;
		ChangeLayers(tab, $"Move layer {layer.Name}", map =>
		{
			if (direction == "up")
				LayerTree.MoveUp(map, layer);
			else
				LayerTree.MoveDown(map, layer);
		});
		if (layer.Parent != group)
			Status = layer.Parent is { } now ? $"{layer.Name} is in {now.Name} now" : $"{layer.Name} is out of {group!.Name}";
		tab.SelectLayer(layer);
	}

	[RelayCommand]
	void ToggleLayerVisible(LayerItemViewModel? item) => item?.ToggleVisible();

	[RelayCommand]
	void ToggleLayerLocked(LayerItemViewModel? item) => item?.ToggleLocked();

	// ---------------------------------------------------------------- objects

	// ---------------------------------------------------------------- dialogs

	public void ShowDialog(DialogViewModel dialog)
	{
		Dialogs.Add(dialog);
		OnPropertyChanged(nameof(HasDialog));
	}

	public void CloseDialog(DialogViewModel dialog)
	{
		Dialogs.Remove(dialog);
		OnPropertyChanged(nameof(HasDialog));
	}

	/// <summary>Closes the topmost dialog (Escape).</summary>
	public void CancelDialog()
	{
		switch (Dialogs.LastOrDefault())
		{
			case ConfirmDialogViewModel c:
				c.AnswerCommand.Execute("-1");
				break;
			case SettingsViewModel s:
				s.DoneCommand.Execute(null);
				break;
			case InputDialogViewModel i:
				i.CancelCommand.Execute(null);
				break;
			case AssetPickerViewModel a:
				a.CancelCommand.Execute(null);
				break;
			case { } d:
				d.Close();
				break;
		}
	}

	public void PickAsset(string title, string? current, Action<string> picked)
	{
		if (Session != null)
			ShowDialog(new AssetPickerViewModel(this, title, string.IsNullOrEmpty(current) ? null : current, picked));
	}

	internal Task<int> Ask(string title, string message, string primary, string? secondary)
	{
		var d = new ConfirmDialogViewModel(this, title, message, primary, secondary);
		ShowDialog(d);
		return d.Result;
	}
}
