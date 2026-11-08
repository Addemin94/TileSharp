using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>A place relative to the cell a rule decides: here, or one of its 8 neighbours.</summary>
public sealed record Spot(string Name, int DX, int DY)
{
	public static readonly Spot[] All =
	[
		new("here", 0, 0), new("above", 0, -1), new("below", 0, 1), new("left", -1, 0), new("right", 1, 0),
		new("above left", -1, -1), new("above right", 1, -1), new("below left", -1, 1), new("below right", 1, 1),
	];

	public static Spot Of(int dx, int dy) => All.FirstOrDefault(s => s.DX == dx && s.DY == dy) ?? new Spot($"{dx}, {dy}", dx, dy);
	public override string ToString() => Name;
}

/// <summary>What a condition looks for, worded for the layer it's on.</summary>
public sealed record MatchChoice(string Label, AutoMatch Match)
{
	public static readonly MatchChoice[] ForTiles =
		[new("has one of", AutoMatch.Tiles), new("has none of", AutoMatch.NotTiles), new("is empty", AutoMatch.Empty), new("has any tile", AutoMatch.NotEmpty)];
	public static readonly MatchChoice[] ForTerrain =
		[new("is", AutoMatch.Terrain), new("isn't", AutoMatch.NotTerrain), new("is empty", AutoMatch.Empty), new("has any terrain", AutoMatch.NotEmpty)];
	public override string ToString() => Label;
}

/// <summary>One condition of the selected rule.</summary>
public sealed partial class AutoConditionViewModel(AutomapTabViewModel owner, AutoRuleViewModel rule, AutoCondition condition) : ViewModelBase
{
	public AutoCondition Condition => condition;
	public IReadOnlyList<Spot> Spots => Spot.All;
	public IReadOnlyList<string> LayerNames => owner.LayerNames;

	public Spot Where
	{
		get => Spot.Of(condition.DX, condition.DY);
		set
		{
			if (value == null || (value.DX, value.DY) == (condition.DX, condition.DY))
				return;
			(condition.DX, condition.DY) = (value.DX, value.DY);
			owner.Changed();
			OnPropertyChanged();
		}
	}

	public string Layer
	{
		get => condition.Layer;
		set
		{
			if (value == null || value.Trim() == condition.Layer)
				return;
			bool wasTerrain = IsTerrain;
			condition.Layer = value.Trim();
			// a terrain layer's conditions are about terrains, a tile layer's about tiles
			if (IsTerrain != wasTerrain)
				condition.Match = IsTerrain ? AutoMatch.Terrain : AutoMatch.Tiles;
			owner.Changed();
			OnPropertyChanged(string.Empty);
		}
	}

	Layer? MapLayer => owner.Map?.Layers.FirstOrDefault(l => l.Name == condition.Layer);
	public bool IsTerrain => MapLayer is TerrainLayer;
	public IReadOnlyList<MatchChoice> Matches => IsTerrain ? MatchChoice.ForTerrain : MatchChoice.ForTiles;

	public MatchChoice? Match
	{
		get => Matches.FirstOrDefault(m => m.Match == condition.Match) ?? Matches[0];
		set
		{
			if (value == null || value.Match == condition.Match)
				return;
			condition.Match = value.Match;
			owner.Changed();
			OnPropertyChanged(string.Empty);
		}
	}

	public bool ShowsTiles => condition.Match is AutoMatch.Tiles or AutoMatch.NotTiles;
	public bool ShowsTerrain => condition.Match is AutoMatch.Terrain or AutoMatch.NotTerrain;

	/// <summary>The listed tiles' pictures.</summary>
	public IReadOnlyList<IImage> TilePictures => owner.TilePictures(condition.Tileset, condition.Tiles);
	public string TilesText => condition.Tiles.Count == 0 ? "none yet: select tiles in the palette, then Use" : $"{condition.Tiles.Count} tile{(condition.Tiles.Count == 1 ? "" : "s")}";

	/// <summary>The tiles selected in the Tiles palette become the ones it looks for.</summary>
	[RelayCommand]
	void UseTiles()
	{
		if (owner.PaletteTiles() is not var (tileset, tiles))
			return;
		condition.Tileset = tileset;
		condition.Tiles = tiles;
		owner.Changed();
		OnPropertyChanged(string.Empty);
	}

	public IReadOnlyList<string> TerrainNames => owner.TerrainNames(MapLayer as TerrainLayer);

	public string? Terrain
	{
		get => TerrainNames.ElementAtOrDefault(condition.Terrain - 1);
		set
		{
			int i = value == null ? -1 : TerrainNames.ToList().IndexOf(value);
			if (i < 0 || condition.Terrain == i + 1)
				return;
			condition.Terrain = (byte)(i + 1);
			owner.Changed();
			OnPropertyChanged();
		}
	}

	[RelayCommand]
	void Remove() => rule.RemoveCondition(this);

	internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>A rule in the list, and its editor when selected.</summary>
public sealed partial class AutoRuleViewModel : ViewModelBase
{
	readonly AutomapTabViewModel owner;

	public AutoRuleViewModel(AutomapTabViewModel owner, AutoRule rule)
	{
		this.owner = owner;
		Rule = rule;
		foreach (var c in rule.When)
			Conditions.Add(new AutoConditionViewModel(owner, this, c));
	}

	public AutoRule Rule { get; }
	public ObservableCollection<AutoConditionViewModel> Conditions { get; } = new();
	public IReadOnlyList<Spot> Spots => Spot.All;
	public IReadOnlyList<string> LayerNames => owner.LayerNames;

	public string Name
	{
		get => Rule.Name;
		set
		{
			if (string.IsNullOrWhiteSpace(value) || value.Trim() == Rule.Name)
				return;
			Rule.Name = value.Trim();
			owner.Changed();
			OnPropertyChanged();
		}
	}

	public bool Enabled
	{
		get => Rule.Enabled;
		set
		{
			Rule.Enabled = value;
			owner.Changed();
			OnPropertyChanged(nameof(RowOpacity));
		}
	}

	public double RowOpacity => Rule.Enabled ? 1 : 0.5;
	public string Summary => $"{Rule.When.Count} condition{(Rule.When.Count == 1 ? "" : "s")} → {Rule.Output}";

	/// <summary>In percent.</summary>
	public double Chance
	{
		get => Math.Round(Rule.Chance * 100);
		set
		{
			Rule.Chance = (float)Math.Clamp(value / 100, 0, 1);
			owner.Changed();
			OnPropertyChanged();
		}
	}

	public string Output
	{
		get => Rule.Output;
		set
		{
			if (string.IsNullOrWhiteSpace(value) || value.Trim() == Rule.Output)
				return;
			Rule.Output = value.Trim();
			owner.Changed();
			OnPropertyChanged();
			OnPropertyChanged(nameof(Summary));
		}
	}

	public Spot OutSpot
	{
		get => Spot.Of(Rule.OutX, Rule.OutY);
		set
		{
			if (value == null)
				return;
			(Rule.OutX, Rule.OutY) = (value.DX, value.DY);
			owner.Changed();
			OnPropertyChanged();
		}
	}

	public Bitmap? StampPicture => owner.StampPicture(Rule.Stamp);
	public string StampText => Rule.Stamp.Cells.Any(c => c != 0) ? $"{Rule.Stamp.Width} × {Rule.Stamp.Height}" : "nothing yet: pick tiles in the palette, then Use";

	/// <summary>The palette's stamp becomes what the rule places.</summary>
	[RelayCommand]
	void UseStamp()
	{
		if (owner.PaletteStamp() is not { } stamp)
			return;
		Rule.Stamp = stamp;
		owner.Changed();
		OnPropertyChanged(nameof(StampPicture));
		OnPropertyChanged(nameof(StampText));
	}

	[RelayCommand]
	void AddCondition()
	{
		var layer = owner.Map?.Layers.LastOrDefault(l => l is TileLayer or TerrainLayer && l.Name != Rule.Output);
		var c = new AutoCondition { Layer = layer?.Name ?? "", Match = layer is TerrainLayer ? AutoMatch.Terrain : AutoMatch.Tiles };
		Rule.When.Add(c);
		Conditions.Add(new AutoConditionViewModel(owner, this, c));
		owner.Changed();
		OnPropertyChanged(nameof(Summary));
	}

	internal void RemoveCondition(AutoConditionViewModel c)
	{
		Rule.When.Remove(c.Condition);
		Conditions.Remove(c);
		owner.Changed();
		OnPropertyChanged(nameof(Summary));
	}

	internal void Refresh()
	{
		foreach (var c in Conditions)
			c.Refresh();
		OnPropertyChanged(string.Empty);
	}
}

/// <summary>
/// The automapping rules (Map › Automapping…): "where these are, put that". Rules are the project's, shared by every
/// map; Run applies them to the current map (one undo step there). Tiles for conditions and outputs are picked in the
/// palette, which stays usable next to this tab.
/// </summary>
public sealed partial class AutomapTabViewModel : DocumentViewModel
{
	readonly UndoStack _undo = new();

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }

	public AutomapTabViewModel(MainViewModel main, ProjectSession session)
	{
		Main = main;
		Session = session;
		foreach (var r in session.Project.AutoRules)
			Rules.Add(new AutoRuleViewModel(this, r));
		SelectedRule = Rules.FirstOrDefault();
	}

	public override string Path => "Automapping";
	public override string Title => "Automapping";
	public override bool IsDirty => false;
	public override UndoStack Undo => _undo;
	public override Avalonia.Media.Geometry? Icon => LayerItemViewModel.Resource("I.Wand");
	public override Task SaveAsync() => Main.SaveProjectAsync();
	public override void Close()
	{
	}

	public ObservableCollection<AutoRuleViewModel> Rules { get; } = new();
	[ObservableProperty] private AutoRuleViewModel? _selectedRule;
	public bool HasRule => SelectedRule != null;
	partial void OnSelectedRuleChanged(AutoRuleViewModel? value) => OnPropertyChanged(nameof(HasRule));

	/// <summary>The map the rules are tried on and take their layer names from: the current map.</summary>
	internal MapDocument? Map => Main.CurrentMap?.Map;
	public string MapName => Main.CurrentMap?.Map.Name ?? "no map open";
	public IReadOnlyList<string> LayerNames => Map?.Layers.Where(l => l is TileLayer or TerrainLayer).Select(l => l.Name).Distinct().ToList() ?? [];

	/// <summary>Saved with the project straight away.</summary>
	internal void Changed()
	{
		Session.MarkChanged();
		_ = Main.SaveProjectAsync();
	}

	[RelayCommand]
	void AddRule()
	{
		var output = Map?.Layers.OfType<TileLayer>().LastOrDefault()?.Name ?? "Auto";
		var rule = new AutoRule { Name = $"Rule {Rules.Count + 1}", Output = output };
		Session.Project.AutoRules.Add(rule);
		var vm = new AutoRuleViewModel(this, rule);
		Rules.Add(vm);
		SelectedRule = vm;
		vm.AddConditionCommand.Execute(null);
	}

	[RelayCommand]
	void RemoveRule()
	{
		if (SelectedRule is not { } r)
			return;
		int i = Rules.IndexOf(r);
		Session.Project.AutoRules.Remove(r.Rule);
		Rules.Remove(r);
		SelectedRule = Rules.ElementAtOrDefault(Math.Min(i, Rules.Count - 1));
		Changed();
	}

	[RelayCommand]
	void DuplicateRule()
	{
		if (SelectedRule is not { } r)
			return;
		var copy = r.Rule.Clone();
		copy.Name += " copy";
		Session.Project.AutoRules.Insert(Session.Project.AutoRules.IndexOf(r.Rule) + 1, copy);
		var vm = new AutoRuleViewModel(this, copy);
		Rules.Insert(Rules.IndexOf(r) + 1, vm);
		SelectedRule = vm;
		Changed();
	}

	/// <summary>Rules run in order: a later rule can write over an earlier one.</summary>
	[RelayCommand]
	void MoveRule(string direction)
	{
		if (SelectedRule is not { } r)
			return;
		int i = Rules.IndexOf(r), j = direction == "up" ? i - 1 : i + 1;
		if (j < 0 || j >= Rules.Count)
			return;
		Rules.Move(i, j);
		var list = Session.Project.AutoRules;
		list.RemoveAt(i);
		list.Insert(j, r.Rule);
		SelectedRule = r;
		Changed();
	}

	/// <summary>Applies the rules to the current map (Ctrl+Shift+A from anywhere).</summary>
	[RelayCommand]
	void Run() => Main.RunAutomap();

	/// <summary>The tiles selected in the Tiles palette: their tileset and ids.</summary>
	internal (string tileset, List<int> tiles)? PaletteTiles()
	{
		if (Main.Palette.SelectedTileset is not { } set || Main.Palette.SelectedTileIds() is not { Count: > 0 } ids)
		{
			Main.Status = "Select tiles in the Tiles palette first (pick a tile layer to see it).";
			return null;
		}
		return (set.Id, ids);
	}

	/// <summary>The palette's stamp, as a rule's output.</summary>
	internal SavedStamp? PaletteStamp()
	{
		if (Main.Palette.Stamp is not { } stamp || Main.Palette.StampTilesets.Count == 0)
		{
			Main.Status = "Pick tiles in the Tiles palette first (pick a tile layer to see it).";
			return null;
		}
		return new SavedStamp { Width = stamp.Width, Height = stamp.Height, Tilesets = Main.Palette.StampTilesets.ToList(), Cells = stamp.Cells.ToArray() };
	}

	internal Bitmap? StampPicture(SavedStamp stamp) => stamp.Cells.Any(c => c != 0) ? Main.Palette.StampPicture(stamp) : null;

	internal IReadOnlyList<IImage> TilePictures(string? tileset, IReadOnlyList<int> tiles)
	{
		if (Session.Project.Tileset(tileset) is not { } set)
			return [];
		var list = new List<IImage>();
		foreach (var id in tiles.Take(12))
			if (set.Source(id, Session.Assets) is { } src && Session.Assets.Bitmap(src.Image) is { } bmp)
				list.Add(new CroppedBitmap(bmp, new Avalonia.PixelRect(src.X, src.Y, src.Width, src.Height)));
		return list;
	}

	internal IReadOnlyList<string> TerrainNames(TerrainLayer? layer) =>
		layer != null && Session.Project.TerrainSet(layer.TerrainSetId) is { } set ? set.Terrains.Select(t => t.Name).ToList() : [];

	/// <summary>The current map changed (or another was opened): layer names and terrains follow.</summary>
	internal void Refresh()
	{
		OnPropertyChanged(nameof(MapName));
		OnPropertyChanged(nameof(LayerNames));
		foreach (var r in Rules)
			r.Refresh();
	}
}
