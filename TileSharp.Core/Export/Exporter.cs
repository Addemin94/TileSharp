using System.Text.Json;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Export;

/// <summary>One output file of an export: a project-relative path and its contents.</summary>
public sealed record ExportFile(string Path, byte[] Data);

/// <summary>
/// Runs export profiles. Exports are pure: they return the files to write, and the caller
/// (desktop file system, browser folder handle, tests) writes them.
/// </summary>
public static class Exporter
{
	public const string JsonFormat = "tilesharp-export";

	public static IReadOnlyList<ExportFile> Run(ExportProfile profile, MapDocument map, Project project, IMapAssets assets)
	{
		var files = new List<ExportFile>();
		var renderer = new MapRenderer(map, project, assets);
		Image32? ground = null, withObjects = null;
		Image32 Render(bool objects) => objects
			? withObjects ??= renderer.RenderMap(new RenderOptions { IncludeObjects = true })
			: ground ??= renderer.RenderMap();

		foreach (var step in profile.Steps)
		{
			var exporter = Registry.Exporter(step.Kind)
				?? throw new InvalidOperationException($"No exporter '{step.Kind}' is installed (is a plugin missing?)");
			var ctx = new ExportContext
			{
				Map = map,
				Project = project,
				Assets = assets,
				Step = step,
				Path = ResolvePath(step.Path, map),
				Renderer = renderer,
				RenderCached = Render,
			};
			files.AddRange(exporter.Export(ctx));
		}
		return files;
	}

	/// <summary>Fills in {map} (map id) and {name} (map name) and normalises separators.</summary>
	public static string ResolvePath(string pattern, MapDocument map) =>
		pattern.Replace("{map}", map.Id).Replace("{name}", map.Name).Replace('\\', '/').TrimStart('/');

	public static Image32 Thumbnail(Image32 img, int size)
	{
		size = Math.Max(8, size);
		double scale = (double)size / Math.Max(img.Width, img.Height);
		if (scale >= 1)
			return img;
		return img.Downscale(Math.Max(1, (int)Math.Round(img.Width * scale)), Math.Max(1, (int)Math.Round(img.Height * scale)));
	}

	/// <summary>
	/// The generic data export. Layout:
	/// <code>
	/// { "format": "tilesharp-export", "version": 1, "id", "name",
	///   "width", "height", "tileSize" (cells), "pixelWidth", "pixelHeight", "wrap": [x, y],
	///   "properties": { name: value },
	///   "tilesets": [ { "id", "image", "firstGid", "tileWidth", "tileHeight", "margin", "spacing", "columns", "tileCount",
	///                   "animations": [ { "tileId", "frames": [ { "tileId", "duration" (ms) } ] } ] } ],
	///   "spriteSheets": [ { "sprite", "frameWidth", "frameHeight", "durations": [ms, ...] } ],   (animated sprites; frames left to right, top to bottom)
	///   "layers": [
	///     { "type": "terrain", "name", "visible", "opacity", "properties", "terrainSet", "terrains": [names],
	///       "cornersWidth", "cornersHeight", "corners": [0 = none, n = terrains[n-1]] },
	///     { "type": "tiles", ..., "data": [gid, ...] (Tiled-style gids; bit 31 = flip X, bit 30 = flip Y) },
	///     { "type": "objects", ..., "objects": [ { "id", "name", "kind", "x", "y", "sprite", "flip", "radius", "width", "height", "properties" } ] },
	///     { "type": "image", ..., "image", "offsetX", "offsetY", "repeatX", "repeatY" } ] }
	/// </code>
	/// Sprites are anchored at their bottom centre; circles at their centre; rects at their top-left.
	/// </summary>
	public static byte[] WriteJson(MapDocument map, Project project, IMapAssets assets)
	{
		assets = ProjectAssets.For(assets, project);
		var gids = GlobalTilesets(map, project, assets);
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", JsonFormat);
			w.WriteNumber("version", 1);
			w.WriteString("id", map.Id);
			w.WriteString("name", map.Name);
			w.WriteNumber("width", map.Width);
			w.WriteNumber("height", map.Height);
			w.WriteNumber("tileSize", map.TileSize);
			w.WriteNumber("pixelWidth", map.PixelWidth);
			w.WriteNumber("pixelHeight", map.PixelHeight);
			w.WriteStartArray("wrap");
			w.WriteBooleanValue(map.WrapX);
			w.WriteBooleanValue(map.WrapY);
			w.WriteEndArray();
			map.Properties.WriteValues(w, "properties");

			w.WriteStartArray("tilesets");
			foreach (var g in gids.Sets)
			{
				w.WriteStartObject();
				w.WriteString("id", g.Set.Id);
				if (g.Set.Library is { } lib)
				{
					// an image library: each tile is an image (animated ones: frames left to right, top to bottom)
					w.WriteString("kind", "images");
					w.WriteNumber("firstGid", g.FirstGid);
					w.WriteStartArray("tiles");
					for (int id = 0; id < lib.Tiles.Count; id++)
					{
						if (lib.TileImage(id) is not { } path)
							continue;
						var img = assets.Image(path);
						w.WriteStartObject();
						w.WriteNumber("tileId", id);
						w.WriteString("image", path);
						w.WriteNumber("width", img?.Width ?? 0);
						w.WriteNumber("height", img?.Height ?? 0);
						if (g.Set.InfoOf(id) is { IsDefault: false } info)
						{
							if (info.Class.Length > 0)
								w.WriteString("class", info.Class);
							w.WriteNumber("probability", info.Probability);
							project.Effective(info.Properties, info.Class).WriteValues(w, "properties");
						}
						if (assets.Animation(path) is { } sheet)
						{
							w.WriteNumber("frameWidth", sheet.FrameWidth);
							w.WriteNumber("frameHeight", sheet.FrameHeight);
							w.WriteStartArray("durations");
							foreach (var d in sheet.Durations)
								w.WriteNumberValue(d);
							w.WriteEndArray();
						}
						w.WriteEndObject();
					}
					w.WriteEndArray();
					w.WriteEndObject();
					continue;
				}
				w.WriteString("image", g.Set.Image);
				w.WriteNumber("firstGid", g.FirstGid);
				w.WriteNumber("tileWidth", g.Set.TileWidth);
				w.WriteNumber("tileHeight", g.Set.TileHeight);
				w.WriteNumber("margin", g.Set.Margin);
				w.WriteNumber("spacing", g.Set.Spacing);
				w.WriteNumber("columns", g.Columns);
				w.WriteNumber("tileCount", g.Count);
				if (g.Set.Animations.Count > 0)
				{
					w.WriteStartArray("animations");
					foreach (var (tile, anim) in g.Set.Animations.OrderBy(kv => kv.Key))
					{
						w.WriteStartObject();
						w.WriteNumber("tileId", tile);
						w.WriteStartArray("frames");
						foreach (var f in anim.Frames)
						{
							w.WriteStartObject();
							w.WriteNumber("tileId", f.TileId);
							w.WriteNumber("duration", f.Duration);
							w.WriteEndObject();
						}
						w.WriteEndArray();
						w.WriteEndObject();
					}
					w.WriteEndArray();
				}
				// tiles' classes, probabilities and properties: "tileInfo": [ { "tile", "class", "probability", "properties" } ]
				TileInfo.WriteExport(w, g.Set.TileInfos, project);
				w.WriteEndObject();
			}
			w.WriteEndArray();

			// animated sprites used by this map
			w.WriteStartArray("spriteSheets");
			foreach (var sheet in map.AllObjects.Select(o => o.Sprite).Distinct().Select(project.SpriteSheet).OfType<SpriteSheet>())
			{
				w.WriteStartObject();
				w.WriteString("sprite", sheet.Path);
				w.WriteNumber("frameWidth", sheet.FrameWidth);
				w.WriteNumber("frameHeight", sheet.FrameHeight);
				w.WriteStartArray("durations");
				foreach (var d in sheet.Durations)
					w.WriteNumberValue(d);
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();

			var layerContext = new LayerExportContext { Map = map, Project = project, Assets = assets, Gids = gids };
			// groups nest their layers; offset, parallax and tint are each layer's own (add the groups' up, like Tiled)
			void WriteLayers(GroupLayer? parent)
			{
				w.WriteStartArray("layers");
				foreach (var layer in map.ChildrenOf(parent))
				{
					w.WriteStartObject();
					w.WriteString("type", layer.TypeName);
					w.WriteString("name", layer.Name);
					w.WriteBoolean("visible", layer.Visible);
					w.WriteNumber("opacity", MathF.Round(layer.Opacity, 3));
					MapFile.WriteLook(w, layer);
					layer.Properties.WriteValues(w, "properties");
					Registry.For(layer).WriteExport(w, layer, layerContext);
					if (layer is GroupLayer g)
						WriteLayers(g);
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}
			if (map.Layers.Any(l => l.ParallaxX != 1 || l.ParallaxY != 1))
			{
				w.WriteStartArray("parallaxOrigin");
				w.WriteNumberValue(map.ParallaxOrigin.x);
				w.WriteNumberValue(map.ParallaxOrigin.y);
				w.WriteEndArray();
			}
			WriteLayers(null);
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	internal sealed record GlobalSet(Tileset Set, int FirstGid, int Columns, int Count);

	/// <summary>The animated images of an image library tileset: tile id, image, its animation and frame count.</summary>
	internal static List<(int tileId, string image, SpriteSheet sheet, int frames)> CollectionFrames(Tileset set, IMapAssets assets)
	{
		var list = new List<(int, string, SpriteSheet, int)>();
		if (set.Library is not { } lib)
			return list;
		for (int id = 0; id < lib.Tiles.Count; id++)
			if (lib.TileImage(id) is { } path && assets.Animation(path) is { FrameCount: > 1 } sheet)
				list.Add((id, path, sheet, sheet.FrameCount));
		return list;
	}

	/// <summary>Tiled-style global tile ids across all tilesets used by the map's tile layers.</summary>
	internal sealed class GidTable
	{
		public List<GlobalSet> Sets { get; } = new();

		/// <summary>The gid of a tile of a tileset (0 when the tileset isn't in the table).</summary>
		public uint GidOf(string tilesetId, int tile) =>
			Sets.FirstOrDefault(s => s.Set.Id == tilesetId) is { } g ? (uint)(g.FirstGid + tile) : 0;

		public uint Gid(TileLayer layer, uint cell)
		{
			if (cell == 0)
				return 0;
			int si = TileLayer.SetOf(cell);
			if (si < 0 || si >= layer.Tilesets.Count)
				return 0;
			var g = Sets.FirstOrDefault(s => s.Set.Id == layer.Tilesets[si]);
			if (g == null)
				return 0;
			return (uint)(g.FirstGid + TileLayer.TileOf(cell)) | TileLayer.FlagsOf(cell);
		}
	}

	internal static GidTable GlobalTilesets(MapDocument map, Project project, IMapAssets assets)
	{
		var table = new GidTable();
		int next = 1;
		// tilesets of tile layers, then of tile objects
		var used = map.LayersOf<TileLayer>().SelectMany(l => l.Tilesets)
			.Concat(map.AllObjects.Where(o => o.Kind == ObjectKind.Tile).Select(o => o.Tileset).OfType<string>());
		foreach (var id in used.Distinct())
		{
			if (project.Tileset(id) is not { } set)
				continue;
			if (set.Library is { } lib)
			{
				// an image library: one tile per image, then (for Tiled) one per frame of the animated ones
				int count = lib.Tiles.Count + CollectionFrames(set, assets).Sum(f => f.frames);
				table.Sets.Add(new GlobalSet(set, next, 0, Math.Max(1, count)));
				next += Math.Max(1, count);
				continue;
			}
			var img = assets.Image(set.Image);
			int cols = img != null ? set.Columns(img.Width) : 1;
			int rows = img != null ? set.Rows(img.Height) : 1;
			table.Sets.Add(new GlobalSet(set, next, cols, cols * rows));
			next += cols * rows;
		}
		return table;
	}
}
