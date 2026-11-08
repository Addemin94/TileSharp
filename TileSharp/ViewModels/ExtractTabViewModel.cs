using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>What the Extract view makes from the selected areas.</summary>
public enum ExtractMode
{
	/// <summary>Sprites for an image library: one per area, or all areas as one.</summary>
	Sprite,
	/// <summary>An animated sprite: the areas are its frames, in order.</summary>
	Animation,
	/// <summary>A tileable terrain texture, optionally added to a terrain set.</summary>
	Texture,
	/// <summary>A new tileset from the grid cells, repacked without gaps.</summary>
	Tileset,
}

/// <summary>A selected area of the sheet: a sprite, a frame, a texture or a block of tiles.</summary>
public sealed class ExtractArea(int number, PixelArea area, Bitmap? thumbnail) : ViewModelBase
{
	public int Number => number;
	public PixelArea Area => area;
	public Bitmap? Thumbnail => thumbnail;
	public string Text => $"{area.Width} × {area.Height} at {area.X}, {area.Y}";
}

/// <summary>A file the last extraction wrote; images can be opened in the pixel editor.</summary>
public sealed record ExtractResult(string Path, string Description);

/// <summary>
/// The Extract view: an image (from the project, or any PNG on disk) shown with a grid, where you
/// select cells or detected sprites and turn them into sprites, animated sprites, terrain textures
/// or a tileset. The source is never modified, so there's nothing to save.
/// </summary>
public sealed partial class ExtractTabViewModel : DocumentViewModel
{
	readonly UndoStack _undo = new();
	readonly string _path;
	List<PixelArea> _areas = new();

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }
	/// <summary>The image as loaded.</summary>
	public Image32 Original { get; }
	/// <summary>What gets extracted: the original, with the background colour keyed out when that's on.</summary>
	public Image32 Source { get; private set; }
	public WriteableBitmap Bitmap { get; private set; }
	/// <summary>True for a file from outside the project.</summary>
	public bool IsExternal { get; }

	/// <summary>Camera, kept per tab.</summary>
	public Point Center { get; set; }
	public double Zoom { get; set; } = 2;
	public bool CameraInitialised { get; set; }

	/// <summary>Redraw the canvas.</summary>
	public event Action? Changed;

	public ExtractTabViewModel(MainViewModel main, ProjectSession session, string path, Image32 image, bool external)
	{
		Main = main;
		Session = session;
		_path = path;
		IsExternal = external;
		Original = image;
		Source = image;
		Bitmap = AssetStore.ToBitmap(image);
		var project = session.Project;
		Libraries = project.SpriteLibraries;
		TerrainSets = project.TerrainSets;
		_library = Libraries.FirstOrDefault();
		_terrainSet = TerrainSets.FirstOrDefault();
		_name = Project.MakeId(System.IO.Path.GetFileNameWithoutExtension(path), []).Replace('-', '_');

		// a project tileset brings its own grid; otherwise the map cell size
		if (project.Tilesets.FirstOrDefault(t => t.Image == path) is { } tileset)
			(_cellWidth, _cellHeight, _offsetX, _offsetY, _gapX, _gapY) = (tileset.TileWidth, tileset.TileHeight, tileset.Margin, tileset.Margin, tileset.Spacing, tileset.Spacing);
		else
			_cellWidth = _cellHeight = main.ActiveTab?.Map.TileSize ?? 16;

		if (Extraction.GuessBackground(image) is { } bg)
		{
			BackgroundColor = bg;
			_keyBackground = true;
			ApplyBackground();
		}
		_undo.Changed += () => Main.OnTabChanged(this);
	}

	// ---------------------------------------------------------------- document

	public override string Path => _path;
	public override string Title => "Extract: " + System.IO.Path.GetFileName(_path);
	public override bool IsDirty => false;
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.Extract");
	public override string Breadcrumb => IsExternal ? $"{_path} (outside the project)" : _path;
	public override Task SaveAsync() => Task.CompletedTask;
	public override void Close()
	{
	}

	public string SizeText => $"{Original.Width} × {Original.Height} px";

	// ---------------------------------------------------------------- grid

	[ObservableProperty] private int _cellWidth;
	[ObservableProperty] private int _cellHeight;
	[ObservableProperty] private int _offsetX;
	[ObservableProperty] private int _offsetY;
	[ObservableProperty] private int _gapX;
	[ObservableProperty] private int _gapY;
	/// <summary>Selections snap to grid cells; off: free pixel rectangles.</summary>
	[ObservableProperty] private bool _snapToGrid = true;
	[ObservableProperty] private bool _showGrid = true;

	public ImageGrid Grid => new(Math.Max(1, CellWidth), Math.Max(1, CellHeight), Math.Max(0, OffsetX), Math.Max(0, OffsetY), Math.Max(0, GapX), Math.Max(0, GapY));
	public string GridText => $"{Grid.Columns(Original.Width)} × {Grid.Rows(Original.Height)} cells";

	partial void OnCellWidthChanged(int value) => GridChanged();
	partial void OnCellHeightChanged(int value) => GridChanged();
	partial void OnOffsetXChanged(int value) => GridChanged();
	partial void OnOffsetYChanged(int value) => GridChanged();
	partial void OnGapXChanged(int value) => GridChanged();
	partial void OnGapYChanged(int value) => GridChanged();
	partial void OnShowGridChanged(bool value) => Changed?.Invoke();

	void GridChanged()
	{
		OnPropertyChanged(nameof(Grid));
		OnPropertyChanged(nameof(GridText));
		RefreshOutput();
		Changed?.Invoke();
	}

	/// <summary>Uses a common sprite size: 8, 16, 24, 32, 48 or 64.</summary>
	[RelayCommand]
	void SetCellSize(string size)
	{
		if (int.TryParse(size, out int s))
			(CellWidth, CellHeight) = (s, s);
	}

	// ---------------------------------------------------------------- background

	[ObservableProperty] private bool _keyBackground;
	public Rgba? BackgroundColor { get; private set; }
	public IBrush BackgroundSwatch => BackgroundColor is { } c ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) : Brushes.Transparent;
	public bool HasBackgroundColor => BackgroundColor != null;
	public string BackgroundText => BackgroundColor is { } c ? c.ToHex() : "Alt+click a colour";

	partial void OnKeyBackgroundChanged(bool value) => ApplyBackground();

	/// <summary>Makes a colour (Alt+click in the image) the transparent background.</summary>
	public void PickBackground(int x, int y)
	{
		if (x < 0 || y < 0 || x >= Original.Width || y >= Original.Height)
			return;
		BackgroundColor = Original.Get(x, y) with { A = 255 };
		if (KeyBackground)
			ApplyBackground();
		else
			KeyBackground = true;
		Main.Status = $"{BackgroundColor.Value.ToHex()} is now transparent.";
	}

	void ApplyBackground()
	{
		Source = KeyBackground && BackgroundColor is { } c ? Extraction.KeyOut(Original, c) : Original;
		Bitmap = AssetStore.ToBitmap(Source);
		foreach (var n in new[] { nameof(Bitmap), nameof(BackgroundSwatch), nameof(HasBackgroundColor), nameof(BackgroundText) })
			OnPropertyChanged(n);
		RebuildAreaItems();
		Changed?.Invoke();
	}

	// ---------------------------------------------------------------- selection

	public ObservableCollection<ExtractArea> Areas { get; } = new();
	[ObservableProperty] private ExtractArea? _selectedArea;
	public IReadOnlyList<PixelArea> AreaList => _areas;
	public bool HasAreas => _areas.Count > 0;
	public string SelectionText => _areas.Count switch
	{
		0 => "Nothing selected",
		1 => "1 area",
		var n => $"{n} areas",
	};

	partial void OnSelectedAreaChanged(ExtractArea? value) => Changed?.Invoke();

	/// <summary>Replaces the selection (one undo step).</summary>
	public void SetAreas(IEnumerable<PixelArea> areas, string name = "Select")
	{
		var before = _areas;
		var after = areas.Where(a => !a.IsEmpty).Distinct().ToList();
		if (before.SequenceEqual(after))
			return;
		_undo.Execute(new ActionCommand(name, () => ApplyAreas(after), () => ApplyAreas(before)));
	}

	public void AddAreas(IEnumerable<PixelArea> areas) =>
		SetAreas(_areas.Concat(areas.Where(a => !_areas.Contains(a))), "Add to selection");

	public void RemoveArea(PixelArea area) => SetAreas(_areas.Where(a => a != area), "Remove from selection");

	void ApplyAreas(List<PixelArea> areas)
	{
		_areas = areas;
		RebuildAreaItems();
		Changed?.Invoke();
	}

	void RebuildAreaItems()
	{
		var keep = SelectedArea?.Area;
		Areas.Clear();
		for (int i = 0; i < _areas.Count; i++)
			Areas.Add(new ExtractArea(i + 1, _areas[i], i < 200 ? AssetStore.ToBitmap(Extraction.Crop(Source, _areas[i])) : null));
		SelectedArea = Areas.FirstOrDefault(a => a.Area == keep);
		foreach (var n in new[] { nameof(HasAreas), nameof(SelectionText), nameof(AreaList) })
			OnPropertyChanged(n);
		RefreshOutput();
	}

	/// <summary>The selected area under a pixel (topmost = last), if any.</summary>
	public PixelArea? AreaAt(int x, int y)
	{
		for (int i = _areas.Count - 1; i >= 0; i--)
			if (_areas[i].Contains(x, y))
				return _areas[i];
		return null;
	}

	[RelayCommand]
	void ClearSelection() => SetAreas([], "Clear selection");

	/// <summary>Selects every grid cell that has something in it.</summary>
	[RelayCommand]
	void SelectAllCells()
	{
		var g = Grid;
		var cells = new List<PixelArea>();
		for (int r = 0; r < g.Rows(Source.Height); r++)
			for (int c = 0; c < g.Columns(Source.Width); c++)
				if (!Extraction.IsEmpty(Source, g.Cell(c, r)))
					cells.Add(g.Cell(c, r));
		SetAreas(cells, "Select all cells");
		Main.Status = cells.Count == 0 ? "Every cell is empty: check the grid size." : $"Selected {cells.Count} cells that have something in them.";
	}

	/// <summary>Finds the separate sprites on the sheet, for sheets without a regular grid.</summary>
	[RelayCommand]
	void DetectSprites()
	{
		var found = Extraction.DetectSprites(Source, gap: Math.Max(0, DetectGap));
		if (found.Count == 0)
		{
			Main.Status = KeyBackground || BackgroundColor == null
				? "No sprites found: the image has no transparent background."
				: "No sprites found. Turn on the transparent background colour (Alt+click it in the image).";
			return;
		}
		// the sprites don't follow a grid, so neither does the selection
		SnapToGrid = false;
		ShowGrid = false;
		SetAreas(found, "Detect sprites");
		Main.Status = $"Found {found.Count} sprites. Click one to inspect it, Ctrl+click to drop it.";
	}

	/// <summary>Pixels between parts that still count as one sprite when detecting.</summary>
	[ObservableProperty] private int _detectGap = 2;

	[RelayCommand]
	void RemoveSelectedArea()
	{
		if (SelectedArea is { } a)
			RemoveArea(a.Area);
	}

	/// <summary>Moves the selected area earlier or later (frame order).</summary>
	[RelayCommand]
	void MoveArea(string direction)
	{
		if (SelectedArea is not { } item)
			return;
		int i = _areas.IndexOf(item.Area), j = direction == "up" ? i - 1 : i + 1;
		if (i < 0 || j < 0 || j >= _areas.Count)
			return;
		var list = _areas.ToList();
		(list[i], list[j]) = (list[j], list[i]);
		SetAreas(list, "Reorder");
		SelectedArea = Areas.FirstOrDefault(a => a.Area == item.Area);
	}

	// ---------------------------------------------------------------- output

	[ObservableProperty] private ExtractMode _mode;
	public bool IsSpriteMode => Mode == ExtractMode.Sprite;
	public bool IsAnimationMode => Mode == ExtractMode.Animation;
	public bool IsTextureMode => Mode == ExtractMode.Texture;
	public bool IsTilesetMode => Mode == ExtractMode.Tileset;

	/// <summary>A drag over several grid cells selects each cell separately (frames, a batch of sprites) instead of one area.</summary>
	[ObservableProperty] private bool _splitCells;

	[ObservableProperty] private string _name;
	public IReadOnlyList<SpriteLibrary> Libraries { get; }
	[ObservableProperty] private SpriteLibrary? _library;
	public bool HasLibraries => Libraries.Count > 0;
	/// <summary>Sprite mode: every area becomes its own sprite (otherwise all of them together become one).</summary>
	[ObservableProperty] private bool _separate = true;
	/// <summary>Sprite mode: cut away transparent edges.</summary>
	[ObservableProperty] private bool _trim = true;
	/// <summary>Animation mode: milliseconds per frame.</summary>
	[ObservableProperty] private int _frameDuration = 120;
	[ObservableProperty] private string _textureFolder = "textures";
	public IReadOnlyList<TerrainSet> TerrainSets { get; }
	[ObservableProperty] private TerrainSet? _terrainSet;
	[ObservableProperty] private bool _addAsTerrain = true;
	[ObservableProperty] private string _tilesetFolder = "tilesets";
	[ObservableProperty] private bool _skipEmptyTiles = true;

	public ObservableCollection<ExtractResult> Results { get; } = new();
	public bool HasResults => Results.Count > 0;

	partial void OnModeChanged(ExtractMode value)
	{
		foreach (var n in new[] { nameof(IsSpriteMode), nameof(IsAnimationMode), nameof(IsTextureMode), nameof(IsTilesetMode) })
			OnPropertyChanged(n);
		// frames are usually a row of cells; a texture or a big sprite is one area
		SplitCells = value == ExtractMode.Animation;
		RefreshOutput();
		Changed?.Invoke();
	}

	[RelayCommand]
	void SetMode(string mode)
	{
		if (Enum.TryParse<ExtractMode>(mode, out var m))
			Mode = m;
	}

	partial void OnNameChanged(string value) => RefreshOutput();
	partial void OnLibraryChanged(SpriteLibrary? value) => RefreshOutput();
	partial void OnSeparateChanged(bool value) => RefreshOutput();
	partial void OnTrimChanged(bool value) => RefreshOutput();
	partial void OnFrameDurationChanged(int value) => RefreshOutput();
	partial void OnTextureFolderChanged(string value) => RefreshOutput();
	partial void OnTilesetFolderChanged(string value) => RefreshOutput();
	partial void OnSkipEmptyTilesChanged(bool value) => RefreshOutput();

	string Stem => Name.Trim().Replace(' ', '_') is { Length: > 0 } n ? n : "extracted";

	/// <summary>The areas to cut out for sprites (trimmed when that's on, empty ones dropped).</summary>
	List<PixelArea> SpriteAreas()
	{
		IEnumerable<PixelArea> areas = Separate || _areas.Count <= 1 ? _areas : [Union(_areas)];
		return areas.Select(a => Trim ? Extraction.Trim(Source, a) : a).Where(a => !a.IsEmpty).ToList();
	}

	static PixelArea Union(IReadOnlyList<PixelArea> areas)
	{
		int x0 = areas.Min(a => a.X), y0 = areas.Min(a => a.Y);
		return new PixelArea(x0, y0, areas.Max(a => a.Right) - x0, areas.Max(a => a.Bottom) - y0);
	}

	/// <summary>Tileset mode: the grid cells inside the selection (or the whole sheet), empty ones skipped if wanted.</summary>
	List<PixelArea> TileCells()
	{
		var g = Grid;
		var cells = new List<PixelArea>();
		for (int r = 0; r < g.Rows(Source.Height); r++)
			for (int c = 0; c < g.Columns(Source.Width); c++)
			{
				var cell = g.Cell(c, r);
				if (_areas.Count > 0 && !_areas.Any(a => a.Intersect(cell) == cell))
					continue;
				if (SkipEmptyTiles && Extraction.IsEmpty(Source, cell))
					continue;
				cells.Add(cell);
			}
		return cells;
	}

	/// <summary>Columns of the new tileset: as many as the selection's (or the sheet's) grid has.</summary>
	int TileColumns(List<PixelArea> cells) => Math.Max(1, cells.Count == 0 ? 1 : cells.GroupBy(c => c.Y).Max(g => g.Count()));

	// previews
	[ObservableProperty] private Bitmap? _previewBitmap;
	[ObservableProperty] private IReadOnlyList<Rect>? _previewFrames;
	[ObservableProperty] private IReadOnlyList<int>? _previewDurations;
	[ObservableProperty] private int _previewRevision;
	[ObservableProperty] private string _outputText = "";
	[ObservableProperty] private string _previewNote = "";
	public bool CanExtract => Mode switch
	{
		ExtractMode.Sprite or ExtractMode.Animation => Library != null && _areas.Count > 0,
		ExtractMode.Texture => _areas.Count > 0,
		_ => Grid.IsValid,
	};

	/// <summary>Updates the preview and the "will write" text for the mode and selection.</summary>
	void RefreshOutput()
	{
		PreviewFrames = null;
		PreviewDurations = null;
		PreviewNote = "";
		string folder = Library?.Folder.Trim('/') ?? "sprites";
		switch (Mode)
		{
			case ExtractMode.Sprite:
			{
				var areas = SpriteAreas();
				PreviewBitmap = areas.Count > 0 ? AssetStore.ToBitmap(Extraction.Crop(Source, areas[0])) : null;
				OutputText = Library == null ? "Add an image library first (Project Settings › Image libraries)."
					: areas.Count switch
					{
						0 => "Select sprites: click or drag over cells, or Detect sprites.",
						1 => $"Writes {folder}/{Stem}.png ({areas[0].Width} × {areas[0].Height})",
						var n => $"Writes {n} sprites, {folder}/{Stem}_1.png … {Stem}_{n}.png",
					};
				if (areas.Count > 1)
					PreviewNote = "The first one is shown; every area is listed below.";
				break;
			}
			case ExtractMode.Animation when _areas.Count > 0:
			{
				var strip = Extraction.Strip(Source, _areas, out int fw, out int fh);
				PreviewBitmap = AssetStore.ToBitmap(strip);
				PreviewFrames = Enumerable.Range(0, _areas.Count).Select(i => new Rect(i * fw, 0, fw, fh)).ToList();
				PreviewDurations = Enumerable.Repeat(Math.Max(10, FrameDuration), _areas.Count).ToList();
				OutputText = Library == null ? "Add an image library first (Project Settings › Image libraries)."
					: $"Writes {folder}/{Stem}.png: {_areas.Count} frames of {fw} × {fh}, {1000.0 / Math.Max(10, FrameDuration):0.#} fps";
				if (_areas.Select(a => (a.Width, a.Height)).Distinct().Count() > 1)
					PreviewNote = "Frames differ in size: they're bottom-centred in equal cells.";
				break;
			}
			case ExtractMode.Animation:
				PreviewBitmap = null;
				OutputText = "Select the frames in order: drag over a row of cells, Ctrl+click to add more.";
				break;
			case ExtractMode.Texture when _areas.Count > 0:
			{
				var area = Union(_areas);
				var tex = Extraction.Crop(Source, area);
				var tiled = new Image32(tex.Width * 3, tex.Height * 3);
				for (int y = 0; y < 3; y++)
					for (int x = 0; x < 3; x++)
						tiled.DrawImage(tex, x * tex.Width, y * tex.Height);
				PreviewBitmap = AssetStore.ToBitmap(tiled);
				double seams = Extraction.SeamScore(Source, area);
				PreviewNote = seams <= 1.5 ? "Shown repeated 3 × 3. Tiles smoothly." : "Shown repeated 3 × 3. The seams show: touch it up in the pixel editor (Seamless mode).";
				OutputText = $"Writes {TextureFolder.Trim('/')}/{Stem}.png ({area.Width} × {area.Height})"
				             + (AddAsTerrain && TerrainSet != null ? $" and adds the terrain \"{Name.Trim()}\" to {TerrainSet.Name}" : "");
				break;
			}
			case ExtractMode.Texture:
				PreviewBitmap = null;
				OutputText = "Select the area to use as a texture.";
				break;
			case ExtractMode.Tileset:
			{
				var cells = TileCells();
				PreviewBitmap = cells.Count > 0 ? AssetStore.ToBitmap(Extraction.Pack(Source, cells, TileColumns(cells), Grid.CellWidth, Grid.CellHeight)) : null;
				OutputText = cells.Count == 0 ? "No tiles: check the grid."
					: $"Writes {TilesetFolder.Trim('/')}/{Project.MakeId(Stem, [])}.png: {cells.Count} tiles of {Grid.CellWidth} × {Grid.CellHeight}, and adds the tileset";
				PreviewNote = _areas.Count == 0 ? "No selection: uses the whole sheet." : "Uses the cells inside the selection.";
				break;
			}
		}
		PreviewRevision++;
		OnPropertyChanged(nameof(CanExtract));
	}

	[RelayCommand]
	async Task Extract()
	{
		if (!CanExtract)
		{
			Main.Status = OutputText;
			return;
		}
		var s = Session;
		var written = new List<ExtractResult>();
		bool projectChanged = false;
		try
		{
			switch (Mode)
			{
				case ExtractMode.Sprite:
				{
					var areas = SpriteAreas();
					for (int i = 0; i < areas.Count; i++)
					{
						var path = await s.Workspace.UniquePathAsync(Library!.Folder, areas.Count > 1 ? $"{Stem}_{i + 1}" : Stem, ".png");
						await s.Workspace.WriteAsync(path, Png.Encode(Extraction.Crop(Source, areas[i])));
						written.Add(new ExtractResult(path, $"sprite, {areas[i].Width} × {areas[i].Height}"));
					}
					break;
				}
				case ExtractMode.Animation:
				{
					var strip = Extraction.Strip(Source, _areas, out int fw, out int fh);
					var path = await s.Workspace.UniquePathAsync(Library!.Folder, Stem, ".png");
					await s.Workspace.WriteAsync(path, Png.Encode(strip));
					s.Project.SpriteSheets.RemoveAll(x => x.Path == path);
					s.Project.SpriteSheets.Add(new SpriteSheet
					{
						Path = path, FrameWidth = fw, FrameHeight = fh,
						Durations = Enumerable.Repeat(Math.Max(10, FrameDuration), _areas.Count).ToList(),
					});
					projectChanged = true;
					written.Add(new ExtractResult(path, $"animated sprite, {_areas.Count} frames"));
					break;
				}
				case ExtractMode.Texture:
				{
					var area = Union(_areas);
					var tex = Extraction.Crop(Source, area);
					var path = await s.Workspace.UniquePathAsync(TextureFolder, Stem, ".png");
					await s.Workspace.WriteAsync(path, Png.Encode(tex));
					written.Add(new ExtractResult(path, $"texture, {area.Width} × {area.Height}"));
					if (AddAsTerrain && TerrainSet != null)
					{
						TerrainSet.Terrains.Add(new TerrainDef { Name = Name.Trim().Length > 0 ? Name.Trim() : Stem, Style = TerrainStyle.Texture, Texture = path, Color = Average(tex) });
						s.MarkSetChanged(TerrainSet); // saved in the set's own file
						projectChanged = true;
						written.Add(new ExtractResult(path, $"terrain in {TerrainSet.Name}"));
					}
					break;
				}
				case ExtractMode.Tileset:
				{
					var cells = TileCells();
					var packed = Extraction.Pack(Source, cells, TileColumns(cells), Grid.CellWidth, Grid.CellHeight);
					var path = await s.Workspace.UniquePathAsync(TilesetFolder, Project.MakeId(Stem, []), ".png");
					await s.Workspace.WriteAsync(path, Png.Encode(packed));
					s.Project.Tilesets.Add(new Tileset
					{
						Id = Project.MakeId(Stem, s.Project.Tilesets.Select(t => t.Id)),
						Name = Name.Trim().Length > 0 ? Name.Trim() : Stem,
						Image = path,
						TileWidth = Grid.CellWidth,
						TileHeight = Grid.CellHeight,
					});
					projectChanged = true;
					written.Add(new ExtractResult(path, $"tileset, {cells.Count} tiles"));
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Main.Status = $"Extracting failed: {ex.Message}";
			return;
		}
		if (written.Count == 0)
		{
			Main.Status = "Nothing to extract: the selected areas are empty.";
			return;
		}
		await Main.OnExtractedAsync(written.Select(w => w.Path).Distinct().ToList(), projectChanged);
		Results.Clear();
		foreach (var w in written)
			Results.Add(w);
		OnPropertyChanged(nameof(HasResults));
		Main.Status = written.Count == 1 ? $"Wrote {written[0].Path}" : $"Wrote {written.Select(w => w.Path).Distinct().Count()} files to {System.IO.Path.GetDirectoryName(written[0].Path)}";
	}

	static Rgba Average(Image32 img) => img.AverageColor();

	[RelayCommand]
	async Task OpenResult(ExtractResult? result)
	{
		if (result != null)
			await Main.OpenImageAsync(result.Path);
	}

	public void NotifyChanged() => Changed?.Invoke();
}
