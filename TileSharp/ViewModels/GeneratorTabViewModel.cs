using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Generation;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Core.Structures;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>A terrain of the selected set, for pickers (value 0: any land).</summary>
public sealed record TerrainChoice(byte Value, string Name, IBrush Swatch);

/// <summary>A sprite from the project's libraries, for pickers ("(none)" has no path).</summary>
public sealed record SpriteChoice(string? Path, string Name, IImage? Thumbnail);

/// <summary>A structure from the project's library, for pickers.</summary>
public sealed record StructureChoice(string Id, string Name, IImage? Thumbnail);

/// <summary>A "where" option of a rule.</summary>
public sealed record WhereChoice(Where Value, string Name);

/// <summary>A row of the height bands: a terrain and how much of the map it covers.</summary>
public sealed partial class BandItem : ViewModelBase
{
	public BandItem(GeneratorTabViewModel owner, TerrainChoice? terrain, int coverage)
	{
		Owner = owner;
		_terrain = terrain;
		_coverage = coverage;
	}

	public GeneratorTabViewModel Owner { get; }
	public IReadOnlyList<TerrainChoice> Terrains => Owner.TerrainChoices;
	[ObservableProperty] private TerrainChoice? _terrain;
	[ObservableProperty] private int _coverage;
	public string CoverageText => $"{Coverage} %";

	partial void OnTerrainChanged(TerrainChoice? value) => Owner.Schedule();

	partial void OnCoverageChanged(int value)
	{
		OnPropertyChanged(nameof(CoverageText));
		Owner.Schedule();
	}

	[RelayCommand]
	void Remove() => Owner.RemoveBand(this);

	[RelayCommand]
	void Move(string direction) => Owner.MoveBand(this, direction == "up" ? -1 : 1);
}

// =====================================================================================================
// Rules: one card each in the Rules list; they run top to bottom
// =====================================================================================================

public abstract partial class RuleItem : ViewModelBase
{
	protected RuleItem(GeneratorTabViewModel owner) => Owner = owner;

	public GeneratorTabViewModel Owner { get; }
	public abstract string Title { get; }
	public abstract string IconKey { get; }
	public Geometry? Icon => Plugins.Icons.Resolve(IconKey);
	public IReadOnlyList<TerrainChoice> Terrains => Owner.RuleTerrainChoices;
	public IReadOnlyList<WhereChoice> WhereChoices => GeneratorTabViewModel.Wheres;
	[ObservableProperty] private bool _enabled = true;

	partial void OnEnabledChanged(bool value) => Owner.Schedule();

	/// <summary>Any field changed: regenerate.</summary>
	protected void Changed() => Owner.Schedule();

	/// <summary>The rule for the generator, or null when it's incomplete.</summary>
	public abstract GenRule? ToRule();

	[RelayCommand]
	void Remove() => Owner.RemoveRule(this);

	[RelayCommand]
	void Move(string direction) => Owner.MoveRule(this, direction == "up" ? -1 : 1);
}

/// <summary>Places structures from the library.</summary>
public sealed partial class StructureRuleItem(GeneratorTabViewModel owner) : RuleItem(owner)
{
	public override string Title => "Structures";
	public override string IconKey => Core.Structures.StructureLayerType.IconData;
	public IReadOnlyList<StructureChoice> Structures => Owner.StructureChoices;
	[ObservableProperty] private StructureChoice? _structure;
	[ObservableProperty] private TerrainChoice? _terrain;
	[ObservableProperty] private int _count = 4;
	[ObservableProperty] private int _spacing = 3;
	[ObservableProperty] private WhereChoice? _where;
	[ObservableProperty] private int _distance = 4;

	partial void OnStructureChanged(StructureChoice? value) => Changed();
	partial void OnTerrainChanged(TerrainChoice? value) => Changed();
	partial void OnCountChanged(int value) => Changed();
	partial void OnSpacingChanged(int value) => Changed();
	partial void OnWhereChanged(WhereChoice? value) => Changed();
	partial void OnDistanceChanged(int value) => Changed();

	public override GenRule? ToRule() => Structure == null ? null
		: new StructureRule(Structure.Id, Terrain?.Value ?? 0, Count, Spacing, Where?.Value ?? Core.Generation.Where.Anywhere, Distance);
}

/// <summary>Paints roads between the structures and across the map.</summary>
public sealed partial class RoadRuleItem(GeneratorTabViewModel owner) : RuleItem(owner)
{
	public override string Title => "Roads";
	public override string IconKey => "I.Path";
	public IReadOnlyList<TerrainChoice> RoadTerrains => Owner.TerrainChoices;
	[ObservableProperty] private TerrainChoice? _terrain;
	[ObservableProperty] private int _width = 1;
	[ObservableProperty] private bool _connectStructures = true;
	[ObservableProperty] private int _throughRoads = 1;
	[ObservableProperty] private int _wiggle = 50;

	partial void OnTerrainChanged(TerrainChoice? value) => Changed();
	partial void OnWidthChanged(int value) => Changed();
	partial void OnConnectStructuresChanged(bool value) => Changed();
	partial void OnThroughRoadsChanged(int value) => Changed();
	partial void OnWiggleChanged(int value) => Changed();

	public override GenRule? ToRule() => Terrain == null ? null
		: new RoadRule(Terrain.Value, Width, ConnectStructures, ThroughRoads, Wiggle / 100.0);
}

/// <summary>Scatters sprites: trees, bushes, rocks, barrels by the houses...</summary>
public sealed partial class SpriteRuleItem : RuleItem
{
	public SpriteRuleItem(GeneratorTabViewModel owner) : base(owner) => _mixWith = owner.SpriteChoicesWithNone[0];

	public override string Title => "Sprites";
	public override string IconKey => "I.Scatter";
	public IReadOnlyList<SpriteChoice> Sprites => Owner.SpriteChoices;
	public IReadOnlyList<SpriteChoice> MixChoices => Owner.SpriteChoicesWithNone;
	[ObservableProperty] private SpriteChoice? _sprite;
	[ObservableProperty] private SpriteChoice? _mixWith;
	[ObservableProperty] private TerrainChoice? _terrain;
	[ObservableProperty] private int _density = 30;
	[ObservableProperty] private int _spacing = 14;
	[ObservableProperty] private int _clumping;
	[ObservableProperty] private WhereChoice? _where;
	[ObservableProperty] private int _distance = 2;

	partial void OnSpriteChanged(SpriteChoice? value) => Changed();
	partial void OnMixWithChanged(SpriteChoice? value) => Changed();
	partial void OnTerrainChanged(TerrainChoice? value) => Changed();
	partial void OnDensityChanged(int value) => Changed();
	partial void OnSpacingChanged(int value) => Changed();
	partial void OnClumpingChanged(int value) => Changed();
	partial void OnWhereChanged(WhereChoice? value) => Changed();
	partial void OnDistanceChanged(int value) => Changed();

	public override GenRule? ToRule() => Sprite?.Path == null ? null
		: new ScatterRule(new[] { Sprite.Path, MixWith?.Path }.OfType<string>().ToList(), Terrain?.Value ?? 0, Density / 100.0, Spacing,
			Clumping / 100.0, Where?.Value ?? Core.Generation.Where.Anywhere, Distance);
}

/// <summary>Sprinkles random tiles from a tileset selection.</summary>
public sealed partial class DetailRuleItem(GeneratorTabViewModel owner) : RuleItem(owner)
{
	public override string Title => "Detail tiles";
	public override string IconKey => "I.Tiles";
	public IReadOnlyList<Tileset> Tilesets => Owner.Tilesets;
	[ObservableProperty] private Tileset? _tileset;
	[ObservableProperty] private Bitmap? _tilesetBitmap;
	[ObservableProperty] private PixelRect _selection = new(0, 0, 1, 1);
	[ObservableProperty] private TerrainChoice? _terrain;
	[ObservableProperty] private int _density = 5;
	[ObservableProperty] private WhereChoice? _where;
	[ObservableProperty] private int _distance = 2;

	partial void OnTilesetChanged(Tileset? value)
	{
		TilesetBitmap = value != null ? Owner.Session.Assets.Bitmap(value.Image) : null;
		Changed();
	}

	partial void OnSelectionChanged(PixelRect value) => Changed();
	partial void OnTerrainChanged(TerrainChoice? value) => Changed();
	partial void OnDensityChanged(int value) => Changed();
	partial void OnWhereChanged(WhereChoice? value) => Changed();
	partial void OnDistanceChanged(int value) => Changed();

	public List<int> Tiles
	{
		get
		{
			if (Tileset is not { } ts || Owner.Session.Assets.Image(ts.Image) is not { } img)
				return [];
			int cols = ts.Columns(img.Width);
			var ids = new List<int>();
			for (int y = Selection.Y; y < Selection.Y + Math.Max(1, Selection.Height); y++)
				for (int x = Selection.X; x < Selection.X + Math.Max(1, Selection.Width); x++)
					ids.Add(y * cols + x);
			return ids;
		}
		set
		{
			if (Tileset is not { } ts || Owner.Session.Assets.Image(ts.Image) is not { } img || value.Count == 0)
				return;
			int cols = ts.Columns(img.Width);
			int x0 = value.Min(i => i % cols), y0 = value.Min(i => i / cols);
			Selection = new PixelRect(x0, y0, value.Max(i => i % cols) - x0 + 1, value.Max(i => i / cols) - y0 + 1);
		}
	}

	public override GenRule? ToRule() => Tileset == null ? null
		: new DetailRule(Tileset.Id, Tiles, Terrain?.Value ?? 0, Density / 100.0, Where?.Value ?? Core.Generation.Where.Anywhere, Distance);
}

// =====================================================================================================
// The view
// =====================================================================================================

/// <summary>
/// The Generate view: the terrain (a height map split into bands) and a list of rules that run in order
/// (structures, roads, sprites, detail tiles), with a live preview. The settings are kept in the project,
/// so a map can be generated again later; Create map writes the result as a new map.
/// </summary>
public sealed partial class GeneratorTabViewModel : DocumentViewModel
{
	readonly UndoStack _undo = new();
	readonly DispatcherTimer _timer;
	int _version;
	bool _loading = true;

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }

	public static IReadOnlyList<WhereChoice> Wheres { get; } =
	[
		new(Where.Anywhere, "anywhere"),
		new(Where.NearRoads, "near roads"),
		new(Where.AwayFromRoads, "away from roads"),
		new(Where.NearStructures, "near structures"),
		new(Where.AwayFromStructures, "away from structures"),
		new(Where.NearWater, "near water"),
		new(Where.AwayFromWater, "away from water"),
	];

	public GeneratorTabViewModel(MainViewModel main, ProjectSession session)
	{
		Main = main;
		Session = session;
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
		_timer.Tick += (_, _) =>
		{
			_timer.Stop();
			_ = RegenerateAsync();
		};
		var project = session.Project;
		TerrainSets = project.TerrainSets;
		Tilesets = project.Tilesets;
		_terrainSet = TerrainSets.FirstOrDefault();
		_tileSize = main.ActiveTab?.Map.TileSize ?? project.Tilesets.FirstOrDefault()?.TileWidth ?? 16;
		_seed = Random.Shared.Next(1, 100000);
		_name = "Generated";
		SpriteChoicesWithNone.Add(new SpriteChoice(null, "(none)", null));
		foreach (var st in StructureLibrary.For(project).Structures)
			StructureChoices.Add(new StructureChoice(st.Id, st.Name, Structures.StructureWindow.Thumbnail(st, project, session)));
		RebuildTerrains();
		ResetBands();
		_loading = false;
	}

	/// <summary>Loads the sprite lists, then the saved settings (or sensible default rules), then generates.</summary>
	public async Task InitAsync()
	{
		_loading = true;
		var paths = new List<string>();
		foreach (var lib in Session.Project.SpriteLibraries)
			paths.AddRange(await Session.SpritesAsync(lib));
		await Session.Assets.EnsureAsync(paths.Concat(Tilesets.Select(t => t.Image)));
		foreach (var p in paths)
		{
			var choice = new SpriteChoice(p, System.IO.Path.GetFileNameWithoutExtension(p), Session.SpriteThumbnail(p));
			SpriteChoices.Add(choice);
			SpriteChoicesWithNone.Add(choice);
		}
		if (Session.Project.PluginData.TryGetValue(MapGenerator.DataKey, out var json))
		{
			try
			{
				Load(GeneratorSettings.FromJson(json));
			}
			catch (Exception)
			{
				DefaultRules();
			}
		}
		else
			DefaultRules();
		_loading = false;
		await RegenerateAsync();
	}

	// ---------------------------------------------------------------- document

	public override string Path => "Generate map";
	public override string Title => "Generate map";
	public override bool IsDirty => false;
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.Generate");
	public override string Breadcrumb => "Generate map";
	public override Task SaveAsync() => Task.CompletedTask;
	public override void Close()
	{
		_timer.Stop();
		_running?.Cancel();
	}

	// ---------------------------------------------------------------- map and terrain

	[ObservableProperty] private string _name;
	[ObservableProperty] private int _width = 64;
	[ObservableProperty] private int _height = 48;
	[ObservableProperty] private int _tileSize;
	[ObservableProperty] private bool _wrapX;
	[ObservableProperty] private bool _wrapY;
	[ObservableProperty] private int _seed;
	public IReadOnlyList<string> Shapes { get; } = ["Natural", "Island", "Lake"];
	[ObservableProperty] private string _shape = "Natural";
	[ObservableProperty] private int _featureSize = 16;
	[ObservableProperty] private int _detail = 4;
	[ObservableProperty] private int _roughness = 50;
	[ObservableProperty] private int _smoothing = 1;

	public IReadOnlyList<TerrainSet> TerrainSets { get; }
	[ObservableProperty] private TerrainSet? _terrainSet;
	public ObservableCollection<TerrainChoice> TerrainChoices { get; } = new();
	/// <summary>The terrains plus "any land", for rules.</summary>
	public ObservableCollection<TerrainChoice> RuleTerrainChoices { get; } = new();
	public ObservableCollection<BandItem> Bands { get; } = new();

	partial void OnNameChanged(string value) => OnPropertyChanged(nameof(PathPreview));
	partial void OnWidthChanged(int value) => SizeChanged();
	partial void OnHeightChanged(int value) => SizeChanged();
	partial void OnTileSizeChanged(int value) => SizeChanged();

	void SizeChanged()
	{
		OnPropertyChanged(nameof(SizeText));
		Schedule();
	}
	partial void OnWrapXChanged(bool value) => Schedule();
	partial void OnWrapYChanged(bool value) => Schedule();
	partial void OnSeedChanged(int value) => Schedule();
	partial void OnShapeChanged(string value) => Schedule();
	partial void OnFeatureSizeChanged(int value) => Schedule();
	partial void OnDetailChanged(int value) => Schedule();
	partial void OnRoughnessChanged(int value) => Schedule();
	partial void OnSmoothingChanged(int value) => Schedule();

	partial void OnTerrainSetChanged(TerrainSet? value)
	{
		if (_loading)
			return;
		RebuildTerrains();
		ResetBands();
		_loading = true;
		DefaultRules();
		_loading = false;
		Schedule();
	}

	void RebuildTerrains()
	{
		TerrainChoices.Clear();
		RuleTerrainChoices.Clear();
		RuleTerrainChoices.Add(new TerrainChoice(0, "any land", Brushes.Transparent));
		if (TerrainSet is { } set)
			for (int i = 0; i < set.Terrains.Count; i++)
			{
				var t = set.Terrains[i];
				var choice = new TerrainChoice((byte)(i + 1), t.Name, new SolidColorBrush(Color.FromRgb(t.Color.R, t.Color.G, t.Color.B)));
				TerrainChoices.Add(choice);
				RuleTerrainChoices.Add(choice);
			}
	}

	TerrainChoice? Terrain(byte value) => RuleTerrainChoices.FirstOrDefault(c => c.Value == value);

	/// <summary>The terrain most of the land will be (the biggest non-liquid band).</summary>
	TerrainChoice? LandTerrain()
	{
		if (TerrainSet is not { } set)
			return null;
		var land = MapGenerator.DefaultBands(set).Where(b => set.Terrains[b.Terrain - 1].Style != TerrainStyle.Animated).MaxBy(b => b.Coverage);
		return land != null ? Terrain(land.Terrain) : RuleTerrainChoices[0];
	}

	/// <summary>Bands back to the defaults for the terrain set: liquids lowest, the main land, then the rest.</summary>
	[RelayCommand]
	void ResetBands()
	{
		Bands.Clear();
		if (TerrainSet is { } set)
		{
			// the road terrain is left to the roads, so they stand out (add it back as a band for patches)
			byte road = MapGenerator.DefaultRoadTerrain(set);
			var bands = MapGenerator.DefaultBands(set);
			if (bands.Count(b => set.Terrains[b.Terrain - 1].Style != TerrainStyle.Animated) > 1)
				bands.RemoveAll(b => b.Terrain == road);
			foreach (var b in bands)
				Bands.Add(new BandItem(this, TerrainChoices.FirstOrDefault(c => c.Value == b.Terrain), (int)Math.Round(b.Coverage)));
		}
		Schedule();
	}

	[RelayCommand]
	void AddBand()
	{
		Bands.Add(new BandItem(this, TerrainChoices.LastOrDefault(), 10));
		Schedule();
	}

	public void RemoveBand(BandItem band)
	{
		Bands.Remove(band);
		Schedule();
	}

	public void MoveBand(BandItem band, int delta)
	{
		int i = Bands.IndexOf(band), j = i + delta;
		if (i < 0 || j < 0 || j >= Bands.Count)
			return;
		Bands.Move(i, j);
		Schedule();
	}

	[RelayCommand]
	void RandomizeSeed() => Seed = Random.Shared.Next(1, 100000);

	// ---------------------------------------------------------------- rules

	public ObservableCollection<RuleItem> Rules { get; } = new();
	public ObservableCollection<SpriteChoice> SpriteChoices { get; } = new();
	public ObservableCollection<SpriteChoice> SpriteChoicesWithNone { get; } = new();
	public ObservableCollection<StructureChoice> StructureChoices { get; } = new();
	public IReadOnlyList<Tileset> Tilesets { get; }
	public bool HasRules => Rules.Count > 0;

	WhereChoice WhereOf(Where w) => Wheres.First(c => c.Value == w);

	[RelayCommand]
	void AddRule(string kind)
	{
		RuleItem? rule = kind switch
		{
			"structures" when StructureChoices.Count == 0 => Fail("No structures yet: make some in the Structures window first."),
			"structures" => new StructureRuleItem(this) { Structure = StructureChoices[0], Terrain = LandTerrain(), Where = WhereOf(Where.Anywhere) },
			"roads" => new RoadRuleItem(this) { Terrain = RoadTerrain() },
			"sprites" when SpriteChoices.Count == 0 => Fail("No sprites yet: add a sprite library in Project Settings."),
			"sprites" => new SpriteRuleItem(this) { Sprite = SpriteChoices[0], Terrain = LandTerrain(), Where = WhereOf(Where.Anywhere) },
			"details" when Tilesets.Count == 0 => Fail("No tilesets yet: add one in Project Settings."),
			"details" => new DetailRuleItem(this) { Tileset = Tilesets[0], Terrain = LandTerrain(), Where = WhereOf(Where.AwayFromRoads) },
			_ => null,
		};
		if (rule == null)
			return;
		Rules.Add(rule);
		OnPropertyChanged(nameof(HasRules));
		Schedule();
	}

	RuleItem? Fail(string message)
	{
		Main.Status = message;
		return null;
	}

	TerrainChoice? RoadTerrain() => TerrainSet is { } set ? Terrain(MapGenerator.DefaultRoadTerrain(set)) : null;

	public void RemoveRule(RuleItem rule)
	{
		Rules.Remove(rule);
		OnPropertyChanged(nameof(HasRules));
		Schedule();
	}

	public void MoveRule(RuleItem rule, int delta)
	{
		int i = Rules.IndexOf(rule), j = i + delta;
		if (i < 0 || j < 0 || j >= Rules.Count)
			return;
		Rules.Move(i, j);
		Schedule();
	}

	/// <summary>
	/// A starting set of rules from what the project has: its structures (a few of each), roads joining them,
	/// trees clumped into woods away from the roads, bushes and rocks scattered, barrels and crates by the buildings.
	/// </summary>
	[RelayCommand]
	void DefaultRules()
	{
		Rules.Clear();
		var land = LandTerrain();
		foreach (var st in StructureChoices.Take(3))
			Rules.Add(new StructureRuleItem(this) { Structure = st, Terrain = land, Count = 3, Spacing = 3, Where = WhereOf(Where.AwayFromWater), Distance = 2 });
		if (RoadTerrain() is { } road)
			Rules.Add(new RoadRuleItem(this) { Terrain = road, ThroughRoads = StructureChoices.Count > 0 ? 1 : 2 });
		// a sprite whose name has a word starting with one of these ("fir" must not find "campfire")
		SpriteChoice? Named(params string[] words) => SpriteChoices.FirstOrDefault(s =>
			System.Text.RegularExpressions.Regex.Split(s.Name, "[^A-Za-z]+").Any(part => words.Any(w => part.StartsWith(w, StringComparison.OrdinalIgnoreCase))));
		var tree = Named("tree", "oak");
		var pine = Named("pine", "fir", "spruce");
		if ((tree ?? pine) is { } forest)
			Rules.Add(new SpriteRuleItem(this)
			{
				Sprite = forest, MixWith = tree != null && pine != null ? pine : SpriteChoicesWithNone[0], Terrain = land,
				Density = 75, Spacing = 14, Clumping = 60, Where = WhereOf(Where.AwayFromRoads), Distance = 1,
			});
		foreach (var (sprite, density) in new[] { (Named("barrel", "crate"), 40), (Named("bush", "shrub"), 12), (Named("rock", "stone", "boulder"), 6) })
			if (sprite != null)
				Rules.Add(new SpriteRuleItem(this)
				{
					Sprite = sprite, Terrain = land, Density = density, Spacing = 12,
					Where = density == 40 ? WhereOf(Where.NearStructures) : WhereOf(Where.AwayFromRoads), Distance = density == 40 ? 1 : 0,
				});
		if (Rules.All(r => r is not SpriteRuleItem) && SpriteChoices.Count > 0)
			Rules.Add(new SpriteRuleItem(this) { Sprite = SpriteChoices[0], Terrain = land, Density = 15, Where = WhereOf(Where.Anywhere) });
		OnPropertyChanged(nameof(HasRules));
		Schedule();
	}

	// ---------------------------------------------------------------- settings <-> generator

	/// <summary>The settings as the generator takes them.</summary>
	public GeneratorSettings Settings() => new()
	{
		Name = Name.Trim().Length > 0 ? Name.Trim() : "Generated",
		Width = Math.Clamp(CellsWide, 1, MapGenerator.MaxSize),
		Height = Math.Clamp(CellsHigh, 1, MapGenerator.MaxSize),
		TileSize = Math.Clamp(TileSize, 1, 256),
		WrapX = WrapX,
		WrapY = WrapY,
		Seed = Seed,
		TerrainSetId = TerrainSet?.Id ?? "",
		Shape = Enum.TryParse<LandShape>(Shape, out var shape) ? shape : LandShape.Natural,
		FeatureSize = Math.Max(1, FeatureSize),
		Detail = Detail,
		Roughness = Roughness / 100.0,
		Smoothing = Smoothing,
		Bands = Bands.Where(b => b.Terrain != null).Select(b => new TerrainBand(b.Terrain!.Value, b.Coverage)).ToList(),
		Rules = Rules.Where(r => r.Enabled).Select(r => r.ToRule()).OfType<GenRule>().ToList(),
	};

	/// <summary>Restores saved settings (rules whose sprites or structures are gone are dropped).</summary>
	void Load(GeneratorSettings s)
	{
		Name = s.Name;
		Width = s.Width;
		Height = s.Height;
		TileSize = s.TileSize;
		WrapX = s.WrapX;
		WrapY = s.WrapY;
		Seed = s.Seed;
		if (TerrainSets.FirstOrDefault(t => t.Id == s.TerrainSetId) is { } set)
		{
			TerrainSet = set;
			RebuildTerrains();
		}
		Shape = s.Shape.ToString();
		FeatureSize = (int)s.FeatureSize;
		Detail = s.Detail;
		Roughness = (int)Math.Round(s.Roughness * 100);
		Smoothing = s.Smoothing;
		Bands.Clear();
		foreach (var b in s.Bands)
			Bands.Add(new BandItem(this, TerrainChoices.FirstOrDefault(c => c.Value == b.Terrain), (int)Math.Round(b.Coverage)));
		Rules.Clear();
		SpriteChoice? Sprite(string? path) => SpriteChoices.FirstOrDefault(c => c.Path == path);
		foreach (var rule in s.Rules)
		{
			RuleItem? item = rule switch
			{
				StructureRule r when StructureChoices.FirstOrDefault(c => c.Id == r.StructureId) is { } st => new StructureRuleItem(this)
					{ Structure = st, Terrain = Terrain(r.OnTerrain), Count = r.Count, Spacing = r.Spacing, Where = WhereOf(r.Where), Distance = r.Distance },
				RoadRule r => new RoadRuleItem(this)
					{ Terrain = TerrainChoices.FirstOrDefault(c => c.Value == r.Terrain), Width = r.Width, ConnectStructures = r.ConnectStructures, ThroughRoads = r.ThroughRoads, Wiggle = (int)Math.Round(r.Wiggle * 100) },
				ScatterRule r when Sprite(r.Sprites.FirstOrDefault()) is { } sp => new SpriteRuleItem(this)
				{
					Sprite = sp, MixWith = Sprite(r.Sprites.Skip(1).FirstOrDefault()) ?? SpriteChoicesWithNone[0], Terrain = Terrain(r.OnTerrain),
					Density = (int)Math.Round(r.Density * 100), Spacing = r.Spacing, Clumping = (int)Math.Round(r.Clumping * 100), Where = WhereOf(r.Where), Distance = r.Distance,
				},
				DetailRule r when Tilesets.FirstOrDefault(t => t.Id == r.TilesetId) is { } ts => DetailItem(ts, r),
				_ => null,
			};
			if (item != null)
				Rules.Add(item);
		}
		OnPropertyChanged(nameof(HasRules));
	}

	DetailRuleItem DetailItem(Tileset ts, DetailRule r)
	{
		var item = new DetailRuleItem(this) { Tileset = ts, Terrain = Terrain(r.OnTerrain), Density = (int)Math.Round(r.Density * 100), Where = WhereOf(r.Where), Distance = r.Distance };
		item.Tiles = r.Tiles.ToList();
		return item;
	}

	// ---------------------------------------------------------------- generating

	[ObservableProperty] private Bitmap? _previewBitmap;
	[ObservableProperty] private string _previewText = "";
	[ObservableProperty] private bool _isBusy;
	public string PathPreview => Session.NewMapPath(Name);
	public bool IsValid => CellsWide is > 0 and <= MapGenerator.MaxSize && CellsHigh is > 0 and <= MapGenerator.MaxSize && TileSize is > 0 and <= 256
		&& TerrainSet != null && Bands.Any(b => b.Terrain != null && b.Coverage > 0);

	/// <summary>The size can be typed in cells or in pixels (a screen-sized map: 2560 × 1440 px).</summary>
	public IReadOnlyList<string> SizeUnits { get; } = ["cells", "px"];
	[ObservableProperty] private string _sizeUnit = "cells";
	bool InPixels => SizeUnit == "px";
	public int CellsWide => InPixels ? (Width + Math.Max(1, TileSize) - 1) / Math.Max(1, TileSize) : Width;
	public int CellsHigh => InPixels ? (Height + Math.Max(1, TileSize) - 1) / Math.Max(1, TileSize) : Height;
	/// <summary>The size in the other unit, e.g. "= 40960 × 23040 px", plus a note for big maps.</summary>
	public string SizeText
	{
		get
		{
			string other = InPixels ? $"= {CellsWide} × {CellsHigh} cells" : $"= {CellsWide * TileSize} × {CellsHigh * TileSize} px";
			if (CellsWide > MapGenerator.MaxSize || CellsHigh > MapGenerator.MaxSize)
				return $"{other} · at most {MapGenerator.MaxSize} cells a side";
			return (long)CellsWide * CellsHigh > 1_000_000 ? $"{other} · big: a few seconds to generate" : other;
		}
	}

	partial void OnSizeUnitChanged(string value)
	{
		// keep the same map when switching units
		if (_loading)
			return;
		int ts = Math.Max(1, TileSize);
		_loading = true;
		(Width, Height) = value == "px" ? (Width * ts, Height * ts) : ((Width + ts - 1) / ts, (Height + ts - 1) / ts);
		_loading = false;
		OnPropertyChanged(nameof(SizeText));
		Schedule();
	}

	/// <summary>Regenerates shortly after the last change.</summary>
	public void Schedule()
	{
		if (_loading)
			return;
		_timer.Stop();
		_timer.Start();
		OnPropertyChanged(nameof(IsValid));
	}

	/// <summary>The last generated map (what Create map writes, and what the preview shows).</summary>
	[ObservableProperty] private MapDocument? _generated;
	/// <summary>The cell under the pointer in the preview.</summary>
	[ObservableProperty] private string _hoverText = "";

	CancellationTokenSource? _running;

	public async Task RegenerateAsync()
	{
		if (!IsValid)
		{
			PreviewText = TerrainSet == null ? "Add a terrain set first (Project Settings › Terrain sets)."
				: CellsWide > MapGenerator.MaxSize || CellsHigh > MapGenerator.MaxSize || CellsWide < 1 || CellsHigh < 1 ? $"The map must be 1 to {MapGenerator.MaxSize} cells a side."
				: "Give at least one band some coverage.";
			return;
		}
		int version = ++_version;
		// a newer request makes the running one stop early
		_running?.Cancel();
		var cancel = new CancellationTokenSource();
		_running = cancel;
		var settings = Settings();
		var project = Session.Project;
		var assets = Session.Assets;
		// everything the preview draws must be loaded first
		var paths = project.TerrainSet(settings.TerrainSetId)?.Terrains.Select(t => t.Texture).OfType<string>().ToList() ?? [];
		paths.AddRange(settings.Rules.OfType<ScatterRule>().SelectMany(r => r.Sprites));
		paths.AddRange(project.Tilesets.Select(t => t.Image));
		await assets.EnsureAsync(paths);
		IsBusy = true;
		var clock = System.Diagnostics.Stopwatch.StartNew();
		MapDocument map;
		byte[] pixels;
		int pw, ph;
		try
		{
			(map, pixels, pw, ph) = await Task.Run(() =>
			{
				var m = MapGenerator.Generate(settings, project, cancel.Token);
				var img = Preview(m, project, assets);
				return (m, AssetStore.ToPremultipliedBgra(img), img.Width, img.Height);
			}, cancel.Token);
		}
		catch (OperationCanceledException)
		{
			return; // a newer request is on its way
		}
		if (version != _version)
			return;
		IsBusy = false;
		Generated = map;
		PreviewBitmap = AssetStore.ToBitmap(pw, ph, pixels);
		int sprites = map.Layers.OfType<ObjectLayer>().Sum(l => l.Objects.Count);
		int structures = map.Layers.OfType<StructureLayer>().Sum(l => l.Placements.Count);
		var counts = map.Layers.OfType<TerrainLayer>().First().Corners.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
		int total = Math.Max(1, counts.Values.Sum());
		string mix = string.Join(", ", TerrainChoices.Where(c => counts.ContainsKey(c.Value)).Select(c => $"{c.Name} {100.0 * counts[c.Value] / total:0}%"));
		PreviewText = $"{map.Width} × {map.Height} cells · {mix} · {structures} structures · {sprites} sprites · {clock.ElapsedMilliseconds} ms";
	}

	/// <summary>The overview (one pixel per cell): what the preview shows zoomed out; zoomed in it renders the real thing.</summary>
	static Image32 Preview(MapDocument map, Project project, IMapAssets assets) => new MapRenderer(map, project, assets).RenderOverview();

	/// <summary>Writes the generated map into the project's maps folder and opens it; the settings are kept in the project.</summary>
	[RelayCommand]
	async Task Create()
	{
		if (!IsValid)
			return;
		_timer.Stop();
		await RegenerateAsync(); // make sure it matches the settings exactly
		if (Generated is not { } map)
			return;
		var path = Session.NewMapPath(Name);
		map.Id = System.IO.Path.GetFileNameWithoutExtension(path);
		map.Name = Name.Trim().Length > 0 ? Name.Trim() : "Generated";
		map.Layers.Add(new ObjectLayer { Name = "Markers" });
		await Session.Workspace.WriteAsync(path, MapFile.Write(map));
		Session.Project.PluginData[MapGenerator.DataKey] = Settings().ToJson();
		Session.MarkChanged();
		await Main.OnMapGeneratedAsync(path);
		Main.Status = $"Generated {path} (seed {Seed}). The rules are saved with the project.";
	}
}
