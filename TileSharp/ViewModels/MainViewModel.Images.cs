using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>The pixel editor side of the shell: opening, creating and listing images.</summary>
public partial class MainViewModel
{
	public ObservableCollection<TilesetEntry> TilesetEntries { get; } = new();
	public ObservableCollection<LibraryEntry> LibraryEntries { get; } = new();

	/// <summary>Rebuilds the Tilesets and Sprites groups of the Project window.</summary>
	public async Task RefreshImageTreeAsync()
	{
		var expanded = LibraryEntries.Where(l => l.IsExpanded).Select(l => l.Library.Id).ToHashSet();
		TilesetEntries.Clear();
		LibraryEntries.Clear();
		if (Session is not { } s)
			return;
		foreach (var t in s.Project.Tilesets)
			TilesetEntries.Add(new TilesetEntry(this, t));
		foreach (var lib in s.Project.SpriteLibraries)
		{
			var entry = new LibraryEntry(this, lib) { IsExpanded = expanded.Contains(lib.Id) };
			LibraryEntries.Add(entry);
			var paths = await s.SpritesAsync(lib);
			await s.Assets.EnsureAsync(paths);
			foreach (var p in paths)
				entry.Sprites.Add(new SpriteEntry(this, p, s, entry));
		}
		if (ActiveDocument != null && ProjectItems.FirstOrDefault(i => i.Path == ActiveDocument.Path) is { } item)
			SelectProjectItem(item);
	}

	[RelayCommand]
	async Task OpenImage(string? path)
	{
		if (path != null)
			await OpenImageAsync(path);
	}

	public async Task<ImageTabViewModel?> OpenImageAsync(string path, int focusColumn = 0, int focusRow = 0)
	{
		if (Session is not { } s)
			return null;
		if (Documents.OfType<ImageTabViewModel>().FirstOrDefault(t => t.Path == path) is { } open)
		{
			open.FocusColumn = focusColumn;
			open.FocusRow = focusRow;
			ActiveDocument = open;
			return open;
		}
		try
		{
			var bytes = await s.Workspace.ReadAsync(path) ?? throw new FileNotFoundException("file not found");
			var tab = new ImageTabViewModel(this, s, path, Png.Decode(bytes)) { FocusColumn = focusColumn, FocusRow = focusRow };
			tab.Changed += () => Redraw?.Invoke();
			await tab.LoadReferenceAsync();
			Documents.Add(tab);
			ActiveDocument = tab;
			Status = $"Opened {path} in the pixel editor";
			return tab;
		}
		catch (Exception ex)
		{
			Status = $"Could not open {path}: {ex.Message}";
			return null;
		}
	}

	/// <summary>Opens the palette's tileset with the selected tile in focus.</summary>
	[RelayCommand]
	async Task EditTileset()
	{
		if (Palette.SelectedTileset is { } t)
			await OpenImageAsync(t.Image, Palette.TileSelection.X, Palette.TileSelection.Y);
	}

	/// <summary>Opens the selected sprite object's image, else the palette's sprite.</summary>
	[RelayCommand]
	async Task EditSprite()
	{
		var path = ActiveTab?.SelectedObject?.Sprite ?? Palette.SelectedSprite?.Path;
		if (path != null)
			await OpenImageAsync(path);
	}

	/// <summary>Opens the palette's selected terrain texture.</summary>
	[RelayCommand]
	async Task EditTexture()
	{
		if (ActiveTab?.ActiveLayer is TerrainLayer t && Session?.Project.TerrainSet(t.TerrainSetId) is { } set
		    && Palette.SelectedTerrain is { } item && set.Terrains[item.Value - 1].Texture is { } tex)
			await OpenImageAsync(tex);
		else
			Status = "This terrain has no texture: set one in the terrain set editor (Edit Terrain Set).";
	}

	[RelayCommand]
	void NewImage(string kind)
	{
		if (Session != null)
			ShowDialog(new NewImageDialogViewModel(this, kind == "tileset"));
	}

	[RelayCommand]
	void NewSpriteIn(LibraryEntry? library)
	{
		if (Session == null)
			return;
		var d = new NewImageDialogViewModel(this, false);
		if (library != null)
			d.Library = library.Library;
		ShowDialog(d);
	}

	public async Task CreateImageAsync(NewImageDialogViewModel d)
	{
		if (Session is not { } s)
			return;
		var path = d.PathPreview;
		var img = d.IsTileset ? new Image32(d.TileWidth * d.Columns, d.TileHeight * d.Rows) : new Image32(d.Width * Math.Max(1, d.Frames), d.Height);
		await s.Workspace.WriteAsync(path, Png.Encode(img));
		if (d.IsTileset)
		{
			s.Project.Tilesets.Add(new Tileset
			{
				Id = Project.MakeId(d.Name, s.Project.Tilesets.Select(t => t.Id)),
				Name = d.Name.Trim(),
				Image = path,
				TileWidth = d.TileWidth,
				TileHeight = d.TileHeight,
			});
			s.MarkChanged();
			await SaveProjectAsync();
		}
		else
		{
			if (d.Frames > 1)
			{
				s.Project.SpriteSheets.Add(new SpriteSheet { Path = path, FrameWidth = d.Width, FrameHeight = d.Height, Durations = Enumerable.Repeat(120, d.Frames).ToList() });
				s.MarkChanged();
				await SaveProjectAsync();
			}
			s.ForgetSpriteLists();
		}
		await RefreshImageTreeAsync();
		Palette.Rebuild();
		await OpenImageAsync(path);
	}

	/// <summary>An image was saved or changed live: sprite lists and palettes show the new pixels.</summary>
	internal void OnImageSaved() => Palette.OnAssetsLoaded();
}

public sealed partial class NewImageDialogViewModel : DialogViewModel
{
	public NewImageDialogViewModel(MainViewModel main, bool tileset) : base(main)
	{
		IsTileset = tileset;
		var project = main.Session!.Project;
		Libraries = project.SpriteLibraries;
		_library = Libraries.FirstOrDefault();
		_name = tileset ? "New tileset" : "new_sprite";
		int ts = main.ActiveTab?.Map.TileSize ?? 16;
		_tileWidth = _tileHeight = ts;
		_width = _height = ts;
	}

	public bool IsTileset { get; }
	public bool IsSprite => !IsTileset;
	public override string Title => IsTileset ? "New tileset" : "New sprite";

	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string _name;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _width;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _height;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _tileWidth;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _tileHeight;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _columns = 8;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _frames = 1;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _rows = 4;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private SpriteLibrary? _library;
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string _folder = "tilesets";

	public IReadOnlyList<SpriteLibrary> Libraries { get; }
	public bool NeedsLibrary => IsSprite && Libraries.Count == 0;

	public string PathPreview
	{
		get
		{
			var file = IsTileset ? Project.MakeId(Name, []) : Name.Trim().Replace(' ', '_');
			if (file.Length == 0)
				file = "image";
			var dir = (IsTileset ? Folder : Library?.Folder ?? "sprites").Trim().Trim('/');
			return (dir.Length > 0 ? dir + "/" : "") + file + ".png";
		}
	}

	public string SizePreview => IsTileset ? $"{TileWidth * Columns} × {TileHeight * Rows} px"
		: Frames > 1 ? $"{Width * Frames} × {Height} px sheet, {Frames} frames" : $"{Width} × {Height} px";

	partial void OnNameChanged(string value) => OnPropertyChanged(nameof(PathPreview));
	partial void OnFolderChanged(string value) => OnPropertyChanged(nameof(PathPreview));
	partial void OnLibraryChanged(SpriteLibrary? value) => OnPropertyChanged(nameof(PathPreview));
	partial void OnWidthChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnHeightChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnTileWidthChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnTileHeightChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnColumnsChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnRowsChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnFramesChanged(int value) => OnPropertyChanged(nameof(SizePreview));

	[RelayCommand]
	async Task Create()
	{
		bool ok = IsTileset
			? TileWidth is > 0 and <= 512 && TileHeight is > 0 and <= 512 && Columns is > 0 and <= 256 && Rows is > 0 and <= 256
			: Width is > 0 and <= 4096 && Height is > 0 and <= 4096 && Frames is > 0 and <= 256 && Library != null;
		if (!ok || Name.Trim().Length == 0)
			return;
		if (await Main.Session!.Workspace.ExistsAsync(PathPreview))
		{
			Main.Status = $"{PathPreview} already exists. Pick another name.";
			return;
		}
		Close();
		await Main.CreateImageAsync(this);
	}

	[RelayCommand]
	void Cancel() => Close();
}
