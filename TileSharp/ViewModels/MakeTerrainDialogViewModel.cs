using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Where a new terrain's texture comes from: a block of grid tiles, or an image (still or animated).</summary>
public abstract record TerrainSource(string Name)
{
	/// <summary>Tiles of a grid tileset (a block; one animated tile brings its frames).</summary>
	public sealed record Tiles(Tileset Set, int Column, int Row, int Width, int Height) : TerrainSource(Set.Name);

	/// <summary>An image used as it is (an image library tile or sprite, animated ones animate).</summary>
	public sealed record Image(string Path) : TerrainSource(System.IO.Path.GetFileNameWithoutExtension(Path));
}

/// <summary>
/// Makes a terrain from any tile or image: its texture is the tile (cut out into terrains/textures, with its
/// frames when it's animated) or the image itself; its colours come from it. Optionally saved as a material too.
/// </summary>
public sealed partial class MakeTerrainDialogViewModel : DialogViewModel
{
	readonly TerrainSource _source;

	public MakeTerrainDialogViewModel(MainViewModel main, TerrainSource source) : base(main)
	{
		_source = source;
		_name = source switch
		{
			TerrainSource.Image i => System.IO.Path.GetFileNameWithoutExtension(i.Path).Replace('_', ' '),
			TerrainSource.Tiles t => $"{t.Set.Name} {t.Row * 1000 + t.Column}",
			_ => "Terrain",
		};
		var current = main.CurrentMap?.ActiveLayer is TerrainLayer layer ? main.Session?.Project.TerrainSet(layer.TerrainSetId) : null;
		_terrainSet = current ?? TerrainSets.FirstOrDefault();
		_style = Animated ? TerrainStyle.Animated : TerrainStyle.Texture;
	}

	public override string Title => "Make terrain";
	public IReadOnlyList<TerrainSet> TerrainSets => Main.Session?.Project.TerrainSets ?? (IReadOnlyList<TerrainSet>)[];
	public static TerrainStyle[] Styles { get; } = Enum.GetValues<TerrainStyle>();

	[ObservableProperty] private string _name;
	[ObservableProperty] private TerrainSet? _terrainSet;
	[ObservableProperty] private TerrainStyle _style;
	/// <summary>Also start a surface with the image as its first layer (to add your own layers over it).</summary>
	[ObservableProperty] private bool _asSurface;
	[ObservableProperty] private string? _error;

	/// <summary>The source moves: an animated tile or image.</summary>
	public bool Animated => _source switch
	{
		TerrainSource.Tiles { Width: 1, Height: 1 } t => TileId(t) is { } id && t.Set.Animations.ContainsKey(id),
		TerrainSource.Image i => Main.Session?.Project.SpriteSheet(i.Path) is { FrameCount: > 1 },
		_ => false,
	};

	public string SourceText => _source switch
	{
		TerrainSource.Tiles t => $"{(t.Width * t.Height == 1 ? "Tile" : $"{t.Width} × {t.Height} tiles")} of {t.Set.Name}, saved as a texture in {TexturesFolder}"
		                         + (Animated ? " with its frames" : ""),
		TerrainSource.Image i => $"{i.Path}{(Animated ? " (animated)" : "")}, used as it is",
		_ => "",
	};

	public const string TexturesFolder = "terrains/textures";

	/// <summary>The id of the block's top-left tile (needs the tileset's image to know its columns).</summary>
	int? TileId(TerrainSource.Tiles t) =>
		Main.Session?.Assets.Image(t.Set.Image) is { } img ? t.Row * t.Set.Columns(img.Width) + t.Column : null;

	[RelayCommand]
	void Cancel() => Close();

	[RelayCommand]
	async Task Create()
	{
		if (Main.Session is not { } s || TerrainSet is not { } set)
		{
			Error = "Choose a terrain set (or make one first).";
			return;
		}
		var name = Name.Trim().Length > 0 ? Name.Trim() : "Terrain";
		string texture;
		Image32 sample;
		switch (_source)
		{
			case TerrainSource.Image i:
				await s.Assets.EnsureAsync([i.Path]);
				if (s.Assets.Image(i.Path) is not { } img)
				{
					Error = $"Can't read {i.Path}.";
					return;
				}
				texture = i.Path;
				sample = s.Project.SpriteSheet(i.Path) is { } sheet && sheet.FrameCount > 0
					? PixelEditing.Copy(img, Area(sheet.FrameRect(0, img.Width)))
					: img;
				break;
			case TerrainSource.Tiles t:
				await s.Assets.EnsureAsync([t.Set.Image]);
				if (s.Assets.Image(t.Set.Image) is not { } atlas)
				{
					Error = $"Can't read {t.Set.Image}.";
					return;
				}
				texture = await s.Workspace.UniquePathAsync(TexturesFolder, Project.MakeId(name, []), ".png");
				int cols = t.Set.Columns(atlas.Width), id = t.Row * cols + t.Column;
				if (t is { Width: 1, Height: 1 } && t.Set.Animations.TryGetValue(id, out var anim) && anim.Frames.Count > 0)
				{
					// an animated tile: its frames side by side, timing in the texture's sidecar
					var (strip, frames) = AnimatedTiles.Strip(t.Set, atlas, anim, texture);
					await s.Workspace.WriteAsync(texture, Png.Encode(strip));
					s.Assets.SetLive(texture, strip);
					s.Project.SpriteSheets.Add(frames);
					sample = PixelEditing.Copy(strip, new PixelArea(0, 0, frames.FrameWidth, frames.FrameHeight));
				}
				else
				{
					var block = new Image32(t.Width * t.Set.TileWidth, t.Height * t.Set.TileHeight);
					for (int y = 0; y < t.Height; y++)
						for (int x = 0; x < t.Width; x++)
						{
							var (sx, sy) = t.Set.TilePosition((t.Row + y) * cols + t.Column + x, atlas.Width);
							block.DrawRegion(atlas, sx, sy, t.Set.TileWidth, t.Set.TileHeight, x * t.Set.TileWidth, y * t.Set.TileHeight);
						}
					await s.Workspace.WriteAsync(texture, Png.Encode(block));
					s.Assets.SetLive(texture, block);
					sample = block;
				}
				break;
			default:
				return;
		}
		var def = TerrainDef.FromTexture(texture, sample, Style);
		def.Name = name;
		Surface? surface = null;
		if (AsSurface)
		{
			surface = new Surface { Id = Project.MakeId(name, s.Project.Surfaces.Select(x => x.Id)), Name = name, Color = def.Color };
			surface.Layers.Add(new SurfaceLayer { Name = "Body", Image = texture, From = 0, To = SurfaceLayer.Far });
			s.AddSurface(surface);
			def.Surface = surface.Id;
		}
		set.Terrains.Add(def);
		s.Project.ApplySurfaces();
		s.MarkSetChanged(set);
		s.MarkChanged();
		Close();
		await Main.SaveProjectAsync();
		await Main.RefreshSurfaceListAsync();
		if (await Main.OpenTerrainSetAsync(set) is { } tab)
			tab.SelectedTerrain = tab.Terrains.LastOrDefault();
		Main.Status = $"Made the terrain {name} in {set.Name} from {texture}" + (AsSurface ? ", and the surface of the same name: add your own layers to it in the surface editor." : ".");
	}

	static PixelArea Area((int x, int y, int w, int h) r) => new(r.x, r.y, r.w, r.h);
}
