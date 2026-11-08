using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>
/// Project settings: shared terrain sets, tilesets, sprite libraries and export profiles.
/// Edits apply live (open maps re-render) and the project file is saved when the dialog closes.
/// </summary>
public sealed partial class SettingsViewModel : DialogViewModel
{
	public SettingsViewModel(MainViewModel main, string? page = null) : base(main)
	{
		Session = main.Session!;
		Sets = new ObservableCollection<TerrainSet>(Project.TerrainSets);
		Tilesets = new ObservableCollection<Tileset>(Project.Tilesets);
		Libraries = new ObservableCollection<SpriteLibrary>(Project.SpriteLibraries);
		Profiles = new ObservableCollection<ExportProfile>(Project.ExportProfiles);
		SelectedPage = page != null && Array.IndexOf(Pages, page) is var i and >= 0 ? Pages[i] : Pages[0];
		SelectedSet = Sets.FirstOrDefault();
		SelectedTileset = Tilesets.FirstOrDefault();
		SelectedLibrary = Libraries.FirstOrDefault();
		SelectedProfile = Profiles.FirstOrDefault();
		RebuildTypes();
		SelectedType = Types.FirstOrDefault();
	}

	public ProjectSession Session { get; }
	Project Project => Session.Project;
	public override string Title => "Project Settings";
	public override double DialogWidth => 1120;

	public static string[] Pages { get; } = ["General", "Terrain sets", "Tilesets", "Image libraries", "Classes & enums", "Export profiles", "Plugins"];
	[ObservableProperty] private string _selectedPage;
	public bool IsGeneral => SelectedPage == Pages[0];
	public bool IsTerrain => SelectedPage == Pages[1];
	public bool IsTilesets => SelectedPage == Pages[2];
	public bool IsLibraries => SelectedPage == Pages[3];
	public bool IsTypes => SelectedPage == Pages[4];
	public bool IsProfiles => SelectedPage == Pages[5];
	public bool IsPlugins => SelectedPage == Pages[6];

	// ---------------- plugins ----------------

	public IReadOnlyList<PluginRowViewModel> Plugins => TileSharp.Plugins.PluginManager.Plugins.Select(p => new PluginRowViewModel(p)).ToList();
	public string PluginFolder => TileSharp.Plugins.PluginManager.UserPluginFolder ?? "Plugins can't be loaded in the browser version.";
	public bool CanLoadPlugins => TileSharp.Plugins.PluginManager.CanLoadPlugins;

	[RelayCommand]
	void OpenPluginsFolder() => Main.OpenPluginsFolderCommand.Execute(null);

	partial void OnSelectedPageChanged(string value)
	{
		foreach (var n in new[] { nameof(IsGeneral), nameof(IsTerrain), nameof(IsTilesets), nameof(IsLibraries), nameof(IsTypes), nameof(IsProfiles), nameof(IsPlugins), nameof(Plugins) })
			OnPropertyChanged(n);
	}

	void Changed() => Session.MarkChanged();

	[RelayCommand]
	async Task Done()
	{
		Close();
		await Main.SaveProjectAsync();
	}

	// ---------------- general ----------------

	public string ProjectName
	{
		get => Project.Name;
		set
		{
			Project.Name = value.Trim().Length > 0 ? value.Trim() : Project.Name;
			Changed();
			Main.OnProjectRenamed();
		}
	}

	public string MapsFolder
	{
		get => Project.MapsFolder;
		set
		{
			Project.MapsFolder = value.Trim().Trim('/');
			Changed();
			_ = Main.RefreshMapsAsync();
		}
	}

	public string ProjectPath => Session.Workspace.LocalPath ?? Session.Workspace.Name;

	// ---------------- terrain sets: each has its own file and opens in the terrain set editor ----------------

	public ObservableCollection<TerrainSet> Sets { get; }
	[ObservableProperty] private TerrainSet? _selectedSet;

	public string SetInfo => SelectedSet is { } set
		? $"{set.Terrains.Count} terrain{(set.Terrains.Count == 1 ? "" : "s")}: {string.Join(", ", set.Terrains.Select(t => t.Name))}. "
		  + $"{set.Tiles.Values.Sum(t => t.Count)} static tile{(set.Tiles.Values.Sum(t => t.Count) == 1 ? "" : "s")}."
		: "";
	public string SetFile => SelectedSet?.Path ?? "not saved yet";

	partial void OnSelectedSetChanged(TerrainSet? value)
	{
		OnPropertyChanged(nameof(SetInfo));
		OnPropertyChanged(nameof(SetFile));
	}

	[RelayCommand]
	async Task AddSet()
	{
		await Done();
		await Main.NewTerrainSetAsync();
	}

	/// <summary>Opens the set in the terrain set editor (closing settings).</summary>
	[RelayCommand]
	async Task OpenSet(TerrainSet? set)
	{
		set ??= SelectedSet;
		if (set == null)
			return;
		await Done();
		await Main.OpenTerrainSetAsync(set);
	}

	[RelayCommand]
	async Task RemoveSet()
	{
		if (SelectedSet is not { } set || !await Main.DeleteTerrainSetAsync(set))
			return;
		Sets.Remove(set);
		SelectedSet = Sets.FirstOrDefault();
	}

	// ---------------- tilesets ----------------

	public ObservableCollection<Tileset> Tilesets { get; }
	[ObservableProperty] private Tileset? _selectedTileset;
	[ObservableProperty] private Bitmap? _tilesetPreview;
	public bool HasTileset => SelectedTileset != null;

	partial void OnSelectedTilesetChanged(Tileset? value)
	{
		OnPropertyChanged(string.Empty);
		_ = LoadTilesetPreviewAsync();
	}

	async Task LoadTilesetPreviewAsync()
	{
		if (SelectedTileset is not { } t)
		{
			TilesetPreview = null;
			return;
		}
		await Session.Assets.EnsureAsync([t.Image]);
		TilesetPreview = Session.Assets.Bitmap(t.Image);
		OnPropertyChanged(nameof(TilesetInfo));
	}

	public string TilesetInfo => SelectedTileset is { } t && Session.Assets.Image(t.Image) is { } img
		? $"{img.Width} × {img.Height} px, {t.Columns(img.Width)} × {t.Rows(img.Height)} tiles"
		: "image not found";

	public string TilesetName
	{
		get => SelectedTileset?.Name ?? "";
		set => EditTileset(t => t.Name = value.Trim().Length > 0 ? value.Trim() : t.Name, refreshList: true);
	}

	public string TilesetImage
	{
		get => SelectedTileset?.Image ?? "";
		set => EditTileset(t => t.Image = value.Trim());
	}

	public int TileWidth
	{
		get => SelectedTileset?.TileWidth ?? 16;
		set => EditTileset(t => t.TileWidth = Math.Clamp(value, 1, 1024));
	}

	public int TileHeight
	{
		get => SelectedTileset?.TileHeight ?? 16;
		set => EditTileset(t => t.TileHeight = Math.Clamp(value, 1, 1024));
	}

	public int Margin
	{
		get => SelectedTileset?.Margin ?? 0;
		set => EditTileset(t => t.Margin = Math.Clamp(value, 0, 1024));
	}

	public int Spacing
	{
		get => SelectedTileset?.Spacing ?? 0;
		set => EditTileset(t => t.Spacing = Math.Clamp(value, 0, 1024));
	}

	void EditTileset(Action<Tileset> edit, bool refreshList = false)
	{
		if (SelectedTileset is not { } t)
			return;
		edit(t);
		Changed();
		if (refreshList)
			RefreshList(Tilesets, t);
		OnPropertyChanged(nameof(TilesetInfo));
		_ = LoadTilesetPreviewAsync();
	}

	[RelayCommand]
	void AddTileset() => Main.PickAsset("Choose a tileset image", null, path =>
	{
		var name = Path.GetFileNameWithoutExtension(path);
		var t = new Tileset
		{
			Id = Project.MakeId(name, Project.Tilesets.Select(x => x.Id)),
			Name = name,
			Image = path,
			TileWidth = Main.ActiveTab?.Map.TileSize ?? 16,
			TileHeight = Main.ActiveTab?.Map.TileSize ?? 16,
		};
		Project.Tilesets.Add(t);
		Tilesets.Add(t);
		SelectedTileset = t;
		Changed();
	});

	[RelayCommand]
	void BrowseTilesetImage() => Main.PickAsset("Choose a tileset image", TilesetImage, path => TilesetImage = path);

	[RelayCommand]
	void RemoveTileset()
	{
		if (SelectedTileset is not { } t)
			return;
		Project.Tilesets.Remove(t);
		Tilesets.Remove(t);
		SelectedTileset = Tilesets.FirstOrDefault();
		Changed();
	}

	// ---------------- sprite libraries ----------------

	public ObservableCollection<SpriteLibrary> Libraries { get; }
	[ObservableProperty] private SpriteLibrary? _selectedLibrary;
	public bool HasLibrary => SelectedLibrary != null;

	partial void OnSelectedLibraryChanged(SpriteLibrary? value) => OnPropertyChanged(string.Empty);

	public string LibraryName
	{
		get => SelectedLibrary?.Name ?? "";
		set
		{
			if (SelectedLibrary is not { } l || value.Trim().Length == 0)
				return;
			l.Name = value.Trim();
			Changed();
			RefreshList(Libraries, l);
		}
	}

	public string LibraryFolder
	{
		get => SelectedLibrary?.Folder ?? "";
		set
		{
			if (SelectedLibrary is not { } l)
				return;
			l.Folder = value.Trim().Trim('/');
			Changed();
		}
	}

	[RelayCommand]
	void AddLibrary() => Main.PickAsset("Pick any sprite in the folder to use", null, path =>
	{
		var folder = path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
		var name = folder.Length > 0 ? Path.GetFileName(folder) : "Sprites";
		var l = new SpriteLibrary { Id = Project.MakeId(name, Project.SpriteLibraries.Select(x => x.Id)), Name = name, Folder = folder };
		Project.SpriteLibraries.Add(l);
		Libraries.Add(l);
		SelectedLibrary = l;
		Changed();
	});

	[RelayCommand]
	void RemoveLibrary()
	{
		if (SelectedLibrary is not { } l)
			return;
		Project.SpriteLibraries.Remove(l);
		Libraries.Remove(l);
		SelectedLibrary = Libraries.FirstOrDefault();
		Changed();
	}

	// ---------------- export profiles ----------------

	public ObservableCollection<ExportProfile> Profiles { get; }
	public ObservableCollection<ExportStepViewModel> Steps { get; } = new();
	[ObservableProperty] private ExportProfile? _selectedProfile;
	public bool HasProfile => SelectedProfile != null;
	/// <summary>Built-in and plugin exporters.</summary>
	public static IReadOnlyList<Core.Plugins.IExporter> Kinds => Core.Plugins.Registry.Exporters;

	partial void OnSelectedProfileChanged(ExportProfile? value)
	{
		Steps.Clear();
		if (value != null)
			foreach (var s in value.Steps)
				Steps.Add(new ExportStepViewModel(this, s));
		OnPropertyChanged(nameof(ProfileName));
		OnPropertyChanged(nameof(HasProfile));
		OnPropertyChanged(nameof(IsDefaultProfile));
	}

	public string ProfileName
	{
		get => SelectedProfile?.Name ?? "";
		set
		{
			if (SelectedProfile is not { } p || value.Trim().Length == 0)
				return;
			p.Name = value.Trim();
			Changed();
			RefreshList(Profiles, p);
			Main.RefreshProfiles();
		}
	}

	public bool IsDefaultProfile
	{
		get => SelectedProfile != null && Project.DefaultExportProfile == SelectedProfile.Id;
		set
		{
			if (SelectedProfile is { } p && value)
			{
				Project.DefaultExportProfile = p.Id;
				Changed();
			}
		}
	}

	[RelayCommand]
	void AddProfile()
	{
		var p = new ExportProfile { Id = Project.MakeId("export", Project.ExportProfiles.Select(x => x.Id)), Name = "New export" };
		p.Steps.Add(new ExportStep { Kind = ExportKind.Image, Path = "export/{map}.png" });
		Project.ExportProfiles.Add(p);
		Profiles.Add(p);
		SelectedProfile = p;
		Changed();
		Main.RefreshProfiles();
	}

	[RelayCommand]
	void RemoveProfile()
	{
		if (SelectedProfile is not { } p)
			return;
		Project.ExportProfiles.Remove(p);
		Profiles.Remove(p);
		SelectedProfile = Profiles.FirstOrDefault();
		Changed();
		Main.RefreshProfiles();
	}

	[RelayCommand]
	void AddStep(string? kind)
	{
		if (SelectedProfile is not { } p)
			return;
		var exporter = Core.Plugins.Registry.Exporter(kind ?? ExportKind.Image) ?? Core.Plugins.Registry.Exporter(ExportKind.Image)!;
		var step = new ExportStep { Kind = exporter.Id, Path = exporter.DefaultPath };
		foreach (var o in exporter.Options)
			step.Options[o.Key] = o.Default;
		p.Steps.Add(step);
		Steps.Add(new ExportStepViewModel(this, step));
		Changed();
	}

	internal void RemoveStep(ExportStepViewModel step)
	{
		SelectedProfile?.Steps.Remove(step.Step);
		Steps.Remove(step);
		Changed();
	}

	internal void StepChanged() => Changed();

	/// <summary>Re-inserts an item so a list shows its new name.</summary>
	static void RefreshList<T>(ObservableCollection<T> list, T item)
	{
		int i = list.IndexOf(item);
		if (i >= 0)
			list[i] = item;
	}
}

public sealed partial class ExportStepViewModel(SettingsViewModel owner, ExportStep step) : ViewModelBase
{
	public ExportStep Step => step;

	/// <summary>The step's exporter (null when its plugin isn't installed).</summary>
	public Core.Plugins.IExporter? Kind
	{
		get => Core.Plugins.Registry.Exporter(step.Kind);
		set
		{
			if (value == null || value.Id == step.Kind)
				return;
			step.Kind = value.Id;
			foreach (var o in value.Options)
				step.Options.TryAdd(o.Key, o.Default);
			owner.StepChanged();
			OnPropertyChanged(string.Empty);
		}
	}

	/// <summary>Fields for a plugin exporter's options, stored as text in the step.</summary>
	public IReadOnlyList<SettingViewModel> Options => Kind?.Options.Select(o => new SettingViewModel(
		new Core.Plugins.Setting(o.Label, o.Kind,
			() => o.Kind switch
			{
				Core.Plugins.SettingKind.Bool => step.Options.GetValueOrDefault(o.Key, o.Default) == "true",
				Core.Plugins.SettingKind.Int => int.TryParse(step.Options.GetValueOrDefault(o.Key, o.Default), out var i) ? i : 0,
				_ => step.Options.GetValueOrDefault(o.Key, o.Default),
			},
			v =>
			{
				step.Options[o.Key] = v is bool b ? (b ? "true" : "false") : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
				owner.StepChanged();
			}) { Choices = o.Choices })).ToList() ?? [];
	public bool HasOptions => Options.Count > 0;
	public bool IsMissing => Kind == null;

	public string Path
	{
		get => step.Path;
		set
		{
			step.Path = value.Trim();
			owner.StepChanged();
		}
	}

	public bool IncludeObjects
	{
		get => step.IncludeObjects;
		set
		{
			step.IncludeObjects = value;
			owner.StepChanged();
		}
	}

	public int Size
	{
		get => step.Size;
		set
		{
			step.Size = Math.Clamp(value, 8, 8192);
			owner.StepChanged();
		}
	}

	public bool IsImage => step.Kind == ExportKind.Image;
	public bool IsThumbnail => step.Kind == ExportKind.Thumbnail;
	public string Hint => Kind?.Description ?? $"needs the plugin that provides '{step.Kind}'";

	[RelayCommand]
	void Remove() => owner.RemoveStep(this);
}

/// <summary>A row on the Plugins settings page.</summary>
public sealed class PluginRowViewModel(TileSharp.Plugins.PluginInfo plugin) : ViewModelBase
{
	public string Name => plugin.Name;
	public string Details => string.Join(" · ", new[] { plugin.Version, plugin.Author, plugin.SourceText }.Where(x => x.Length > 0));
	public string Description => plugin.Description;
	public string State => plugin.State;
	public bool HasError => plugin.Error != null;
	public bool CanToggle => plugin.Source != TileSharp.Plugins.PluginSource.BuiltIn;

	public bool Enabled
	{
		get => !plugin.Disabled;
		set
		{
			TileSharp.Plugins.PluginManager.SetEnabled(plugin, value);
			OnPropertyChanged(string.Empty);
		}
	}
}
