using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

public sealed record TerrainItem(byte Value, string Name, IBrush Swatch, string Style, bool Solid = false);

public sealed class SpriteItem(string path, ProjectSession session) : ViewModelBase
{
	public string Path => path;
	public string Name => System.IO.Path.GetFileNameWithoutExtension(path);
	public IImage? Bitmap => session.SpriteThumbnail(path);
	public bool IsAnimated => session.Project.SpriteSheet(path) is { FrameCount: > 1 };
	public void Refresh() => OnPropertyChanged(nameof(Bitmap));
}

/// <summary>A saved stamp in the tiles palette.</summary>
public sealed partial class SavedStampItem(PaletteViewModel palette, SavedStamp stamp, Avalonia.Media.Imaging.Bitmap? picture) : ViewModelBase
{
	public string Name => stamp.Name;
	public Avalonia.Media.Imaging.Bitmap? Picture => picture;
	public string Tip => $"{stamp.Name} ({stamp.Width} × {stamp.Height})";

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	void Use() => palette.UseSavedStamp(stamp);

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	void Remove() => palette.RemoveSavedStamp(stamp);
}

/// <summary>
/// The palette tool window: what the active layer paints with. Terrains of a terrain layer's set,
/// a tile stamp cut from a tileset, or a sprite from a sprite library.
/// </summary>
public sealed partial class PaletteViewModel : ViewModelBase
{
	readonly MainViewModel _main;

	public PaletteViewModel(MainViewModel main) => _main = main;

	ProjectSession? Session => _main.Session;
	// the current map's, so the palette stays put while another tab is open
	Layer? ActiveLayer => _main.CurrentMap?.ActiveLayer;

	public bool IsTerrain => ActiveLayer is TerrainLayer;
	public bool IsTiles => ActiveLayer is TileLayer;
	bool ShapesMode => _main.ActiveToolGroup == Plugins.ToolGroups.Shapes;
	public bool IsObjects => ActiveLayer is ObjectLayer && !ShapesMode;
	public bool IsShapes => ActiveLayer is ObjectLayer && ShapesMode;
	public bool IsEmpty => ActiveLayer is not (TerrainLayer or TileLayer or ObjectLayer);
	public string Title => ActiveLayer switch
	{
		TerrainLayer => "Terrains",
		TileLayer => "Tiles",
		ObjectLayer when ShapesMode => "Shapes",
		ObjectLayer => "Sprites",
		_ => "Palette",
	};

	/// <summary>The tool mode changed (Sprites and Shapes share object layers but not the palette).</summary>
	public void OnModeChanged()
	{
		foreach (var name in new[] { nameof(IsObjects), nameof(IsShapes), nameof(Title) })
			OnPropertyChanged(name);
	}
	/// <summary>The Project Settings page that edits what this palette shows.</summary>
	public string SettingsPage => ActiveLayer switch
	{
		TerrainLayer => "Terrain sets",
		TileLayer => "Tilesets",
		_ => "Image libraries",
	};

	public string EmptyText => ActiveLayer switch
	{
		ImageLayer => "Image layers have nothing to paint. Pick the image in Properties.",
		GroupLayer => "A group holds layers: select one of them to paint on it. The group's visibility, opacity, offset, parallax and tint apply to all of them.",
		null => "Open a map and select a layer.",
		_ => $"{Core.Plugins.Registry.For(ActiveLayer).DisplayName}: use its tools and the settings in Properties.",
	};

	// ---------------- terrain ----------------

	public ObservableCollection<TerrainItem> Terrains { get; } = new();
	[ObservableProperty] private TerrainItem? _selectedTerrain;
	public string TerrainSetName => ActiveLayer is TerrainLayer t ? Session?.Project.TerrainSet(t.TerrainSetId)?.Name ?? "(missing set)" : "";

	/// <summary>Stored value painted by the brush (terrain index + 1).</summary>
	public byte PaintTerrain => SelectedTerrain?.Value ?? 1;

	public void SelectTerrain(byte value)
	{
		if (Terrains.FirstOrDefault(t => t.Value == value) is { } item)
			SelectedTerrain = item;
	}

	// ---------------- tiles ----------------

	/// <summary>Grid tilesets, then image libraries (each image a tile, still or animated).</summary>
	public IReadOnlyList<Tileset> Tilesets
	{
		get
		{
			var now = Session is { } s
				? s.Project.Tilesets.Concat(s.Project.SpriteLibraries.Select(l => s.Project.Tileset(Tileset.LibraryPrefix + l.Id)).OfType<Tileset>()).ToList()
				: [];
			// the same list while nothing changed, so the picker keeps its selection
			if (!now.SequenceEqual(_tilesets))
				_tilesets = now;
			return _tilesets;
		}
	}
	List<Tileset> _tilesets = new();
	/// <summary>The selection can become a terrain's texture (tiles, an image library tile or a sprite).</summary>
	public bool CanMakeTerrain => IsTiles || IsObjects;

	/// <summary>The selected tileset is an image library: its images are listed instead of a grid.</summary>
	public bool IsCollection => SelectedTileset?.IsCollection == true;
	/// <summary>The images of an image library tileset.</summary>
	public ObservableCollection<SpriteItem> LibraryTiles { get; } = new();
	[ObservableProperty] private SpriteItem? _selectedLibraryTile;
	[ObservableProperty] private Tileset? _selectedTileset;
	[ObservableProperty] private Bitmap? _tilesetBitmap;
	[ObservableProperty] private PixelRect _tileSelection = new(0, 0, 1, 1);

	/// <summary>The current stamp; its cells refer to <see cref="StampTilesets"/> by position.</summary>
	public TileStamp? Stamp { get; private set; }
	public IReadOnlyList<string> StampTilesets { get; private set; } = [];
	public string StampText => Stamp is { } s ? $"{s.Width} × {s.Height}" : "none";
	public bool HasTilesets => Tilesets.Count > 0;

	partial void OnSelectedTilesetChanged(Tileset? value)
	{
		TilesetBitmap = value is { IsCollection: false } ? Session?.Assets.Bitmap(value.Image) : null;
		TileSelection = new PixelRect(0, 0, 1, 1);
		OnPropertyChanged(nameof(IsCollection));
		if (value?.Library != null)
			_ = LoadLibraryTilesAsync();
		else
			UpdateStampFromSelection();
	}

	async Task LoadLibraryTilesAsync()
	{
		var keep = SelectedLibraryTile?.Path;
		LibraryTiles.Clear();
		if (SelectedTileset?.Library is not { } lib || Session is not { } s)
			return;
		var paths = await s.SpritesAsync(lib);
		await s.Assets.EnsureAsync(paths);
		foreach (var p in paths)
			LibraryTiles.Add(new SpriteItem(p, s));
		SelectedLibraryTile = LibraryTiles.FirstOrDefault(t => t.Path == keep) ?? LibraryTiles.FirstOrDefault();
		UpdateStampFromSelection();
	}

	partial void OnSelectedLibraryTileChanged(SpriteItem? value)
	{
		UpdateStampFromSelection();
		RefreshCollision();
	}

	partial void OnTileSelectionChanged(PixelRect value)
	{
		UpdateStampFromSelection();
		RefreshCollision();
	}

	/// <summary>The one tile selected in the palette (its class, probability and properties show in Properties).</summary>
	[ObservableProperty] private TileInspectorViewModel? _tileInspector;

	internal void RefreshTileInspector()
	{
		(Tileset set, int tile)? one = null;
		if (IsTiles && SelectedTileset is { } ts)
		{
			if (ts.IsCollection && SelectedLibraryTile is { } lt && ts.Library!.TileId(lt.Path, add: false) is var id and >= 0)
				one = (ts, id);
			else if (!ts.IsCollection && TileSelection is { Width: 1, Height: 1 } r && Session?.Assets.Image(ts.Image) is { } img)
				one = (ts, r.Y * ts.Columns(img.Width) + r.X);
		}
		if (one is { } o && (TileInspector?.Tileset != o.set || TileInspector.Tile != o.tile))
			TileInspector = new TileInspectorViewModel(_main, o.set, o.tile);
		else if (one == null)
			TileInspector = null;
	}

	/// <summary>The stamp's weights again (a tile's probability changed).</summary>
	public void RefreshStampWeights()
	{
		if (Stamp is { } s && StampTilesets.Count > 0)
			Stamp = WithWeights(s, StampTilesets);
	}

	/// <summary>The stamp with each cell's probability (from its tile), for random painting.</summary>
	TileStamp WithWeights(TileStamp stamp, IReadOnlyList<string> tilesets)
	{
		if (Session is not { } s)
			return stamp;
		var weights = new float[stamp.Cells.Length];
		bool any = false;
		for (int i = 0; i < weights.Length; i++)
		{
			uint c = stamp.Cells[i];
			int set = TileLayer.SetOf(c);
			weights[i] = c != 0 && set >= 0 && set < tilesets.Count && s.Project.Tileset(tilesets[set]) is { } ts ? ts.ProbabilityOf(TileLayer.TileOf(c)) : 1;
			any |= Math.Abs(weights[i] - 1) > 1e-6;
		}
		return any ? new TileStamp(stamp.Width, stamp.Height, stamp.Cells) { Weights = weights } : stamp;
	}

	/// <summary>Turns the stamp a quarter ("cw" or "ccw"); its tiles turn with it.</summary>
	[CommunityToolkit.Mvvm.Input.RelayCommand]
	void TurnStamp(string? direction)
	{
		if (Stamp is { } s)
			SetPickedStamp(s.Turned(direction != "ccw"), StampTilesets);
	}

	// ---------------- saved stamps ----------------

	public ObservableCollection<SavedStampItem> SavedStamps { get; } = new();
	public bool HasSavedStamps => SavedStamps.Count > 0;

	void RebuildSavedStamps()
	{
		SavedStamps.Clear();
		if (Session is { } s)
			foreach (var st in s.Project.Stamps)
				SavedStamps.Add(new SavedStampItem(this, st, StampPicture(st)));
		OnPropertyChanged(nameof(HasSavedStamps));
	}

	/// <summary>A small picture of a saved stamp (its tiles, first frame).</summary>
	internal Avalonia.Media.Imaging.Bitmap? StampPicture(SavedStamp st)
	{
		if (Session is not { } s)
			return null;
		var sets = st.Tilesets.Select(id => s.Project.Tileset(id)).ToList();
		int tw = sets.OfType<Tileset>().Select(t => t.IsCollection ? 16 : t.TileWidth).DefaultIfEmpty(16).Max();
		int th = sets.OfType<Tileset>().Select(t => t.IsCollection ? 16 : t.TileHeight).DefaultIfEmpty(16).Max();
		var img = new Core.Imaging.Image32(Math.Max(1, st.Width * tw), Math.Max(1, st.Height * th));
		for (int y = 0; y < st.Height; y++)
			for (int x = 0; x < st.Width; x++)
			{
				uint c = st.Cells[y * st.Width + x];
				int set = TileLayer.SetOf(c);
				if (c == 0 || set < 0 || set >= sets.Count || sets[set] is not { } ts || ts.Source(TileLayer.TileOf(c), s.Assets) is not { } src
				    || s.Assets.Image(src.Image) is not { } atlas)
					continue;
				img.DrawRegion(atlas, src.X, src.Y, src.Width, src.Height, x * tw, (y + 1) * th - src.Height,
					(c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
			}
		return Services.AssetStore.ToBitmap(img);
	}

	/// <summary>Keeps the current stamp for later, under a name.</summary>
	[CommunityToolkit.Mvvm.Input.RelayCommand]
	async Task SaveStamp()
	{
		if (Stamp is not { } stamp || Session is not { } s)
		{
			_main.Status = "Pick tiles first (or copy them from the map with Select, Ctrl+C).";
			return;
		}
		var name = await _main.AskText("Save stamp", "Name", $"Stamp {s.Project.Stamps.Count + 1}");
		if (string.IsNullOrWhiteSpace(name))
			return;
		s.Project.Stamps.Add(new SavedStamp { Name = name.Trim(), Width = stamp.Width, Height = stamp.Height, Tilesets = StampTilesets.ToList(), Cells = stamp.Cells.ToArray() });
		s.MarkChanged();
		RebuildSavedStamps();
		_main.Status = $"Saved the stamp {name.Trim()}: it's under Saved stamps in this palette, for every map of the project.";
	}

	internal void UseSavedStamp(SavedStamp st)
	{
		SetPickedStamp(new TileStamp(st.Width, st.Height, st.Cells.ToArray()), st.Tilesets);
		_main.Status = $"Stamp: {st.Name}";
	}

	internal void RemoveSavedStamp(SavedStamp st)
	{
		Session?.Project.Stamps.Remove(st);
		Session?.MarkChanged();
		RebuildSavedStamps();
	}

	void UpdateStampFromSelection()
	{
		if (SelectedTileset?.Library is { } lib)
		{
			// an image library: the selected image is the stamp (it gets a tile id the first time it's used)
			Stamp = null;
			if (SelectedLibraryTile is { } tile && Session is { } session)
			{
				int before = lib.Tiles.Count;
				int id = lib.TileId(tile.Path, add: true);
				if (lib.Tiles.Count != before)
					session.MarkChanged();
				Stamp = new TileStamp(1, 1, [TileLayer.Make(0, id)]);
				StampTilesets = [SelectedTileset.Id];
			}
			OnPropertyChanged(nameof(StampText));
			RefreshTileInspector();
			_main.OnPaletteChanged();
			return;
		}
		if (SelectedTileset is not { } set || Session?.Assets.Image(set.Image) is not { } img)
		{
			Stamp = null;
			OnPropertyChanged(nameof(StampText));
			return;
		}
		int cols = set.Columns(img.Width), rows = set.Rows(img.Height);
		var r = TileSelection;
		int x0 = Math.Clamp(r.X, 0, cols - 1), y0 = Math.Clamp(r.Y, 0, rows - 1);
		int w = Math.Clamp(r.Width, 1, cols - x0), h = Math.Clamp(r.Height, 1, rows - y0);
		Stamp = WithWeights(TileStamp.FromTileset(0, cols, x0, y0, w, h), [set.Id]);
		StampTilesets = [set.Id];
		OnPropertyChanged(nameof(StampText));
		RefreshTileInspector();
		_main.OnPaletteChanged();
	}

	/// <summary>Uses cells picked from the map as the stamp.</summary>
	public void SetPickedStamp(TileStamp stamp, IReadOnlyList<string> tilesets)
	{
		Stamp = stamp.Weights == null ? WithWeights(stamp, tilesets) : stamp;
		StampTilesets = tilesets.ToList();
		OnPropertyChanged(nameof(StampText));
		_main.OnPaletteChanged();
	}

	/// <summary>The stamp with its cells re-pointed at <paramref name="layer"/>'s tileset list (adding tilesets as needed).</summary>
	public TileStamp? StampFor(TileLayer layer)
	{
		if (Stamp is not { } s)
			return null;
		var cells = new uint[s.Cells.Length];
		for (int i = 0; i < cells.Length; i++)
		{
			uint c = s.Cells[i];
			int set = TileLayer.SetOf(c);
			if (c == 0 || set < 0 || set >= StampTilesets.Count)
				continue;
			cells[i] = TileLayer.Make(layer.LocalIndex(StampTilesets[set]), TileLayer.TileOf(c),
				(c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
		}
		return new TileStamp(s.Width, s.Height, cells) { Weights = s.Weights };
	}

	[RelayCommand]
	void FlipStamp(string? axis)
	{
		if (Stamp is { } s)
			SetPickedStamp(s.Flipped(axis != "y"), StampTilesets);
	}

	// ---------------- tiles as objects (object layers) ----------------

	/// <summary>The object palette shows a tileset: Place puts the selected tiles down as one tile object.</summary>
	[ObservableProperty] private bool _placeTiles;
	[ObservableProperty] private Tileset? _objectTileset;
	[ObservableProperty] private Bitmap? _objectTilesetBitmap;
	[ObservableProperty] private PixelRect _objectTileSelection = new(0, 0, 1, 1);
	/// <summary>Grid tilesets (image library tiles are sprites already).</summary>
	public IReadOnlyList<Tileset> GridTilesets => Session?.Project.Tilesets ?? (IReadOnlyList<Tileset>)[];

	partial void OnPlaceTilesChanged(bool value)
	{
		if (value && ObjectTileset == null)
			ObjectTileset = GridTilesets.FirstOrDefault();
		OnPropertyChanged(nameof(PlaceSprites));
		_main.OnPaletteChanged();
	}

	public bool PlaceSprites => !PlaceTiles;

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	void SetPlaceTiles(string mode) => PlaceTiles = mode == "tiles";

	partial void OnObjectTilesetChanged(Tileset? value)
	{
		ObjectTilesetBitmap = value != null ? Session?.Assets.Bitmap(value.Image) : null;
		ObjectTileSelection = new PixelRect(0, 0, 1, 1);
		if (value != null && Session != null)
			_ = Session.Assets.EnsureAsync([value.Image]).ContinueWith(_ => ObjectTilesetBitmap = Session?.Assets.Bitmap(value.Image), TaskScheduler.FromCurrentSynchronizationContext());
	}

	partial void OnObjectTileSelectionChanged(PixelRect value) => _main.OnPaletteChanged();

	/// <summary>
	/// The tiles to place as a tile object (tileset, top-left tile, block size in tiles, drawn size), or null
	/// when the object palette shows sprites.
	/// </summary>
	public (string tileset, int tile, int wide, int high, float w, float h)? ObjectTiles()
	{
		if (!PlaceTiles || ObjectTileset is not { } set || Session?.Assets.Image(set.Image) is not { } img)
			return null;
		int cols = set.Columns(img.Width), rows = set.Rows(img.Height);
		var r = ObjectTileSelection;
		int x = Math.Clamp(r.X, 0, cols - 1), y = Math.Clamp(r.Y, 0, rows - 1);
		int w = Math.Clamp(r.Width, 1, cols - x), h = Math.Clamp(r.Height, 1, rows - y);
		return (set.Id, y * cols + x, w, h, w * set.TileWidth + (w - 1) * set.Spacing, h * set.TileHeight + (h - 1) * set.Spacing);
	}

	// ---------------- sprites ----------------

	public IReadOnlyList<SpriteLibrary> Libraries => Session?.Project.SpriteLibraries ?? (IReadOnlyList<SpriteLibrary>)[];
	[ObservableProperty] private SpriteLibrary? _selectedLibrary;
	[ObservableProperty] private string _spriteFilter = "";
	[ObservableProperty] private SpriteItem? _selectedSprite;
	public ObservableCollection<SpriteItem> Sprites { get; } = new();
	public bool HasLibraries => Libraries.Count > 0;
	List<SpriteItem> _allSprites = new();

	partial void OnSelectedLibraryChanged(SpriteLibrary? value) => _ = LoadSpritesAsync();
	partial void OnSpriteFilterChanged(string value) => FilterSprites();
	partial void OnSelectedSpriteChanged(SpriteItem? value)
	{
		RefreshCollision();
		OnPropertyChanged(nameof(SpriteSetText));
		_main.OnPaletteChanged();
	}

	List<SpriteItem> _spriteSet = new();

	/// <summary>The sprites the place, scatter and line tools use: every selected one (Ctrl+click), or the current one.</summary>
	public IReadOnlyList<SpriteItem> SpriteSet => _spriteSet.Count > 1 ? _spriteSet : SelectedSprite is { } s ? [s] : [];

	public string SpriteSetText => SpriteSet.Count switch
	{
		0 => "No sprite",
		1 => SpriteSet[0].Name,
		var n => $"{n} sprites, mixed",
	};

	/// <summary>The palette's selection changed (several sprites can be selected with Ctrl/Shift).</summary>
	public void SetSpriteSelection(IEnumerable<SpriteItem> items)
	{
		_spriteSet = items.ToList();
		RefreshCollision();
		OnPropertyChanged(nameof(SpriteSetText));
		_main.OnPaletteChanged();
	}

	async Task LoadSpritesAsync()
	{
		_allSprites.Clear();
		if (SelectedLibrary is { } lib && Session is { } s)
		{
			var paths = await s.SpritesAsync(lib);
			await s.Assets.EnsureAsync(paths);
			_allSprites = paths.Select(p => new SpriteItem(p, s)).ToList();
		}
		FilterSprites();
	}

	void FilterSprites()
	{
		var keep = SelectedSprite?.Path;
		Sprites.Clear();
		foreach (var s in _allSprites)
			if (SpriteFilter.Length == 0 || s.Name.Contains(SpriteFilter, StringComparison.OrdinalIgnoreCase))
				Sprites.Add(s);
		SelectedSprite = Sprites.FirstOrDefault(s => s.Path == keep) ?? Sprites.FirstOrDefault();
	}

	// ---------------- collision ----------------

	/// <summary>Collision mode (the main window's toggle): the palette edits what blocks.</summary>
	public bool ShowCollision => _main.ShowCollision;
	/// <summary>Bumped when shapes change, so the tileset view redraws them.</summary>
	[ObservableProperty] private int _collisionRevision;
	public Bitmap? CollisionSource { get; private set; }
	public Avalonia.Rect CollisionSourceRect { get; private set; }
	public Collision CollisionShape { get; private set; }
	public string CollisionText { get; private set; } = "";
	public bool HasCollisionTarget => CollisionSource != null;

	public void OnCollisionModeChanged()
	{
		OnPropertyChanged(nameof(ShowCollision));
		RefreshCollision();
	}

	/// <summary>The tiles selected in the tileset (their ids).</summary>
	internal List<int> SelectedTileIds()
	{
		if (SelectedTileset is not { IsCollection: false } set || Session?.Assets.Image(set.Image) is not { } img)
			return [];
		int cols = set.Columns(img.Width);
		var r = TileSelection;
		var ids = new List<int>();
		for (int y = r.Y; y < r.Y + Math.Max(1, r.Height); y++)
			for (int x = r.X; x < r.X + Math.Max(1, r.Width); x++)
				ids.Add(y * cols + x);
		return ids;
	}

	/// <summary>The first selected tile or sprite, shown big in the collision editor.</summary>
	void RefreshCollision()
	{
		CollisionSource = null;
		CollisionText = "";
		if (ShowCollision && Session is { } s)
		{
			if (IsTiles && SelectedTileset is { } set && s.Assets.Image(set.Image) is { } img && SelectedTileIds() is { Count: > 0 } ids)
			{
				int cols = set.Columns(img.Width), id = ids[0];
				CollisionSource = TilesetBitmap;
				CollisionSourceRect = new Avalonia.Rect(set.Margin + id % cols * (set.TileWidth + set.Spacing), set.Margin + id / cols * (set.TileHeight + set.Spacing), set.TileWidth, set.TileHeight);
				CollisionShape = set.CollisionOf(id);
				CollisionText = ids.Count == 1 ? $"Tile {id}: {CollisionShape.Describe}" : $"{ids.Count} tiles: {CollisionShape.Describe} (the first)";
			}
			else if (CollisionImages is { Count: > 0 } sprites && s.Assets.Bitmap(sprites[0].Path) is { } bmp)
			{
				var path = sprites[0].Path;
				var (w, h) = s.SpriteSize(path);
				var frame = s.Project.SpriteSheet(path) is { } sheet ? sheet.FrameRect(0, bmp.PixelSize.Width) : (0, 0, w, h);
				CollisionSource = bmp;
				CollisionSourceRect = new Avalonia.Rect(frame.Item1, frame.Item2, frame.Item3, frame.Item4);
				CollisionShape = s.Project.SpriteCollision(path);
				CollisionText = sprites.Count == 1 ? $"{sprites[0].Name}: {CollisionShape.Describe}" : $"{sprites.Count} sprites: {CollisionShape.Describe} (the first)";
			}
		}
		// a single box or circle is redrawn as one; polygons and several shapes keep the mode picked
		if (CollisionDrawMode != "polygon" && CollisionShape.Kind is CollisionKind.Box or CollisionKind.Circle)
			CollisionDrawMode = CollisionShape.Kind == CollisionKind.Circle ? "circle" : "box";
		foreach (var n in new[] { nameof(CollisionSource), nameof(CollisionSourceRect), nameof(CollisionShape), nameof(CollisionText), nameof(HasCollisionTarget) })
			OnPropertyChanged(n);
	}

	/// <summary>
	/// Sets the kind of collision for every selected tile or sprite: "none", "solid", "walkable" (tiles), "box", "circle",
	/// or "footprint" (the bottom of a sprite). Box and circle keep a shape that's already there.
	/// </summary>
	[RelayCommand]
	async Task SetCollision(string kind)
	{
		if (Session is not { } s)
			return;
		if (kind == "polygon")
		{
			// a polygon is drawn point by point below; nothing changes until it's closed
			CollisionDrawMode = "polygon";
			_main.Status = "Click the polygon's points on the tile below; click the first point again (or double-click, or Enter) to close it. Right-click takes back a point.";
			return;
		}
		if (kind is "box" or "circle")
		{
			CollisionDrawMode = kind;
			// several shapes stay as they are: the button only picks what dragging draws
			if (CollisionShape.Kind == CollisionKind.Shapes)
			{
				_main.Status = $"Drag on the tile below to draw a {kind}; with Add shapes on (or Shift held) it joins the others.";
				return;
			}
		}
		Collision For(Collision current, int w, int h)
		{
			var box = current.Kind is CollisionKind.Box or CollisionKind.Circle ? current
				: current.Kind == CollisionKind.Shapes && current.Area(w, h) is var (ax, ay, aw, ah) && aw > 0 ? new Collision(CollisionKind.Box, ax, ay, aw, ah)
				: IsObjects ? Collision.Footprint(w, h) : new Collision(CollisionKind.Box, 0, 0, w, h);
			return kind switch
			{
				"solid" => Collision.Solid,
				"walkable" => new Collision(CollisionKind.Walkable),
				"box" => box with { Kind = CollisionKind.Box },
				"circle" => box with { Kind = CollisionKind.Circle },
				"footprint" => Collision.Footprint(w, h),
				_ => Collision.None,
			};
		}
		await Apply(For);
	}

	/// <summary>What drawing in the collision editor makes: "box", "circle" or "polygon".</summary>
	[ObservableProperty] private string _collisionDrawMode = "box";
	/// <summary>Drawn shapes join the ones there instead of replacing them (Shift flips it).</summary>
	[ObservableProperty] private bool _collisionAdding;

	public bool IsBoxMode => CollisionDrawMode == "box";
	public bool IsCircleMode => CollisionDrawMode == "circle";
	public bool IsPolygonMode => CollisionDrawMode == "polygon";

	partial void OnCollisionDrawModeChanged(string value)
	{
		OnPropertyChanged(nameof(IsBoxMode));
		OnPropertyChanged(nameof(IsCircleMode));
		OnPropertyChanged(nameof(IsPolygonMode));
	}

	/// <summary>Images whose collision the palette edits: the selected sprites, or an image library tile (it blocks like its sprite).</summary>
	IReadOnlyList<SpriteItem> CollisionImages =>
		IsObjects ? SpriteSet : IsTiles && IsCollection && SelectedLibraryTile is { } t ? [t] : [];

	/// <summary>A shape drawn in the collision editor, for every selected tile or sprite.</summary>
	public Task ApplyDrawnCollision(Collision shape) => Apply((_, _, _) => shape);

	async Task Apply(Func<Collision, int, int, Collision> change)
	{
		if (Session is not { } s)
			return;
		if (IsTiles && SelectedTileset is { } set)
			foreach (int id in SelectedTileIds())
			{
				var c = change(set.CollisionOf(id), set.TileWidth, set.TileHeight);
				if (c.Kind == CollisionKind.None)
					set.Collisions.Remove(id);
				else
					set.Collisions[id] = c;
			}
		else if (CollisionImages.Count > 0)
			foreach (var sprite in CollisionImages)
			{
				var (w, h) = s.SpriteSize(sprite.Path);
				var c = change(s.Project.SpriteCollision(sprite.Path), w, h);
				// sprites block or not: there's nothing below them to make walkable
				if (c.Kind is CollisionKind.None or CollisionKind.Walkable)
					s.Project.SpriteCollisions.Remove(sprite.Path);
				else
					s.Project.SpriteCollisions[sprite.Path] = c;
			}
		else
			return;
		await Committed();
	}

	/// <summary>Turns a terrain's "blocks" on or off (water, lava...).</summary>
	[RelayCommand]
	async Task ToggleTerrainSolid(TerrainItem? item)
	{
		if (item == null || Session is not { } s || ActiveLayer is not TerrainLayer t || s.Project.TerrainSet(t.TerrainSetId) is not { } set)
			return;
		var def = set.Terrains[item.Value - 1];
		def.Solid = !def.Solid;
		int i = Terrains.IndexOf(item);
		Terrains[i] = item with { Solid = def.Solid };
		SelectedTerrain = Terrains[i];
		s.MarkSetChanged(set, rerender: false); // saved in the set's own file
		await Committed();
	}

	async Task Committed()
	{
		Session!.MarkCollisionChanged();
		await _main.SaveProjectAsync();
		CollisionRevision++;
		RefreshCollision();
	}

	// ---------------- rebuild ----------------

	/// <summary>Refreshes everything for the current project and active layer.</summary>
	public void Rebuild()
	{
		RebuildSavedStamps();
		RebuildTemplates();
		RefreshTileInspector();
		var keepTerrain = SelectedTerrain?.Value;
		Terrains.Clear();
		if (ActiveLayer is TerrainLayer t && Session?.Project.TerrainSet(t.TerrainSetId) is { } set)
		{
			for (int i = 0; i < set.Terrains.Count; i++)
			{
				var def = set.Terrains[i];
				Terrains.Add(new TerrainItem((byte)(i + 1), def.Name, Swatch(def), def.Style == TerrainStyle.Animated ? "animated" : def.Texture != null ? "texture" : "colour", def.Solid));
			}
		}
		SelectedTerrain = Terrains.FirstOrDefault(x => x.Value == keepTerrain) ?? Terrains.FirstOrDefault();

		OnPropertyChanged(nameof(Tilesets));
		OnPropertyChanged(nameof(HasTilesets));
		if (SelectedTileset == null || !Tilesets.Contains(SelectedTileset))
			SelectedTileset = Tilesets.FirstOrDefault();
		else
			TilesetBitmap = Session?.Assets.Bitmap(SelectedTileset.Image);

		OnPropertyChanged(nameof(Libraries));
		OnPropertyChanged(nameof(HasLibraries));
		if (SelectedLibrary == null || !Libraries.Contains(SelectedLibrary))
			SelectedLibrary = Libraries.FirstOrDefault();
		else
			_ = LoadSpritesAsync(); // sprites may have been added, renamed or turned into sheets

		RefreshCollision();
		foreach (var name in new[] { nameof(CanMakeTerrain), nameof(IsTerrain), nameof(IsTiles), nameof(IsObjects), nameof(IsShapes), nameof(IsEmpty), nameof(Title), nameof(SettingsPage), nameof(EmptyText), nameof(TerrainSetName) })
			OnPropertyChanged(name);
	}

	/// <summary>Images finished loading: refresh thumbnails.</summary>
	public void OnAssetsLoaded()
	{
		if (SelectedTileset != null && TilesetBitmap == null)
		{
			TilesetBitmap = Session?.Assets.Bitmap(SelectedTileset.Image);
			UpdateStampFromSelection();
		}
		if (IsTerrain)
			Rebuild();
		foreach (var s in Sprites)
			s.Refresh();
	}

	IBrush Swatch(TerrainDef def)
	{
		if (def.Style == TerrainStyle.Animated)
			return new LinearGradientBrush
			{
				StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
				EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
				GradientStops = { new GradientStop(ToColor(def.Shallow), 0), new GradientStop(ToColor(def.Deep), 1) },
			};
		if (def.Texture != null && Session?.Assets.Bitmap(def.Texture) is { } bmp)
			return new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
		return new SolidColorBrush(ToColor(def.Color));
	}

	static Color ToColor(Core.Imaging.Rgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}
