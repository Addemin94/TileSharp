using System.Text.Json;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;

namespace TileSharp.Core.Model;

public enum TerrainStyle
{
	/// <summary>A tileable texture with an optional rim colour along its edge.</summary>
	Texture,
	/// <summary>
	/// Water, lava, magic...: shore, shallow and deep bands, glints and drifting waves, over the colours or an
	/// animated texture (frames).
	/// </summary>
	Animated,
}

/// <summary>How a terrain's edge is shaped where it meets others.</summary>
public enum EdgeShape
{
	/// <summary>Rounded, broken up by noise (roughness and grain).</summary>
	Organic,
	/// <summary>Clean, rounded transitions.</summary>
	Smooth,
	/// <summary>Square quarters of cells, like classic autotiles.</summary>
	Blocky,
}

/// <summary>
/// The look of a terrain's edges. The defaults are TileSharp's original look, so terrains made before these
/// settings existed don't change. Widths are fractions of a cell.
/// </summary>
public readonly record struct TerrainEdge(
	EdgeShape Shape = EdgeShape.Organic,
	float Roughness = 0.35f,
	int Grain = 1,
	float Spread = 0,
	float RimWidth = 0.07f,
	float ShadowWidth = 0,
	float ShadowOpacity = 0.35f,
	float ShoreWidth = 0.08f,
	float ShallowWidth = 0.3f,
	float Glints = 1)
{
	// spelled out: a record struct's "new()" would skip the parameter defaults and give all zeros
	public static readonly TerrainEdge Default = new(EdgeShape.Organic, 0.35f, 1, 0, 0.07f, 0, 0.35f, 0.08f, 0.3f, 1);
}

public sealed class TerrainDef
{
	public string Name { get; set; } = "Terrain";
	public TerrainStyle Style { get; set; } = TerrainStyle.Texture;
	/// <summary>Tileable texture, project-relative path (Texture style).</summary>
	public string? Texture { get; set; }
	/// <summary>Palette swatch, and the fill when the texture is missing.</summary>
	public Rgba Color { get; set; } = new(128, 128, 128);
	/// <summary>Edge colour drawn just outside the terrain (Texture style), or null for none.</summary>
	public Rgba? Rim { get; set; }
	public Rgba Deep { get; set; } = new(40, 80, 130);
	public Rgba Shallow { get; set; } = new(70, 130, 170);
	public Rgba Shore { get; set; } = new(110, 96, 64);
	public Rgba Glint { get; set; } = new(200, 230, 255);
	/// <summary>Blocks movement (water, lava, chasms) in the collision map.</summary>
	public bool Solid { get; set; }
	/// <summary>How its edges look: shape, roughness, spread, rim, shadow, liquid bands.</summary>
	public TerrainEdge Edge { get; set; } = TerrainEdge.Default;
	/// <summary>Drawing order: higher draws over lower; equal ones keep the set's order (later over earlier).</summary>
	public int Priority { get; set; }
	/// <summary>Animated style: little wave strokes drift across it and glints twinkle.</summary>
	public bool Waves { get; set; } = true;
	/// <summary>
	/// The surface (its id) the terrain is drawn with, or null for its own look. The terrain's edge settings still
	/// shape it; set files only store the link.
	/// </summary>
	public string? Surface { get; set; }
	/// <summary>The surface itself, found by <see cref="Project.ApplySurfaces"/> (null: none, or it's missing).</summary>
	public Surface? SurfaceLook { get; set; }

	/// <summary>A look made from a texture (a tile, a block of tiles, an image): its colours come from the texture.</summary>
	public static TerrainDef FromTexture(string texture, Image32 sample, TerrainStyle style)
	{
		var avg = sample.AverageColor();
		Rgba Shade(double f) => new((byte)Math.Clamp(avg.R * f, 0, 255), (byte)Math.Clamp(avg.G * f, 0, 255), (byte)Math.Clamp(avg.B * f, 0, 255));
		Rgba Towards(Rgba to, double t) => new((byte)(avg.R + (to.R - avg.R) * t), (byte)(avg.G + (to.G - avg.G) * t), (byte)(avg.B + (to.B - avg.B) * t));
		return style == TerrainStyle.Animated
			? new TerrainDef
			{
				Style = TerrainStyle.Animated, Texture = texture, Color = avg, Deep = avg,
				Shallow = Towards(new Rgba(255, 255, 255), 0.25), Shore = Shade(0.55), Glint = Towards(new Rgba(255, 255, 255), 0.7),
			}
			: new TerrainDef { Style = TerrainStyle.Texture, Texture = texture, Color = avg, Rim = Shade(0.72) };
	}

	/// <summary>Takes over another terrain's look: everything but name, collision, drawing order and surface.</summary>
	public void CopyLook(TerrainDef from)
	{
		Style = from.Style;
		Texture = from.Texture;
		Color = from.Color;
		Rim = from.Rim;
		Deep = from.Deep;
		Shallow = from.Shallow;
		Shore = from.Shore;
		Glint = from.Glint;
		Edge = from.Edge;
		Waves = from.Waves;
	}
	/// <summary>
	/// Texture frames as set files kept them for a while; the project moves them to the texture's own animation
	/// sidecar (<see cref="AnimationFile"/>) when it opens. Never written.
	/// </summary>
	public SpriteSheet? LegacyFrames { get; set; }

	public TerrainDef Clone()
	{
		var c = (TerrainDef)MemberwiseClone();
		c.LegacyFrames = LegacyFrames?.Clone();
		return c;
	}
}

/// <summary>
/// A palette of terrains that blend into each other. Terrain layers paint with one set. Each set lives in its own
/// file (<see cref="TerrainSetFile"/>).
/// </summary>
/// <summary>How a terrain set's maps are painted and drawn.</summary>
public enum TerrainSetKind
{
	/// <summary>Terrains on cell corners, blending into each other: transitions drawn automatically or by 16 tiles per pair.</summary>
	Corners,
	/// <summary>A terrain per cell, its tile picked by the 4 sides that join the same terrain: 16 tiles (paths, fences, pipes).</summary>
	Edges,
	/// <summary>A terrain per cell, its tile picked by all 8 neighbours: 47 tiles that make any shape (the "blob").</summary>
	Blob,
}

public sealed class TerrainSet
{
	public const int DefaultTileSize = 16;

	public string Id { get; set; } = "terrain";
	public string Name { get; set; } = "Terrain";
	public TerrainSetKind Kind { get; set; } = TerrainSetKind.Corners;
	/// <summary>Painted per cell (edge and blob sets) rather than per corner.</summary>
	public bool IsCellBased => Kind != TerrainSetKind.Corners;
	/// <summary>Terrain n is stored in layers as n + 1 (0 means "nothing painted").</summary>
	public List<TerrainDef> Terrains { get; } = new();
	/// <summary>Its file, project-relative; null until it has been saved as one.</summary>
	public string? Path { get; set; }
	/// <summary>Size in pixels of the static tiles, as they are cut from their images (scaled to the map's cell size).</summary>
	public int TileSize { get; set; } = DefaultTileSize;
	/// <summary>
	/// Static tiles by corner pattern (several are variants, picked per cell). Patterns without any are drawn
	/// automatically from the terrains' look. A pattern of real terrains replaces the whole cell where the corners
	/// match exactly; a piece (with "any" corners) replaces one terrain's part of the cell.
	/// </summary>
	public Dictionary<TerrainCorners, List<TileRef>> Tiles { get; } = new();

	public IReadOnlyList<TileRef> TilesFor(TerrainCorners corners) => Tiles.TryGetValue(corners, out var t) ? t : [];

	/// <summary>Edge and blob sets: each terrain's tiles by which neighbours join it (several are variants).</summary>
	public Dictionary<CellPattern, List<TileRef>> CellTiles { get; } = new();

	/// <summary>A cell's tiles for its terrain and neighbours (any mask: it's reduced to the set's kind).</summary>
	public IReadOnlyList<TileRef> CellTilesFor(byte terrain, int mask) =>
		CellTiles.TryGetValue(new CellPattern(terrain, (byte)CellPattern.Normalize(Kind, mask)), out var t) ? t : [];

	/// <summary>
	/// What a cell draws: its own pattern's tiles, else (blob) the tiles of the same sides without the corners, else the
	/// terrain's middle tile. Empty: the terrain's look fills the cell.
	/// </summary>
	public IReadOnlyList<TileRef> CellTilesOrFallback(byte terrain, int mask)
	{
		if (CellTilesFor(terrain, mask) is { Count: > 0 } exact)
			return exact;
		if (Kind == TerrainSetKind.Blob && CellTilesFor(terrain, mask & CellPattern.Sides) is { Count: > 0 } sides)
			return sides;
		return CellTilesFor(terrain, CellPattern.All);
	}

	/// <summary>Every image its static tiles come from.</summary>
	public IEnumerable<string> TileImages => Tiles.Values.Concat(CellTiles.Values).SelectMany(l => l).Select(t => t.Image).Distinct();

	/// <summary>Takes over everything but the id and file from another set (undo, reverting unsaved changes).</summary>
	public void CopyFrom(TerrainSet other)
	{
		Name = other.Name;
		Kind = other.Kind;
		TileSize = other.TileSize;
		Terrains.Clear();
		Terrains.AddRange(other.Terrains.Select(t => t.Clone()));
		Tiles.Clear();
		foreach (var (k, v) in other.Tiles)
			Tiles[k] = v.ToList();
		CellTiles.Clear();
		foreach (var (k, v) in other.CellTiles)
			CellTiles[k] = v.ToList();
	}

	/// <summary>A copy with the same id and no file.</summary>
	public TerrainSet Clone()
	{
		var c = new TerrainSet { Id = Id };
		c.CopyFrom(this);
		return c;
	}
}

/// <summary>A stamp kept for later (a house front, a tree, a bridge): its tiles, by tileset id.</summary>
public sealed class SavedStamp
{
	public string Name { get; set; } = "Stamp";
	public int Width { get; set; } = 1;
	public int Height { get; set; } = 1;
	/// <summary>Tileset ids the cells refer to by position (as in tile layers).</summary>
	public List<string> Tilesets { get; set; } = new();
	public uint[] Cells { get; set; } = [];
}

/// <summary>What a tile is for your game: its class, how often it's picked as a random variation, its properties.</summary>
public sealed class TileInfo
{
	public string Class { get; set; } = "";
	/// <summary>Relative chance of being picked among random variations (1: as likely as any other).</summary>
	public float Probability { get; set; } = 1;
	public PropertyBag Properties { get; set; } = new();

	public bool IsDefault => Class.Length == 0 && Math.Abs(Probability - 1) < 1e-6 && Properties.Count == 0;
	public TileInfo Clone() => new() { Class = Class, Probability = Probability, Properties = Properties.Clone() };

	internal void Write(System.Text.Json.Utf8JsonWriter w, int tile)
	{
		w.WriteStartObject();
		w.WriteNumber("tile", tile);
		if (Class.Length > 0)
			w.WriteString("class", Class);
		if (Math.Abs(Probability - 1) > 1e-6)
			w.WriteNumber("probability", MathF.Round(Probability, 4));
		if (Properties.Count > 0)
			Properties.WriteTyped(w, "properties");
		w.WriteEndObject();
	}

	internal static (int tile, TileInfo info) Read(System.Text.Json.JsonElement e) => (Json.Int(e, "tile", 0), new TileInfo
	{
		Class = Json.Str(e, "class") ?? "",
		Probability = Math.Max(0, Json.Float(e, "probability", 1)),
		Properties = PropertyBag.ReadTyped(e, "properties"),
	});

	internal static void WriteAll(System.Text.Json.Utf8JsonWriter w, Dictionary<int, TileInfo> infos)
	{
		if (!infos.Any(i => !i.Value.IsDefault))
			return;
		w.WriteStartArray("tileInfo");
		foreach (var (tile, info) in infos.Where(i => !i.Value.IsDefault).OrderBy(i => i.Key))
			info.Write(w, tile);
		w.WriteEndArray();
	}

	/// <summary>
	/// The export form: [{"tile", "class", "probability", "properties": {name: value}}], with the class's default
	/// properties filled in.
	/// </summary>
	internal static void WriteExport(System.Text.Json.Utf8JsonWriter w, Dictionary<int, TileInfo> infos, Project project)
	{
		if (!infos.Any(i => !i.Value.IsDefault))
			return;
		w.WriteStartArray("tileInfo");
		foreach (var (tile, info) in infos.Where(i => !i.Value.IsDefault).OrderBy(i => i.Key))
		{
			w.WriteStartObject();
			w.WriteNumber("tile", tile);
			if (info.Class.Length > 0)
				w.WriteString("class", info.Class);
			w.WriteNumber("probability", MathF.Round(info.Probability, 4));
			project.Effective(info.Properties, info.Class).WriteValues(w, "properties");
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	internal static void ReadAll(System.Text.Json.JsonElement e, Dictionary<int, TileInfo> into)
	{
		foreach (var t in Json.Array(e, "tileInfo"))
		{
			var (tile, info) = Read(t);
			into[tile] = info;
		}
	}
}

/// <summary>A sprite sheet cut into equal tiles, for tile layers.</summary>
public sealed class Tileset
{
	public string Id { get; set; } = "tiles";
	public string Name { get; set; } = "Tiles";
	/// <summary>Project-relative image path.</summary>
	public string Image { get; set; } = "";
	public int TileWidth { get; set; } = 16;
	public int TileHeight { get; set; } = 16;
	public int Margin { get; set; }
	public int Spacing { get; set; }
	/// <summary>Animated tiles, by base tile id. Maps reference the base tile; the frame shown depends on the time.</summary>
	public Dictionary<int, TileAnimation> Animations { get; } = new();
	/// <summary>What blocks movement, by tile id (missing: walkable). Animated tiles use their base tile's.</summary>
	public Dictionary<int, Collision> Collisions { get; } = new();
	/// <summary>Class, probability and properties by tile id (missing: none, 1, none). An image library's are its own.</summary>
	public Dictionary<int, TileInfo> TileInfos { get; private init; } = new();

	public TileInfo? InfoOf(int tileId) => TileInfos.GetValueOrDefault(tileId);
	public float ProbabilityOf(int tileId) => TileInfos.TryGetValue(tileId, out var i) ? i.Probability : 1;

	public Collision CollisionOf(int tileId) => Collisions.TryGetValue(tileId, out var c) ? c : Collision.None;

	/// <summary>Id prefix of image libraries used as tilesets in tile layers ("images:props").</summary>
	public const string LibraryPrefix = "images:";

	/// <summary>
	/// An image library used as a tileset (like Tiled's image collections): each image is a tile, still or animated
	/// (its sidecar's frames). Null for a grid tileset cut from <see cref="Image"/>.
	/// </summary>
	public SpriteLibrary? Library { get; private init; }
	public bool IsCollection => Library != null;

	/// <summary>The tileset view of an image library (see <see cref="Project.Tileset"/>).</summary>
	public static Tileset ForLibrary(SpriteLibrary library) => new() { Id = LibraryPrefix + library.Id, Name = library.Name, Library = library, TileInfos = library.TileInfos };

	/// <summary>
	/// Where a tile's pixels are at a time: its image and rectangle. An animated grid tile shows its current frame
	/// tile, an image library tile its whole image or its current frame. Null when the image isn't loaded (yet).
	/// <paramref name="animated"/> is told about the animation drawn, if any.
	/// </summary>
	public TileSource? Source(int tileId, Rendering.IMapAssets assets, long time = 0, Action<object, int>? animated = null)
	{
		if (Library is { } lib)
		{
			if (lib.TileImage(tileId) is not { } path || assets.Image(path) is not { } image)
				return null;
			if (assets.Animation(path) is { FrameCount: > 0 } sheet)
			{
				if (sheet.FrameCount > 1)
					animated?.Invoke(sheet, sheet.FrameAt(time));
				var (fx, fy, fw, fh) = sheet.FrameAreaAt(time, image.Width, image.Height);
				return new TileSource(path, fx, fy, fw, fh);
			}
			return new TileSource(path, 0, 0, image.Width, image.Height);
		}
		if (Animations.TryGetValue(tileId, out var anim) && anim.Frames.Count > 0)
		{
			int frame = anim.FrameAt(time);
			animated?.Invoke(anim, frame);
			tileId = anim.Frames[frame].TileId;
		}
		if (assets.Image(Image) is not { } img)
			return null;
		var (x, y) = TilePosition(tileId, img.Width);
		return y + TileHeight > img.Height ? null : new TileSource(Image, x, y, TileWidth, TileHeight);
	}

	/// <summary>Top-left pixel of a grid tile.</summary>
	public (int x, int y) TilePosition(int tileId, int imageWidth)
	{
		int cols = Columns(imageWidth);
		return (Margin + tileId % cols * (TileWidth + Spacing), Margin + tileId / cols * (TileHeight + Spacing));
	}

	/// <summary>The tile to draw for a tile id at a time (the tile itself unless it is animated).</summary>
	public int TileAt(int tileId, long timeMs) => Animations.TryGetValue(tileId, out var a) && a.Frames.Count > 0 ? a.TileAt(timeMs) : tileId;

	public int Columns(int imageWidth) => Math.Max(1, (imageWidth - 2 * Margin + Spacing) / (TileWidth + Spacing));
	public int Rows(int imageHeight) => Math.Max(1, (imageHeight - 2 * Margin + Spacing) / (TileHeight + Spacing));
}

/// <summary>
/// A kind of object for your game ("Enemy", "Door"): objects of the class get its properties, with their defaults,
/// and show in its colour.
/// </summary>
public sealed class ObjectClass
{
	public string Name { get; set; } = "Class";
	public Rgba Color { get; set; } = new(160, 120, 240);
	/// <summary>The properties every object of the class has, with their default values.</summary>
	public PropertyBag Properties { get; set; } = new();
}

/// <summary>
/// An object saved for placing again (a chest, a door with its target, an enemy with its stats). Its position means
/// nothing; everything else is what instances start with and follow.
/// </summary>
public sealed class ObjectTemplate
{
	public string Id { get; set; } = "template";
	public string Name { get; set; } = "Template";
	public MapObject Object { get; set; } = new();
}

/// <summary>A list of named choices ("Direction": North, East...), the type of enum properties.</summary>
public sealed class CustomEnum
{
	public string Name { get; set; } = "Enum";
	public List<string> Values { get; set; } = new();
	/// <summary>Several values can be picked at once (flags), stored comma-separated and exported as an array.</summary>
	public bool Multiple { get; set; }
}

/// <summary>Where a tile's pixels are: an image and a rectangle in it.</summary>
public readonly record struct TileSource(string Image, int X, int Y, int Width, int Height);

/// <summary>
/// An image library: a folder of images, each still or animated (its sidecar). Object layers place them as
/// sprites, tile layers paint them as tiles (the library is then a tileset, <see cref="Tileset.ForLibrary"/>).
/// </summary>
public sealed class SpriteLibrary
{
	public string Id { get; set; } = "sprites";
	public string Name { get; set; } = "Sprites";
	public string Folder { get; set; } = "sprites";
	/// <summary>
	/// Tile ids of the images used as tiles: file names (in the folder) by id. Ids never move, so maps keep their
	/// tiles when images are added; a removed image leaves an empty slot.
	/// </summary>
	public List<string> Tiles { get; } = new();
	/// <summary>Class, probability and properties of its tiles, by tile id.</summary>
	public Dictionary<int, TileInfo> TileInfos { get; } = new();

	/// <summary>The image of a tile id (project-relative), or null.</summary>
	public string? TileImage(int id) => id >= 0 && id < Tiles.Count && Tiles[id].Length > 0 ? Combine(Tiles[id]) : null;

	/// <summary>An image's tile id; with <paramref name="add"/>, a new id for an image not used as a tile yet (else -1).</summary>
	public int TileId(string imagePath, bool add)
	{
		var folder = Folder.Trim('/');
		var name = folder.Length > 0 && imagePath.StartsWith(folder + "/") ? imagePath[(folder.Length + 1)..] : imagePath;
		int i = Tiles.IndexOf(name);
		if (i < 0 && add)
		{
			Tiles.Add(name);
			i = Tiles.Count - 1;
		}
		return i;
	}

	string Combine(string name) => Folder.Trim('/') is { Length: > 0 } f ? $"{f}/{name}" : name;
}

/// <summary>Ids of the built-in exporters (plugins add their own, see <see cref="Plugins.IExporter"/>).</summary>
public static class ExportKind
{
	public const string Image = "image";
	public const string Thumbnail = "thumbnail";
	public const string Json = "json";
	public const string Tiled = "tiled";
	public const string Collision = "collision";
}

public sealed class ExportStep
{
	/// <summary>Exporter id (<see cref="ExportKind"/> for the built-ins, or a plugin's).</summary>
	public string Kind { get; set; } = ExportKind.Image;
	/// <summary>Project-relative output path. Placeholders: {map} (map id), {name} (map name).</summary>
	public string Path { get; set; } = "export/{map}.png";
	/// <summary>Image: also draw sprite objects.</summary>
	public bool IncludeObjects { get; set; }
	/// <summary>Thumbnail: longest side in pixels.</summary>
	public int Size { get; set; } = 256;

	/// <summary>Options of plugin exporters, as text.</summary>
	public Dictionary<string, string> Options { get; set; } = new();

	public ExportStep Clone()
	{
		var c = (ExportStep)MemberwiseClone();
		c.Options = new Dictionary<string, string>(Options);
		return c;
	}
}

/// <summary>A named set of export steps, e.g. "Game build" or "Tiled".</summary>
public sealed class ExportProfile
{
	public string Id { get; set; } = "default";
	public string Name { get; set; } = "Default";
	public List<ExportStep> Steps { get; } = new();
}

/// <summary>
/// Shared resources for all maps in a folder (tilesharp.project at the folder root):
/// terrain sets, tilesets, sprite libraries and export profiles.
/// </summary>
public sealed class Project
{
	public const string FileName = "tilesharp.project";
	public const string Format = "tilesharp-project";

	public string Name { get; set; } = "Project";
	/// <summary>Folder (project-relative) where map documents live.</summary>
	public string MapsFolder { get; set; } = "maps";
	public List<TerrainSet> TerrainSets { get; } = new();
	/// <summary>Looks built from your own drawn layers, for terrains; each in its own file (<see cref="SurfaceFile"/>).</summary>
	public List<Surface> Surfaces { get; } = new();
	public List<Tileset> Tilesets { get; } = new();
	public List<SpriteLibrary> SpriteLibraries { get; } = new();
	/// <summary>Sprite images that are animated sheets.</summary>
	public List<SpriteSheet> SpriteSheets { get; } = new();
	public List<ExportProfile> ExportProfiles { get; } = new();
	public string? DefaultExportProfile { get; set; }
	/// <summary>
	/// Project-wide data of plugins, as raw JSON by plugin id (e.g. a library of structures).
	/// Saved in tilesharp.project and kept as-is when the plugin isn't installed.
	/// </summary>
	public Dictionary<string, string> PluginData { get; } = new();
	/// <summary>Stamps kept for later, shown in the tiles palette.</summary>
	public List<SavedStamp> Stamps { get; } = new();

	/// <summary>Classes of objects (types for your game) with their properties' defaults.</summary>
	public List<ObjectClass> ObjectClasses { get; } = new();
	public ObjectClass? ObjectClass(string? name) => string.IsNullOrEmpty(name) ? null : ObjectClasses.FirstOrDefault(c => c.Name == name);
	/// <summary>Objects saved for placing again: instances follow their template when it changes.</summary>
	public List<ObjectTemplate> Templates { get; } = new();
	public ObjectTemplate? Template(string? id) => id == null ? null : Templates.FirstOrDefault(t => t.Id == id);

	/// <summary>Automapping rules, run on a map in order (Map › Automap).</summary>
	public List<Editing.AutoRule> AutoRules { get; } = new();

	/// <summary>Enums for enum properties.</summary>
	public List<CustomEnum> Enums { get; } = new();
	public CustomEnum? Enum(string? name) => string.IsNullOrEmpty(name) ? null : Enums.FirstOrDefault(e => e.Name == name);

	/// <summary>A class's members with their defaults (for class properties), or null.</summary>
	public PropertyBag? ClassMembers(string name) => ObjectClass(name)?.Properties;

	/// <summary>Properties as a game sees them: the class's defaults (members of class properties too) under the ones set here.</summary>
	public PropertyBag Effective(PropertyBag own, string? className) =>
		own.WithDefaults(ObjectClass(className)?.Properties, ClassMembers);

	/// <summary>What blocks movement for each sprite image (missing: walkable), relative to one frame.</summary>
	public Dictionary<string, Collision> SpriteCollisions { get; } = new();

	public Collision SpriteCollision(string? path) => path != null && SpriteCollisions.TryGetValue(path, out var c) ? c : Collision.None;

	public TerrainSet? TerrainSet(string? id) => TerrainSets.FirstOrDefault(t => t.Id == id);
	public Surface? Surface(string? id) => id == null ? null : Surfaces.FirstOrDefault(m => m.Id == id);

	/// <summary>Connects terrains to their surfaces (call after surfaces or terrain sets were added, removed or loaded).</summary>
	public void ApplySurfaces()
	{
		foreach (var def in TerrainSets.SelectMany(s => s.Terrains))
			def.SurfaceLook = Surface(def.Surface);
	}

	/// <summary>The terrains using a surface: set and terrain.</summary>
	public IEnumerable<(TerrainSet set, TerrainDef terrain)> UsesOf(Surface surface) =>
		TerrainSets.SelectMany(s => s.Terrains.Where(t => t.Surface == surface.Id).Select(t => (s, t)));

	/// <summary>A tileset by id: a grid tileset, or an image library used as one ("images:" + its id).</summary>
	public Tileset? Tileset(string? id)
	{
		if (id == null)
			return null;
		if (!id.StartsWith(Model.Tileset.LibraryPrefix, StringComparison.Ordinal))
			return Tilesets.FirstOrDefault(t => t.Id == id);
		var libId = id[Model.Tileset.LibraryPrefix.Length..];
		if (SpriteLibraries.FirstOrDefault(l => l.Id == libId) is not { } lib)
			return null;
		lock (_libraryTilesets)
		{
			if (!_libraryTilesets.TryGetValue(lib, out var ts))
				_libraryTilesets[lib] = ts = Model.Tileset.ForLibrary(lib);
			ts.Name = lib.Name;
			return ts;
		}
	}

	readonly Dictionary<SpriteLibrary, Tileset> _libraryTilesets = new();

	/// <summary>What blocks on a tile: a grid tile's collision, or a library image's (shared with its sprites).</summary>
	public Collision TileCollision(Tileset tileset, int tileId) =>
		tileset.Library is { } lib ? SpriteCollision(lib.TileImage(tileId)) : tileset.CollisionOf(tileId);
	public ExportProfile? ExportProfile(string? id) => ExportProfiles.FirstOrDefault(p => p.Id == id);
	public SpriteSheet? SpriteSheet(string? path) => path == null ? null : SpriteSheets.FirstOrDefault(s => s.Path == path);

	/// <summary>Size of a sprite as placed on a map: one frame for sheets, else the whole image.</summary>
	public (int w, int h) SpriteSize(string path, Func<string, (int w, int h)> imageSize) =>
		SpriteSheet(path) is { } sheet ? (sheet.FrameWidth, sheet.FrameHeight) : imageSize(path);

	/// <summary>A unique id from a display name ("Dirt path" -> "dirt_path", "dirt_path_2"...).</summary>
	public static string MakeId(string name, IEnumerable<string> taken)
	{
		var baseId = new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
		if (baseId.Length == 0)
			baseId = "item";
		var set = taken.ToHashSet();
		var id = baseId;
		for (int i = 2; set.Contains(id); i++)
			id = $"{baseId}_{i}";
		return id;
	}

	public static Project CreateDefault(string name)
	{
		var p = new Project { Name = name };
		var set = new TerrainSet { Id = "basic", Name = "Basic" };
		set.Terrains.Add(new TerrainDef { Name = "Grass", Color = new Rgba(76, 128, 64) });
		set.Terrains.Add(new TerrainDef { Name = "Dirt", Color = new Rgba(138, 108, 70), Rim = new Rgba(104, 84, 56) });
		set.Terrains.Add(new TerrainDef { Name = "Stone", Color = new Rgba(140, 140, 150), Rim = new Rgba(96, 96, 104) });
		set.Terrains.Add(new TerrainDef { Name = "Water", Style = TerrainStyle.Animated, Color = new Rgba(70, 130, 170) });
		p.TerrainSets.Add(set);
		var profile = new ExportProfile { Id = "default", Name = "PNG + JSON" };
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Image, Path = "export/{map}.png" });
		profile.Steps.Add(new ExportStep { Kind = ExportKind.Json, Path = "export/{map}.json" });
		p.ExportProfiles.Add(profile);
		p.DefaultExportProfile = "default";
		return p;
	}
}

/// <summary>Reads and writes tilesharp.project files.</summary>
public static class ProjectFile
{
	public static byte[] Write(Project p)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Project.Format);
			w.WriteNumber("version", 1);
			w.WriteString("name", p.Name);
			w.WriteString("mapsFolder", p.MapsFolder);
			if (p.DefaultExportProfile != null)
				w.WriteString("defaultExportProfile", p.DefaultExportProfile);

			// terrain sets have their own files; only sets that don't have one yet are kept in here
			if (p.TerrainSets.Any(s => s.Path == null))
			{
				w.WriteStartArray("terrainSets");
				foreach (var set in p.TerrainSets.Where(s => s.Path == null))
				{
					w.WriteStartObject();
					TerrainSetFile.WriteBody(w, set);
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}

			w.WriteStartArray("tilesets");
			foreach (var t in p.Tilesets)
			{
				w.WriteStartObject();
				w.WriteString("id", t.Id);
				w.WriteString("name", t.Name);
				w.WriteString("image", t.Image);
				w.WriteNumber("tileWidth", t.TileWidth);
				w.WriteNumber("tileHeight", t.TileHeight);
				w.WriteNumber("margin", t.Margin);
				w.WriteNumber("spacing", t.Spacing);
				if (t.Animations.Count > 0)
				{
					w.WriteStartArray("animations");
					foreach (var (tile, anim) in t.Animations.OrderBy(kv => kv.Key))
					{
						w.WriteStartObject();
						w.WriteNumber("tile", tile);
						w.WriteStartArray("frames");
						foreach (var f in anim.Frames)
						{
							w.WriteStartArray();
							w.WriteNumberValue(f.TileId);
							w.WriteNumberValue(f.Duration);
							w.WriteEndArray();
						}
						w.WriteEndArray();
						w.WriteEndObject();
					}
					w.WriteEndArray();
				}
				TileInfo.WriteAll(w, t.TileInfos);
				if (t.Collisions.Any(c => c.Value.Kind != CollisionKind.None))
				{
					w.WriteStartObject("collisions");
					foreach (var (tile, c) in t.Collisions.Where(c => c.Value.Kind != CollisionKind.None).OrderBy(kv => kv.Key))
					{
						w.WritePropertyName(tile.ToString(System.Globalization.CultureInfo.InvariantCulture));
						c.Write(w);
					}
					w.WriteEndObject();
				}
				w.WriteEndObject();
			}
			w.WriteEndArray();

			w.WriteStartArray("spriteLibraries");
			foreach (var s in p.SpriteLibraries)
			{
				w.WriteStartObject();
				w.WriteString("id", s.Id);
				w.WriteString("name", s.Name);
				w.WriteString("folder", s.Folder);
				if (s.Tiles.Count > 0)
				{
					w.WriteStartArray("tiles");
					foreach (var t in s.Tiles)
						w.WriteStringValue(t);
					w.WriteEndArray();
				}
				TileInfo.WriteAll(w, s.TileInfos);
				w.WriteEndObject();
			}
			w.WriteEndArray();

			// animations have sidecar files; only ones that don't have one yet are kept in here
			w.WriteStartArray("spriteSheets");
			foreach (var sheet in p.SpriteSheets.Where(s => !s.InOwnFile))
			{
				w.WriteStartObject();
				w.WriteString("path", sheet.Path);
				w.WriteNumber("frameWidth", sheet.FrameWidth);
				w.WriteNumber("frameHeight", sheet.FrameHeight);
				w.WriteStartArray("durations");
				foreach (var d in sheet.Durations)
					w.WriteNumberValue(d);
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();

			if (p.SpriteCollisions.Any(c => c.Value.Kind != CollisionKind.None))
			{
				w.WriteStartObject("spriteCollisions");
				foreach (var (path, c) in p.SpriteCollisions.Where(c => c.Value.Kind != CollisionKind.None).OrderBy(kv => kv.Key, StringComparer.Ordinal))
				{
					w.WritePropertyName(path);
					c.Write(w);
				}
				w.WriteEndObject();
			}

			if (p.Stamps.Count > 0)
			{
				w.WriteStartArray("stamps");
				foreach (var st in p.Stamps)
				{
					w.WriteStartObject();
					w.WriteString("name", st.Name);
					w.WriteNumber("width", st.Width);
					w.WriteNumber("height", st.Height);
					w.WriteStartArray("tilesets");
					foreach (var t in st.Tilesets)
						w.WriteStringValue(t);
					w.WriteEndArray();
					w.WriteStartArray("cells");
					foreach (var c in st.Cells)
						w.WriteNumberValue(c);
					w.WriteEndArray();
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}

			if (p.ObjectClasses.Count > 0)
			{
				w.WriteStartArray("objectClasses");
				foreach (var c in p.ObjectClasses)
				{
					w.WriteStartObject();
					w.WriteString("name", c.Name);
					w.WriteString("color", c.Color.ToHex());
					c.Properties.WriteTyped(w, "properties");
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}

			if (p.Templates.Count > 0)
			{
				w.WriteStartArray("templates");
				foreach (var t in p.Templates)
				{
					w.WriteStartObject();
					w.WriteString("id", t.Id);
					w.WriteString("name", t.Name);
					w.WritePropertyName("object");
					MapFile.WriteObject(w, t.Object);
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}

			if (p.AutoRules.Count > 0)
			{
				w.WriteStartArray("autoRules");
				foreach (var rule in p.AutoRules)
					rule.Write(w);
				w.WriteEndArray();
			}

			if (p.Enums.Count > 0)
			{
				w.WriteStartArray("enums");
				foreach (var e in p.Enums)
				{
					w.WriteStartObject();
					w.WriteString("name", e.Name);
					if (e.Multiple)
						w.WriteBoolean("multiple", true);
					w.WriteStartArray("values");
					foreach (var v in e.Values)
						w.WriteStringValue(v);
					w.WriteEndArray();
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}

			if (p.PluginData.Count > 0)
			{
				w.WriteStartObject("pluginData");
				foreach (var (id, json) in p.PluginData.OrderBy(kv => kv.Key))
				{
					w.WritePropertyName(id);
					w.WriteRawValue(json);
				}
				w.WriteEndObject();
			}

			w.WriteStartArray("exportProfiles");
			foreach (var e in p.ExportProfiles)
			{
				w.WriteStartObject();
				w.WriteString("id", e.Id);
				w.WriteString("name", e.Name);
				w.WriteStartArray("steps");
				foreach (var s in e.Steps)
				{
					w.WriteStartObject();
					w.WriteString("kind", s.Kind);
					w.WriteString("path", s.Path);
					if (s.Kind == ExportKind.Image)
						w.WriteBoolean("includeObjects", s.IncludeObjects);
					if (s.Kind == ExportKind.Thumbnail)
						w.WriteNumber("size", s.Size);
					if (s.Options.Count > 0)
					{
						w.WriteStartObject("options");
						foreach (var (k, v) in s.Options)
							w.WriteString(k, v);
						w.WriteEndObject();
					}
					w.WriteEndObject();
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	/// <summary>
	/// The project file and one file per terrain set, for writing a whole project (templates). Sets that have no
	/// file yet get one in <see cref="TerrainSetFile.Folder"/>.
	/// </summary>
	public static List<ExportFile> Files(Project p)
	{
		var taken = p.TerrainSets.Select(s => s.Path).OfType<string>().ToList();
		foreach (var set in p.TerrainSets.Where(s => s.Path == null))
			taken.Add(set.Path = TerrainSetFile.DefaultPath(set, taken));
		foreach (var sheet in p.SpriteSheets)
			sheet.InOwnFile = true;
		var surfacePaths = new List<string>();
		foreach (var m in p.Surfaces)
			surfacePaths.Add(m.Path ??= SurfaceFile.DefaultPath(m, surfacePaths));
		return
		[
			new ExportFile(Project.FileName, Write(p)),
			..p.TerrainSets.Select(s => new ExportFile(s.Path!, TerrainSetFile.Write(s))),
			..p.Surfaces.Select(m => new ExportFile(m.Path!, SurfaceFile.Write(m))),
			..p.SpriteSheets.Select(s => new ExportFile(AnimationFile.PathFor(s.Path), AnimationFile.Write(s))),
		];
	}

	public static Project Read(byte[] json)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Project.Format)
			throw new InvalidDataException($"Not a TileSharp project (format '{f}')");
		var p = new Project
		{
			Name = Json.Str(r, "name") ?? "Project",
			MapsFolder = Json.Str(r, "mapsFolder") ?? "maps",
			DefaultExportProfile = Json.Str(r, "defaultExportProfile"),
		};
		// sets from before they had their own files (the project's session moves them out)
		foreach (var s in Json.Array(r, "terrainSets"))
			p.TerrainSets.Add(TerrainSetFile.ReadBody(s));
		foreach (var t in Json.Array(r, "tilesets"))
		{
			var ts = new Tileset
			{
				Id = Json.Str(t, "id") ?? "tiles",
				Name = Json.Str(t, "name") ?? "Tiles",
				Image = Json.Str(t, "image") ?? "",
				TileWidth = Json.Int(t, "tileWidth", 16),
				TileHeight = Json.Int(t, "tileHeight", 16),
				Margin = Json.Int(t, "margin", 0),
				Spacing = Json.Int(t, "spacing", 0),
			};
			foreach (var a in Json.Array(t, "animations"))
			{
				var anim = new TileAnimation();
				foreach (var fr in Json.Array(a, "frames"))
					anim.Frames.Add(new AnimationFrame(fr[0].GetInt32(), fr[1].GetInt32()));
				ts.Animations[Json.Int(a, "tile", 0)] = anim;
			}
			TileInfo.ReadAll(t, ts.TileInfos);
			if (t.TryGetProperty("collisions", out var cols) && cols.ValueKind == JsonValueKind.Object)
				foreach (var c in cols.EnumerateObject())
					if (int.TryParse(c.Name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int tile))
						ts.Collisions[tile] = Collision.Read(c.Value);
			p.Tilesets.Add(ts);
		}
		if (r.TryGetProperty("spriteCollisions", out var sprites) && sprites.ValueKind == JsonValueKind.Object)
			foreach (var c in sprites.EnumerateObject())
				p.SpriteCollisions[c.Name] = Collision.Read(c.Value);
		foreach (var st in Json.Array(r, "stamps"))
			p.Stamps.Add(new SavedStamp
			{
				Name = Json.Str(st, "name") ?? "Stamp",
				Width = Math.Max(1, Json.Int(st, "width", 1)),
				Height = Math.Max(1, Json.Int(st, "height", 1)),
				Tilesets = Json.Array(st, "tilesets").Select(t => t.GetString() ?? "").ToList(),
				Cells = Json.Array(st, "cells").Select(c => c.GetUInt32()).ToArray(),
			});
		foreach (var c in Json.Array(r, "objectClasses"))
			p.ObjectClasses.Add(new ObjectClass
			{
				Name = Json.Str(c, "name") ?? "Class",
				Color = Json.Color(c, "color") ?? new Rgba(160, 120, 240),
				Properties = PropertyBag.ReadTyped(c, "properties"),
			});
		foreach (var t in Json.Array(r, "templates"))
			if (t.TryGetProperty("object", out var o) && o.ValueKind == JsonValueKind.Object)
				p.Templates.Add(new ObjectTemplate
				{
					Id = Json.Str(t, "id") ?? "template",
					Name = Json.Str(t, "name") ?? "Template",
					Object = MapFile.ReadObject(o),
				});
		foreach (var rule in Json.Array(r, "autoRules"))
			p.AutoRules.Add(Editing.AutoRule.Read(rule));
		foreach (var e in Json.Array(r, "enums"))
			p.Enums.Add(new CustomEnum
			{
				Name = Json.Str(e, "name") ?? "Enum",
				Multiple = Json.Bool(e, "multiple", false),
				Values = Json.Array(e, "values").Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList(),
			});
		if (r.TryGetProperty("pluginData", out var pluginData) && pluginData.ValueKind == JsonValueKind.Object)
			foreach (var entry in pluginData.EnumerateObject())
				p.PluginData[entry.Name] = entry.Value.GetRawText();
		foreach (var s in Json.Array(r, "spriteSheets"))
			p.SpriteSheets.Add(new SpriteSheet
			{
				Path = Json.Str(s, "path") ?? "",
				FrameWidth = Json.Int(s, "frameWidth", 16),
				FrameHeight = Json.Int(s, "frameHeight", 16),
				Durations = Json.Array(s, "durations").Select(d => d.GetInt32()).ToList(),
			});
		foreach (var s in Json.Array(r, "spriteLibraries"))
		{
			var lib = new SpriteLibrary
			{
				Id = Json.Str(s, "id") ?? "sprites",
				Name = Json.Str(s, "name") ?? "Sprites",
				Folder = Json.Str(s, "folder") ?? "sprites",
			};
			lib.Tiles.AddRange(Json.Array(s, "tiles").Select(t => t.GetString() ?? ""));
			TileInfo.ReadAll(s, lib.TileInfos);
			p.SpriteLibraries.Add(lib);
		}
		foreach (var e in Json.Array(r, "exportProfiles"))
		{
			var profile = new ExportProfile { Id = Json.Str(e, "id") ?? "default", Name = Json.Str(e, "name") ?? "Export" };
			foreach (var s in Json.Array(e, "steps"))
				profile.Steps.Add(new ExportStep
				{
					Kind = (Json.Str(s, "kind") ?? ExportKind.Image).ToLowerInvariant() is var k && k.Length > 0 ? k : ExportKind.Image,
					Options = s.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Object
						? opts.EnumerateObject().ToDictionary(o => o.Name, o => o.Value.GetString() ?? "")
						: new Dictionary<string, string>(),
					Path = Json.Str(s, "path") ?? "export/{map}.png",
					IncludeObjects = s.TryGetProperty("includeObjects", out var io) && io.GetBoolean(),
					Size = Json.Int(s, "size", 256),
				});
			p.ExportProfiles.Add(profile);
		}
		return p;
	}
}

/// <summary>Small JSON helpers shared by the file formats.</summary>
internal static class Json
{
	public static string? Str(JsonElement e, string name) =>
		e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

	public static int Int(JsonElement e, string name, int fallback) =>
		e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : fallback;

	public static float Float(JsonElement e, string name, float fallback) =>
		e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetSingle() : fallback;

	public static bool Bool(JsonElement e, string name, bool fallback) =>
		e.TryGetProperty(name, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : fallback;

	public static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
		e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray() : Enumerable.Empty<JsonElement>();

	public static Rgba? Color(JsonElement e, string name) => Str(e, name) is { } s ? Rgba.Parse(s) : null;

	public static void WriteTerrain(Utf8JsonWriter w, TerrainDef t)
	{
		w.WriteStartObject();
		{
			w.WriteString("name", t.Name);
			if (t.Solid)
				w.WriteBoolean("solid", true);
			if (t.Priority != 0)
				w.WriteNumber("priority", t.Priority);
			if (t.Surface != null)
				w.WriteString("surface", t.Surface);
		}
		w.WriteString("style", t.Style.ToString().ToLowerInvariant());
		w.WriteString("color", t.Color.ToHex());
		if (t.Texture != null)
			w.WriteString("texture", t.Texture);
		if (t.Rim is { } rim)
			w.WriteString("rim", rim.ToHex());
		if (!t.Waves)
			w.WriteBoolean("waves", false);

		if (t.Edge != TerrainEdge.Default)
		{
			var e = t.Edge;
			var d = TerrainEdge.Default;
			w.WriteStartObject("edge");
			if (e.Shape != d.Shape)
				w.WriteString("shape", e.Shape.ToString().ToLowerInvariant());
			void Num(string name, float v, float def)
			{
				if (Math.Abs(v - def) > 1e-4f)
					w.WriteNumber(name, MathF.Round(v, 3));
			}
			Num("roughness", e.Roughness, d.Roughness);
			Num("grain", e.Grain, d.Grain);
			Num("spread", e.Spread, d.Spread);
			Num("rimWidth", e.RimWidth, d.RimWidth);
			Num("shadowWidth", e.ShadowWidth, d.ShadowWidth);
			Num("shadowOpacity", e.ShadowOpacity, d.ShadowOpacity);
			Num("shoreWidth", e.ShoreWidth, d.ShoreWidth);
			Num("shallowWidth", e.ShallowWidth, d.ShallowWidth);
			Num("glints", e.Glints, d.Glints);
			w.WriteEndObject();
		}
		if (t.Style == TerrainStyle.Animated)
		{
			w.WriteString("deep", t.Deep.ToHex());
			w.WriteString("shallow", t.Shallow.ToHex());
			w.WriteString("shore", t.Shore.ToHex());
			w.WriteString("glint", t.Glint.ToHex());
		}
		w.WriteEndObject();
	}

	public static TerrainDef ReadTerrain(JsonElement t)
	{
		var def = new TerrainDef
		{
			Name = Str(t, "name") ?? "Terrain",
			// "liquid" is the animated style's old name
			Style = Str(t, "style") is "liquid" ? TerrainStyle.Animated : Enum.TryParse<TerrainStyle>(Str(t, "style"), true, out var s) ? s : TerrainStyle.Texture,
			Texture = Str(t, "texture"),
			Color = Color(t, "color") ?? new Rgba(128, 128, 128),
			Rim = Color(t, "rim"),
			Solid = Bool(t, "solid", false),
			Surface = Str(t, "surface"),
			Priority = Int(t, "priority", 0),
			// "animated": false is the old name of waves off
			Waves = Bool(t, "waves", Bool(t, "animated", true)),
		};
		if (t.TryGetProperty("frames", out var fr) && fr.ValueKind == JsonValueKind.Object)
			def.LegacyFrames = new SpriteSheet
			{
				Path = def.Texture ?? "",
				FrameWidth = Math.Max(1, Int(fr, "width", 16)),
				FrameHeight = Math.Max(1, Int(fr, "height", 16)),
				Durations = Array(fr, "durations").Select(d => Math.Max(1, d.GetInt32())).ToList(),
			};
		if (t.TryGetProperty("edge", out var e) && e.ValueKind == JsonValueKind.Object)
		{
			var d = TerrainEdge.Default;
			def.Edge = new TerrainEdge(
				Enum.TryParse<EdgeShape>(Str(e, "shape"), true, out var shape) ? shape : d.Shape,
				Float(e, "roughness", d.Roughness), Int(e, "grain", d.Grain), Float(e, "spread", d.Spread),
				Float(e, "rimWidth", d.RimWidth), Float(e, "shadowWidth", d.ShadowWidth), Float(e, "shadowOpacity", d.ShadowOpacity),
				Float(e, "shoreWidth", d.ShoreWidth), Float(e, "shallowWidth", d.ShallowWidth), Float(e, "glints", d.Glints));
		}
		if (Color(t, "deep") is { } deep)
			def.Deep = deep;
		if (Color(t, "shallow") is { } shallow)
			def.Shallow = shallow;
		if (Color(t, "shore") is { } shore)
			def.Shore = shore;
		if (Color(t, "glint") is { } glint)
			def.Glint = glint;
		return def;
	}
}
