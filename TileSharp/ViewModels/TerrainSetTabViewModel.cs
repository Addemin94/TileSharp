using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>A terrain to show the selected one against in the tile overview (0: any terrain, i.e. its pieces).</summary>
public sealed record OverChoice(byte Value, string Name, IBrush Swatch);

/// <summary>
/// One corner pattern in the tile overview: the selected terrain on some corners, the "over" terrain (or any
/// terrain) on the others. Automatic, or static tiles picked from images.
/// </summary>
public sealed partial class TileSlotViewModel(TerrainSetTabViewModel owner, int slot) : ViewModelBase
{
	public int Slot => slot;
	/// <summary>An edge or blob set's pattern (which neighbours join) rather than a corner pattern.</summary>
	public bool IsCell => owner.Set.IsCellBased;
	public bool IsCorner => !IsCell;
	public int Mask => IsCell ? CellSheet.Layout(owner.Set.Kind)[slot] : TerrainSheet.Layout[slot];
	public TerrainCorners Corners => TerrainCorners.Of(Mask, owner.Upper, owner.Lower);
	public CellPattern Pattern => new(owner.Upper, (byte)Mask);
	/// <summary>No terrain at all (the empty pattern of a piece).</summary>
	public bool IsEmpty => !IsCell && Corners is { TL: 0, TR: 0, BR: 0, BL: 0 };
	public IReadOnlyList<TileRef> Tiles => IsCell
		? owner.Set.CellTiles.TryGetValue(Pattern, out var t) ? t : []
		: owner.Set.TilesFor(Corners);
	public bool IsStatic => Tiles.Count > 0;
	public string Badge => IsEmpty ? "" : IsCell
		? IsStatic ? Tiles.Count > 1 ? $"×{Tiles.Count}" : "TILE" : "FILL"
		: IsStatic ? Tiles.Count > 1 ? $"STATIC ×{Tiles.Count}" : "STATIC" : "AUTO";

	[ObservableProperty] private Bitmap? _picture;
	[ObservableProperty] private bool _isSelected;

	public IBrush TopLeft => owner.CornerBrush(Corners.TL);
	public IBrush TopRight => owner.CornerBrush(Corners.TR);
	public IBrush BottomRight => owner.CornerBrush(Corners.BR);
	public IBrush BottomLeft => owner.CornerBrush(Corners.BL);

	public string Description => IsCell ? owner.DescribeCell(Mask) : owner.Describe(Corners);
	public string Tip => IsEmpty ? "Nothing: no corner holds the terrain"
		: IsCell ? $"{Description}\n{(IsStatic ? "Its tile" : "No tile yet: the terrain's look fills it")}"
		: $"{Description}\n{(IsStatic ? "Static" : "Automatic")}";

	[RelayCommand]
	void Select() => owner.SelectedSlot = this;

	internal void Refresh()
	{
		Picture = IsEmpty ? null
			: IsCell ? owner.CellPicture(Mask, Tiles)
			: AssetStore.ToBitmap(TerrainPainter.RenderCell(owner.Set, Corners, owner.Set.TileSize, owner.Session.Assets));
		OnPropertyChanged(string.Empty);
	}
}

/// <summary>A static tile of the selected pattern, for the inspector.</summary>
public sealed partial class StaticTileViewModel(TerrainSetTabViewModel owner, TileRef tile, IImage? picture) : ViewModelBase
{
	public TileRef Tile => tile;
	public IImage? Picture => picture;
	public string Tip => $"{tile.Image} at {tile.X}, {tile.Y}";

	[RelayCommand]
	void Remove() => owner.RemoveStatic(tile);

	[RelayCommand]
	async Task Edit() => await owner.EditImageAsync(tile);
}

/// <summary>
/// The terrain set editor: a set's terrains and how they look, plus an overview of every corner pattern of a
/// terrain against another one (like Tiled's terrain sets). Each pattern is drawn automatically or by static
/// tiles picked from images; automatic ones can be baked into an image to draw them by hand. Edits show on open
/// maps right away; the set is saved to its own file.
/// </summary>
public sealed partial class TerrainSetTabViewModel : DocumentViewModel, ITerrainOwner
{
	readonly UndoStack _undo = new();
	/// <summary>The set as of the last recorded change, and as in its file.</summary>
	byte[] _current, _saved;
	/// <summary>Unsaved even at the saved point (a new set, or one still in the project file).</summary>
	bool _dirtyAtSave;
	bool _restoring;

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }
	public TerrainSet Set { get; }

	public TerrainSetTabViewModel(MainViewModel main, ProjectSession session, TerrainSet set)
	{
		Main = main;
		Session = session;
		Set = set;
		_current = _saved = TerrainSetFile.Write(set);
		_dirtyAtSave = session.IsSetDirty(set) || set.Path == null;
		RebuildSlots();
		_undo.Changed += OnUndoChanged;
		session.SetSaved += OnSetSaved;
		session.ProjectChanged += OnProjectChanged;
		session.Assets.Loaded += OnAssetsLoaded;
		RebuildTerrains();
		SelectedTerrain = Terrains.FirstOrDefault();
		_ = LoadAsync();
	}

	async Task LoadAsync()
	{
		await Session.Assets.EnsureAsync(Set.Terrains.Select(t => t.Texture).OfType<string>().Concat(Set.TileImages));
		await RefreshSourcesAsync();
		RefreshTiles();
	}

	public override string Path => Set.Path ?? $"{TerrainSetFile.Folder}/{Set.Id}{TerrainSetFile.Extension}";
	public override string Title => Set.Name;
	public override bool IsDirty => Session.IsSetDirty(Set);
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.Terrain");
	public override string Breadcrumb => SelectedSlot is { IsEmpty: false } s ? $"{Path} › {s.Description}" : Path;

	public override async Task SaveAsync()
	{
		await Session.SaveSetAsync(Set);
		MarkSaved();
	}

	void MarkSaved()
	{
		_saved = _current = TerrainSetFile.Write(Set);
		_dirtyAtSave = false;
		_undo.MarkSaved();
		OnPropertyChanged(nameof(SetFile));
	}

	void OnSetSaved(TerrainSet set)
	{
		if (set == Set)
			MarkSaved();
	}

	/// <summary>Closing without saving puts the set back the way its file has it.</summary>
	public override void Close()
	{
		Session.SetSaved -= OnSetSaved;
		Session.ProjectChanged -= OnProjectChanged;
		Session.Assets.Loaded -= OnAssetsLoaded;
		if (_undo.IsDirty && Session.Project.TerrainSets.Contains(Set))
		{
			Set.CopyFrom(TerrainSetFile.Read(_saved));
			Session.Project.ApplySurfaces();
			if (_dirtyAtSave)
				Session.MarkSetChanged(Set);
			else
				Session.ForgetSetChange(Set);
		}
	}

	// ------------------------------------------------------------------ undo: snapshots of the whole set

	/// <summary>An edit, as the set before and after it (steps of the same edit in a row merge, e.g. a slider's).</summary>
	sealed class SetEdit(TerrainSetTabViewModel tab, string name, byte[] before, byte[] after) : IEditCommand
	{
		public string Name => name;
		public byte[] After { get; set; } = after;
		public DateTime At { get; set; } = DateTime.UtcNow;
		public void Do() => tab.Restore(After);
		public void Undo() => tab.Restore(before);
	}

	/// <summary>Records what changed since the last edit as an undoable step, and shows it everywhere.</summary>
	void Record(string name)
	{
		if (_restoring)
			return;
		var now = TerrainSetFile.Write(Set);
		if (now.AsSpan().SequenceEqual(_current))
		{
			RefreshAfterChange();
			return;
		}
		var before = _current;
		_current = now;
		if (_undo.Last is SetEdit last && last.Name == name && _undo.IsDirty && DateTime.UtcNow - last.At < TimeSpan.FromSeconds(1.5))
		{
			last.After = now;
			last.At = DateTime.UtcNow;
		}
		else
			_undo.Record(new SetEdit(this, name, before, now));
		Session.MarkSetChanged(Set);
		RefreshAfterChange();
	}

	void Restore(byte[] state)
	{
		_restoring = true;
		try
		{
			int terrain = SelectedTerrain?.Number ?? 1, slot = SelectedSlot?.Slot ?? -1;
			Set.CopyFrom(TerrainSetFile.Read(state));
			Session.Project.ApplySurfaces(); // the restored terrains are new objects
			_current = state;
			RebuildSlots();
			RebuildTerrains();
			SelectedTerrain = Terrains.ElementAtOrDefault(terrain - 1) ?? Terrains.FirstOrDefault();
			SelectedSlot = slot >= 0 ? Slots[slot] : null;
			Session.MarkSetChanged(Set);
			OnPropertyChanged(nameof(SetName));
			OnPropertyChanged(nameof(TileSize));
			RefreshAfterChange();
		}
		finally
		{
			_restoring = false;
		}
	}

	void OnUndoChanged()
	{
		// back at the saved state: nothing to save any more
		if (!_undo.IsDirty && !_dirtyAtSave)
			Session.ForgetSetChange(Set);
		OnPropertyChanged(nameof(IsDirty));
		Main.OnTabChanged(this);
	}

	void RefreshAfterChange()
	{
		PreviewRevision++;
		RefreshTiles();
		Main.OnTabChanged(this);
	}

	void OnProjectChanged()
	{
		if (_restoring)
			return;
		// changed from elsewhere (the palette, the Extract view, a renamed image): show it, and diff later edits against it
		var now = TerrainSetFile.Write(Set);
		if (!now.AsSpan().SequenceEqual(_current))
		{
			_current = now;
			if (Terrains.Count == Set.Terrains.Count && Terrains.Select(t => t.Def).SequenceEqual(Set.Terrains))
				foreach (var t in Terrains)
					t.Refresh(); // the same terrains, changed: keep the rows (and what's bound to them)
			else
			{
				int terrain = SelectedTerrain?.Number ?? 1;
				RebuildTerrains();
				SelectedTerrain = Terrains.ElementAtOrDefault(terrain - 1) ?? Terrains.FirstOrDefault();
			}
			PreviewRevision++;
		}
		else
		{
			// a surface or an animation may have changed: same terrains, new look
			foreach (var t in Terrains)
				t.Refresh();
			PreviewRevision++;
		}
		RefreshTiles();
	}

	void OnAssetsLoaded()
	{
		PreviewRevision++;
		RefreshTiles();
		OnPropertyChanged(nameof(SourceBitmap));
	}

	// ------------------------------------------------------------------ the set

	public string SetName
	{
		get => Set.Name;
		set
		{
			if (value.Trim().Length == 0 || value.Trim() == Set.Name)
				return;
			_ = RenameAsync(value.Trim());
		}
	}

	async Task RenameAsync(string name)
	{
		var before = Set.Path;
		Set.Name = name;
		Record("Rename terrain set");
		await Session.RenameSetAsync(Set, name); // moves its file along
		OnPropertyChanged(nameof(Title));
		OnPropertyChanged(nameof(SetFile));
		if (before != Set.Path)
			await Main.RefreshTerrainSetListAsync();
	}

	/// <summary>Pixel size of static tiles.</summary>
	public int TileSize
	{
		get => Set.TileSize;
		set
		{
			value = Math.Clamp(value, 4, 256);
			if (value == Set.TileSize)
				return;
			Set.TileSize = value;
			Record("Tile size");
			RefreshSourceTileset();
		}
	}

	public string SetFile => Set.Path ?? $"{Path} (not saved yet)";

	public static TerrainSetKind[] Kinds { get; } = Enum.GetValues<TerrainSetKind>();

	/// <summary>Corners (blending), edges (16 tiles a terrain) or blob (47): how maps paint and draw the set.</summary>
	public TerrainSetKind Kind
	{
		get => Set.Kind;
		set
		{
			if (value == Set.Kind)
				return;
			Set.Kind = value;
			Record("Change kind");
			RebuildSlots();
			Main.Status = value switch
			{
				TerrainSetKind.Edges => "Edges: paint whole cells; each terrain's 16 tiles join up along the sides. Pick them below, or a 4 × 4 block in the overview's order.",
				TerrainSetKind.Blob => "Blob: paint whole cells; each terrain's 47 tiles make any shape. Pick them below, or an 8 × 6 block in the overview's order.",
				_ => "Corners: terrains meet at cell corners and blend; transitions are automatic until you give them tiles.",
			};
		}
	}

	public string KindHint => Set.Kind switch
	{
		TerrainSetKind.Edges => "Painted per cell. A cell's tile depends on which of its 4 sides join the same terrain: 16 tiles a terrain, for paths, fences, pipes, walls.",
		TerrainSetKind.Blob => "Painted per cell. A cell's tile depends on all 8 neighbours: 47 tiles a terrain make any shape, one cell wide or a whole field.",
		_ => "Painted on cell corners. Terrains blend where they meet, drawn from their look, or from tiles you pick for each corner pattern.",
	};

	public bool IsCornerSet => !Set.IsCellBased;
	public bool IsCellSet => Set.IsCellBased;
	/// <summary>How big a pattern shows: blob sets have 47 of them.</summary>
	public double SlotSize => Set.Kind == TerrainSetKind.Blob ? 76 : 122;

	/// <summary>Patterns shown per row: the sheet's width.</summary>
	public int OverviewColumns => Set.IsCellBased ? CellSheet.Columns(Set.Kind) : TerrainSheet.Columns;
	public string PickHint => Set.IsCellBased
		? $"Click a tile for the selected pattern · drag over a {CellSheet.Columns(Set.Kind)} × {CellSheet.Rows(Set.Kind)} block laid out like the overview for all of them"
		: "Click a tile for the selected pattern · drag over a 4 × 4 block (a baked sheet's layout) for all of them";

	/// <summary>Patterns for the kind: 16 corner patterns, 16 edge or 47 blob patterns.</summary>
	void RebuildSlots()
	{
		int keep = SelectedSlot?.Slot ?? -1;
		int count = Set.IsCellBased ? CellSheet.Layout(Set.Kind).Length : 16;
		if (Slots.Count != count || Slots.FirstOrDefault()?.IsCell != Set.IsCellBased)
		{
			Slots.Clear();
			for (int i = 0; i < count; i++)
				Slots.Add(new TileSlotViewModel(this, i));
			SelectedSlot = keep >= 0 && keep < count ? Slots[keep] : null;
		}
		foreach (var n in new[] { nameof(Kind), nameof(KindHint), nameof(IsCornerSet), nameof(IsCellSet), nameof(OverviewColumns), nameof(PickHint), nameof(SlotSize), nameof(OverviewHint) })
			OnPropertyChanged(n);
		RefreshTiles();
	}

	/// <summary>"Path: joins north, east and the corner between".</summary>
	internal string DescribeCell(int mask)
	{
		var sides = new List<string>();
		foreach (var (bit, name) in new[] { (CellPattern.N, "north"), (CellPattern.E, "east"), (CellPattern.S, "south"), (CellPattern.W, "west") })
			if ((mask & bit) != 0)
				sides.Add(name);
		var corners = new List<string>();
		foreach (var (bit, name) in new[] { (CellPattern.NE, "NE"), (CellPattern.SE, "SE"), (CellPattern.SW, "SW"), (CellPattern.NW, "NW") })
			if ((mask & bit) != 0)
				corners.Add(name);
		var text = sides.Count switch
		{
			0 => $"{UpperName} alone",
			4 when corners.Count == 4 => $"{UpperName} all round (the middle)",
			_ => $"{UpperName} joining {string.Join(", ", sides)}",
		};
		return corners.Count is > 0 and < 4 ? $"{text} and corners {string.Join(", ", corners)}" : sides.Count == 4 && corners.Count == 0 ? $"{text}, no corners" : text;
	}

	/// <summary>A pattern's picture: its tile, or a sketch of which neighbours join (in the terrain's colour).</summary>
	internal Bitmap? CellPicture(int mask, IReadOnlyList<TileRef> tiles)
	{
		int size = Math.Max(12, Set.TileSize);
		if (tiles.Count > 0 && Session.Assets.Image(tiles[0].Image) is { } img)
		{
			var cell = new Image32(size, size);
			cell.DrawRegion(img, tiles[0].X, tiles[0].Y, Math.Min(size, img.Width - tiles[0].X), Math.Min(size, img.Height - tiles[0].Y), 0, 0);
			return AssetStore.ToBitmap(cell);
		}
		var c = SelectedTerrain is { } t ? t.Def.Color : new Rgba(160, 160, 160);
		var sketch = new Image32(size, size);
		int a = size / 4, b = size - a;
		void Fill(int x0, int y0, int x1, int y1)
		{
			for (int y = y0; y < y1; y++)
				for (int x = x0; x < x1; x++)
					sketch.Set(x, y, c);
		}
		Fill(a, a, b, b);
		if ((mask & CellPattern.N) != 0) Fill(a, 0, b, a);
		if ((mask & CellPattern.S) != 0) Fill(a, b, b, size);
		if ((mask & CellPattern.W) != 0) Fill(0, a, a, b);
		if ((mask & CellPattern.E) != 0) Fill(b, a, size, b);
		if ((mask & CellPattern.NE) != 0) Fill(b, 0, size, a);
		if ((mask & CellPattern.SE) != 0) Fill(b, b, size, size);
		if ((mask & CellPattern.SW) != 0) Fill(0, b, a, size);
		if ((mask & CellPattern.NW) != 0) Fill(0, 0, a, a);
		return AssetStore.ToBitmap(sketch);
	}

	// ------------------------------------------------------------------ terrains

	public ObservableCollection<TerrainEditViewModel> Terrains { get; } = new();
	[ObservableProperty] private TerrainEditViewModel? _selectedTerrain;
	/// <summary>The terrains in drawing order, bottom first.</summary>
	public ObservableCollection<TerrainEditViewModel> DrawOrder { get; } = new();
	public static TerrainStyle[] Styles { get; } = Enum.GetValues<TerrainStyle>();

	/// <summary>Bumped whenever a terrain changes: the preview draws again.</summary>
	[ObservableProperty] private int _previewRevision;

	void RebuildTerrains()
	{
		var over = Lower;
		Terrains.Clear();
		for (int i = 0; i < Set.Terrains.Count; i++)
			Terrains.Add(new TerrainEditViewModel(this, Set.Terrains[i], i));
		DrawOrder.Clear();
		foreach (var t in Terrains.OrderBy(t => t.Def.Priority).ThenBy(t => t.Number))
			DrawOrder.Add(t);
		foreach (var t in Terrains)
			t.RefreshOrder(DrawOrder);
		RebuildOverChoices(over);
	}

	partial void OnSelectedTerrainChanged(TerrainEditViewModel? value)
	{
		RebuildOverChoices(Lower);
		PreviewRevision++;
		RefreshTiles();
		foreach (var n in new[] { nameof(HasTerrain), nameof(UpperName), nameof(Upper), nameof(PreviewBackground) })
			OnPropertyChanged(n);
	}

	public bool HasTerrain => SelectedTerrain != null;
	public string UpperName => SelectedTerrain?.Name ?? "";

	void ITerrainOwner.TerrainChanged(TerrainEditViewModel terrain, string what)
	{
		Record($"{terrain.Name}: {what}");
		OnPropertyChanged(nameof(UpperName));
		if (what == nameof(TerrainEditViewModel.Texture))
			_ = Session.Assets.EnsureAsync(Set.Terrains.Select(t => t.Texture).OfType<string>());
		if (what == nameof(TerrainEditViewModel.Name))
			RebuildOverChoices(Lower);
	}

	// texture animations are the image's own (its sidecar); the editor keeps them in its undo as they are
	TextureActions Textures => new(Main, Session, _undo, () =>
	{
		foreach (var t in Terrains)
			t.Refresh();
		PreviewRevision++;
		RefreshTiles();
	});

	void ITerrainOwner.PickTexture(TerrainEditViewModel t) => Textures.Pick(t);
	Task ITerrainOwner.AnimateTextureAsync(TerrainEditViewModel t) => Textures.AnimateAsync(t);
	Task ITerrainOwner.EditTextureAsync(TerrainEditViewModel t) => Textures.EditAsync(t);
	SpriteSheet? ITerrainOwner.FramesOf(TerrainEditViewModel t) => Textures.FramesOf(t);
	void ITerrainOwner.SetFrameDurations(TerrainEditViewModel t, int ms) => Textures.SetDurations(t, ms);
	void ITerrainOwner.StopAnimating(TerrainEditViewModel t) => Textures.Stop(t);

	// ------------------------------------------------------------------ surfaces

	IReadOnlyList<SurfaceChoice> ITerrainOwner.SurfaceChoices
	{
		get
		{
			var now = Session.Project.Surfaces.Select(m => new SurfaceChoice(m, m.Name)).Prepend(new SurfaceChoice(null, "Own look")).ToList();
			if (!now.SequenceEqual(_surfaceChoices))
				_surfaceChoices = now;
			return _surfaceChoices;
		}
	}

	List<SurfaceChoice> _surfaceChoices = new();

	void ITerrainOwner.SetSurface(TerrainEditViewModel t, Surface? surface)
	{
		t.Def.Surface = surface?.Id;
		Session.Project.ApplySurfaces();
		Record(surface != null ? $"{t.Name}: use {surface.Name}" : $"{t.Name}: own look");
		t.Refresh();
	}

	async Task ITerrainOwner.EditSurfaceAsync(TerrainEditViewModel t)
	{
		if (Session.Project.Surface(t.Def.Surface) is { } surface)
			await Main.OpenSurfaceAsync(surface);
	}

	async Task ITerrainOwner.NewSurfaceAsync(TerrainEditViewModel t)
	{
		var surface = await Main.NewSurfaceAsync(t.Name, t.Def.Texture);
		if (surface == null)
			return;
		t.Def.Surface = surface.Id;
		Session.Project.ApplySurfaces();
		Record($"{t.Name}: new surface");
		t.Refresh();
	}

	[RelayCommand]
	void AddTerrain()
	{
		Set.Terrains.Add(new TerrainDef { Name = $"Terrain {Set.Terrains.Count + 1}", Color = new Rgba(128, 128, 128) });
		RebuildTerrains();
		SelectedTerrain = Terrains.LastOrDefault();
		Record("Add terrain");
	}

	/// <summary>Maps store terrains by position, so only the last one can go without repainting them.</summary>
	[RelayCommand]
	void RemoveTerrain()
	{
		if (Set.Terrains.Count <= 1)
			return;
		byte last = (byte)Set.Terrains.Count;
		Set.Terrains.RemoveAt(Set.Terrains.Count - 1);
		foreach (var key in Set.Tiles.Keys.Where(k => k.Uses(last)).ToList())
			Set.Tiles.Remove(key);
		RebuildTerrains();
		SelectedTerrain = Terrains.LastOrDefault();
		Record("Remove terrain");
	}

	/// <summary>Moves the selected terrain up (drawn later, over more) or down in the drawing order.</summary>
	[RelayCommand]
	void MoveDrawOrder(string direction)
	{
		if (SelectedTerrain is not { } t)
			return;
		int i = DrawOrder.IndexOf(t), j = direction == "up" ? i + 1 : i - 1;
		if (i < 0 || j < 0 || j >= DrawOrder.Count)
			return;
		DrawOrder.Move(i, j);
		// priorities from the new order; all zero again when it's the set's own order (keeps the file tidy)
		bool natural = DrawOrder.Select(x => x.Number).SequenceEqual(Enumerable.Range(1, DrawOrder.Count));
		for (int k = 0; k < DrawOrder.Count; k++)
			DrawOrder[k].Def.Priority = natural ? 0 : k;
		foreach (var x in Terrains)
			x.RefreshOrder(DrawOrder);
		Record("Drawing order");
	}

	// ------------------------------------------------------------------ the tile overview

	public ObservableCollection<TileSlotViewModel> Slots { get; } = new();
	[ObservableProperty] private TileSlotViewModel? _selectedSlot;
	public ObservableCollection<OverChoice> OverChoices { get; } = new();
	[ObservableProperty] private OverChoice? _over;

	/// <summary>The selected terrain's value, and the one it's shown against (0: any terrain).</summary>
	public byte Upper => SelectedTerrain?.Value ?? 0;
	public byte Lower => Over?.Value ?? 0;
	public bool IsPieces => Lower == 0;

	public string OverviewHint => Set.IsCellBased
		? $"{UpperName}'s {(Set.Kind == TerrainSetKind.Blob ? 47 : 16)} patterns, by which neighbours are {UpperName} too. Draw your tiles in this order and pick the block below to fill them all, or pick them one by one. A pattern without a tile uses the middle one (all round), then the terrain's look."
		: IsPieces
		? $"Pieces of {UpperName}: drawn over whatever terrain is below, wherever {UpperName} meets another terrain without a static tile for the pair. Static pieces need transparency."
		: $"{UpperName} meeting {Over?.Name}: a static tile replaces the whole cell where exactly these two meet in that pattern. Everything else uses the pieces.";

	void RebuildOverChoices(byte keep)
	{
		var upper = Upper;
		OverChoices.Clear();
		OverChoices.Add(new OverChoice(0, "Any terrain (pieces)", Brushes.Transparent));
		foreach (var t in Terrains.Where(t => t.Value != upper))
			OverChoices.Add(new OverChoice(t.Value, t.Name, t.ColorSwatch));
		Over = OverChoices.FirstOrDefault(o => o.Value == keep && keep != upper) ?? OverChoices[0];
	}

	/// <summary>What the live preview shows the terrain over: the "over" terrain, else the first other one.</summary>
	public byte PreviewBackground => Lower != 0 ? Lower : Terrains.FirstOrDefault(t => t.Value != Upper)?.Value ?? 0;

	partial void OnOverChanged(OverChoice? value)
	{
		OnPropertyChanged(nameof(Lower));
		OnPropertyChanged(nameof(PreviewBackground));
		RefreshTiles();
		OnPropertyChanged(nameof(IsPieces));
		OnPropertyChanged(nameof(OverviewHint));
	}

	partial void OnSelectedSlotChanged(TileSlotViewModel? value)
	{
		foreach (var s in Slots)
			s.IsSelected = s == value;
		RefreshSelected();
		OnPropertyChanged(nameof(Breadcrumb));
		Main.OnTabChanged(this);
	}

	internal IBrush CornerBrush(byte terrain) =>
		terrain == 0 || terrain > Terrains.Count ? AnyCorner : Terrains[terrain - 1].ColorSwatch;

	static readonly IBrush AnyCorner = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));

	/// <summary>"Dirt top-left, top-right · Grass below".</summary>
	internal string Describe(TerrainCorners c)
	{
		string Name(byte t) => t == 0 ? "any" : t <= Terrains.Count ? Terrains[t - 1].Name : $"#{t}";
		var corners = new[] { ("top-left", c.TL), ("top-right", c.TR), ("bottom-right", c.BR), ("bottom-left", c.BL) };
		var groups = corners.GroupBy(x => x.Item2).ToList();
		if (groups.Count == 1)
			return groups[0].Key == 0 ? "Nothing" : $"{Name(groups[0].Key)} everywhere";
		return string.Join(" · ", groups.OrderByDescending(g => g.Key == Upper).Select(g => $"{Name(g.Key)} {string.Join(", ", g.Select(x => x.Item1))}"));
	}

	void RefreshTiles()
	{
		foreach (var s in Slots)
			s.Refresh();
		OnPropertyChanged(nameof(OverviewHint));
		OnPropertyChanged(nameof(StaticCount));
		RefreshSelected();
	}

	public string StaticCount
	{
		get
		{
			int n = Slots.Count(s => s.IsStatic);
			if (Set.IsCellBased)
				return n == 0 ? "no tiles yet" : $"{n} of {Slots.Count} patterns have tiles";
			return n == 0 ? "all automatic" : $"{n} of {Slots.Count(s => !s.IsEmpty)} static";
		}
	}

	// ------------------------------------------------------------------ the selected pattern

	public ObservableCollection<StaticTileViewModel> SelectedTiles { get; } = new();
	public bool HasSlot => SelectedSlot is { IsEmpty: false };
	public bool SlotIsStatic => SelectedSlot?.IsStatic == true;
	public string SlotTitle => SelectedSlot is { IsEmpty: false } s ? s.Description : "";
	public string SlotSource => SlotIsStatic
		? SelectedTiles.Count > 1 ? $"Static: {SelectedTiles.Count} variants, picked per cell" : "Static"
		: Set.IsCellBased ? "No tile yet: drawn with the terrain's middle tile, or its look" : "Automatic, from the terrains' look";

	void RefreshSelected()
	{
		SelectedTiles.Clear();
		if (SelectedSlot is { IsEmpty: false } slot)
			foreach (var t in slot.Tiles)
				SelectedTiles.Add(new StaticTileViewModel(this, t, Crop(t)));
		foreach (var n in new[] { nameof(HasSlot), nameof(SlotIsStatic), nameof(SlotTitle), nameof(SlotSource) })
			OnPropertyChanged(n);
	}

	IImage? Crop(TileRef t)
	{
		if (Session.Assets.Bitmap(t.Image) is not { } bmp)
			return null;
		var r = new PixelRect(t.X, t.Y, Set.TileSize, Set.TileSize).Intersect(new PixelRect(bmp.PixelSize));
		return r.Width > 0 && r.Height > 0 ? new CroppedBitmap(bmp, r) : null;
	}

	/// <summary>The selected pattern goes back to automatic.</summary>
	[RelayCommand]
	void MakeAutomatic()
	{
		if (SelectedSlot is not { IsEmpty: false } slot || !(slot.IsCell ? Set.CellTiles.Remove(slot.Pattern) : Set.Tiles.Remove(slot.Corners)))
			return;
		Record("Make automatic");
	}

	internal void RemoveStatic(TileRef tile)
	{
		if (SelectedSlot is not { } slot)
			return;
		if (slot.IsCell)
		{
			if (!Set.CellTiles.TryGetValue(slot.Pattern, out var cells))
				return;
			cells.Remove(tile);
			if (cells.Count == 0)
				Set.CellTiles.Remove(slot.Pattern);
			Record("Remove tile");
			return;
		}
		if (!Set.Tiles.TryGetValue(slot.Corners, out var list))
			return;
		list.Remove(tile);
		if (list.Count == 0)
			Set.Tiles.Remove(slot.Corners);
		Record("Remove static tile");
	}

	internal async Task EditImageAsync(TileRef tile)
	{
		var tab = await Main.OpenImageAsync(tile.Image, tile.X / Math.Max(1, Set.TileSize), tile.Y / Math.Max(1, Set.TileSize));
		if (tab != null)
			Main.Status = $"Editing {tile.Image}: changes show in the terrain set and on maps right away.";
	}

	// ------------------------------------------------------------------ the tile browser: images to pick static tiles from

	public ObservableCollection<string> Sources { get; } = new();
	[ObservableProperty] private string? _source;
	/// <summary>The source image cut into tiles of the set's size (and the tileset's margin and spacing when it's one).</summary>
	[ObservableProperty] private Tileset? _sourceTileset;
	[ObservableProperty] private PixelRect _sourceSelection = new(0, 0, 1, 1);
	/// <summary>Picked tiles are added as variants instead of replacing the pattern's tiles.</summary>
	[ObservableProperty] private bool _addAsVariant;
	public Bitmap? SourceBitmap => Source != null ? Session.Assets.Bitmap(Source) : null;
	public bool HasSource => Source != null;

	/// <summary>Tilesets' images, the set's own images and anything in the terrains folder.</summary>
	async Task RefreshSourcesAsync()
	{
		var keep = Source;
		var list = Session.Project.Tilesets.Select(t => t.Image)
			.Concat(Set.TileImages)
			.Concat((await Session.Workspace.ListAsync(TerrainSetFile.Folder, ".png")).Select(n => $"{TerrainSetFile.Folder}/{n}"))
			.Where(p => p.Length > 0).Distinct().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
		if (keep != null && !list.Contains(keep))
			list.Insert(0, keep);
		Sources.Clear();
		foreach (var p in list)
			Sources.Add(p);
		Source = keep ?? Set.TileImages.FirstOrDefault() ?? Sources.FirstOrDefault();
	}

	partial void OnSourceChanged(string? value)
	{
		// any image picked shows in the list (the list's box would drop one it doesn't have)
		if (value != null && !Sources.Contains(value))
			Sources.Add(value);
		RefreshSourceTileset();
		OnPropertyChanged(nameof(HasSource));
		if (value != null)
			_ = Session.Assets.EnsureAsync([value]).ContinueWith(_ => OnPropertyChanged(nameof(SourceBitmap)), TaskScheduler.FromCurrentSynchronizationContext());
	}

	void RefreshSourceTileset()
	{
		var tileset = Session.Project.Tilesets.FirstOrDefault(t => t.Image == Source && t.TileWidth == Set.TileSize && t.TileHeight == Set.TileSize);
		SourceTileset = Source == null ? null : new Tileset
		{
			Image = Source,
			TileWidth = Set.TileSize,
			TileHeight = Set.TileSize,
			Margin = tileset?.Margin ?? 0,
			Spacing = tileset?.Spacing ?? 0,
		};
		OnPropertyChanged(nameof(SourceBitmap));
	}

	[RelayCommand]
	void BrowseSource() => Main.PickAsset("Choose an image to take tiles from", Source, path =>
	{
		if (!Sources.Contains(path))
			Sources.Insert(0, path);
		Source = path;
	});

	TileRef SourceTile(int column, int row)
	{
		var t = SourceTileset!;
		return new TileRef(Source!, t.Margin + column * (t.TileWidth + t.Spacing), t.Margin + row * (t.TileHeight + t.Spacing));
	}

	/// <summary>
	/// Tiles picked in the browser: one tile goes to the selected pattern (replacing its tiles, or as another
	/// variant); a 4 × 4 block is read as a sheet in the standard layout and fills every mixed pattern.
	/// </summary>
	public void PickTiles(PixelRect selection, bool addVariant)
	{
		if (Source == null || SourceTileset == null)
			return;
		addVariant |= AddAsVariant;
		if (Set.IsCellBased)
		{
			PickCellTiles(selection, addVariant);
			return;
		}
		if (selection is { Width: 1, Height: 1 })
		{
			if (SelectedSlot is not { IsEmpty: false } slot)
			{
				Main.Status = "Select a pattern in the overview first, then pick its tile.";
				return;
			}
			var tile = SourceTile(selection.X, selection.Y);
			if (!Set.Tiles.TryGetValue(slot.Corners, out var list))
				Set.Tiles[slot.Corners] = list = new List<TileRef>();
			if (!addVariant)
				list.Clear();
			if (!list.Contains(tile))
				list.Add(tile);
			Record(addVariant ? "Add variant" : "Pick static tile");
			return;
		}
		if (selection is { Width: TerrainSheet.Columns, Height: TerrainSheet.Columns })
		{
			foreach (var slot in Slots.Where(s => s.Mask is not (0 or TerrainCorners.Full)))
			{
				var tile = SourceTile(selection.X + slot.Slot % TerrainSheet.Columns, selection.Y + slot.Slot / TerrainSheet.Columns);
				if (addVariant && Set.Tiles.TryGetValue(slot.Corners, out var list))
				{
					if (!list.Contains(tile))
						list.Add(tile);
				}
				else
					Set.Tiles[slot.Corners] = [tile];
			}
			Record("Pick static sheet");
			Main.Status = $"Took the 14 mixed patterns from the 4 × 4 block. The full tiles ({UpperName}{(IsPieces ? "" : $", {Over?.Name}")}) stay as they were: pick those one by one.";
			return;
		}
		Main.Status = "Pick one tile for the selected pattern, or a 4 × 4 block laid out like a baked sheet for all of them.";
	}

	/// <summary>
	/// Draws the automatic tiles of this pair into an image (a 4 × 4 sheet in the standard layout, which repeats
	/// seamlessly) and makes the mixed patterns static tiles from it, ready to be drawn over by hand.
	/// </summary>
	[RelayCommand]
	async Task Bake()
	{
		if (SelectedTerrain is not { } upper)
			return;
		var sheet = TerrainPainter.RenderSheet(Set, Upper, Lower, Set.TileSize, Session.Assets, staticTiles: false);
		var stem = $"{System.IO.Path.GetFileNameWithoutExtension(Path)}_{Project.MakeId(upper.Name, [])}_{(IsPieces ? "pieces" : Project.MakeId(Over!.Name, []))}";
		var path = await Session.Workspace.UniquePathAsync(TerrainSetFile.Folder, stem, ".png");
		await Session.Workspace.WriteAsync(path, Png.Encode(sheet));
		Session.Assets.SetLive(path, sheet);
		foreach (var slot in Slots.Where(s => s.Mask is not (0 or TerrainCorners.Full)))
			Set.Tiles[slot.Corners] = [new TileRef(path, slot.Slot % TerrainSheet.Columns * Set.TileSize, slot.Slot / TerrainSheet.Columns * Set.TileSize)];
		Record("Bake tiles");
		await RefreshSourcesAsync();
		Source = path;
		Main.Status = $"Baked {SlotsTitle} into {path}. Its tiles are static now: Edit opens it in the pixel editor, and what you draw shows here and on maps.";
	}

	/// <summary>Edge and blob sets: one tile for the selected pattern, or a block laid out like the overview for every pattern.</summary>
	void PickCellTiles(PixelRect selection, bool addVariant)
	{
		void Put(CellPattern pattern, TileRef tile)
		{
			if (!Set.CellTiles.TryGetValue(pattern, out var list))
				Set.CellTiles[pattern] = list = new List<TileRef>();
			if (!addVariant)
				list.Clear();
			if (!list.Contains(tile))
				list.Add(tile);
		}
		if (SelectedTerrain == null)
			return;
		if (selection is { Width: 1, Height: 1 })
		{
			if (SelectedSlot is not { } slot)
			{
				Main.Status = "Select a pattern in the overview first, then pick its tile.";
				return;
			}
			Put(slot.Pattern, SourceTile(selection.X, selection.Y));
			Record(addVariant ? "Add variant" : "Pick tile");
			// on to the next pattern without a tile, so a set fills up click by click
			SelectedSlot = Slots.Skip(slot.Slot + 1).FirstOrDefault(s => !s.IsStatic) ?? SelectedSlot;
			return;
		}
		int cols = CellSheet.Columns(Set.Kind), rows = CellSheet.Rows(Set.Kind);
		if (selection.Width == cols && selection.Height == rows)
		{
			foreach (var slot in Slots)
				Put(slot.Pattern, SourceTile(selection.X + slot.Slot % cols, selection.Y + slot.Slot / cols));
			Record("Pick tile sheet");
			Main.Status = $"Took all {Slots.Count} patterns of {UpperName} from the {cols} × {rows} block.";
			return;
		}
		Main.Status = $"Pick one tile for the selected pattern, or a {cols} × {rows} block laid out like the overview for all of them.";
	}

	string SlotsTitle => IsPieces ? $"the pieces of {UpperName}" : $"{UpperName} over {Over?.Name}";

	/// <summary>Every pattern of this pair goes back to automatic.</summary>
	[RelayCommand]
	void ClearStatic()
	{
		bool any = false;
		foreach (var slot in Slots.Where(s => !s.IsEmpty))
			any |= slot.IsCell ? Set.CellTiles.Remove(slot.Pattern) : Set.Tiles.Remove(slot.Corners);
		if (any)
			Record("Make all automatic");
	}

	/// <summary>Opens the image of the selected pattern's first static tile.</summary>
	[RelayCommand]
	async Task EditSelected()
	{
		if (SelectedSlot?.Tiles.FirstOrDefault() is { Image.Length: > 0 } tile)
			await EditImageAsync(tile);
	}
}
