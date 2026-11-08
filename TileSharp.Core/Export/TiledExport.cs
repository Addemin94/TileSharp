using System.Globalization;
using System.Text.Json;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Export;

/// <summary>
/// Exports a map as a Tiled JSON map (.tmj). Tile layers stay tile layers (tilesets embedded),
/// object layers become object groups (sprites through an image-collection tileset), and terrain
/// and image layers are rendered to PNGs next to the map and referenced as image layers.
/// </summary>
public static class TiledExport
{
	public static IEnumerable<ExportFile> Write(string path, MapDocument map, Project project, IMapAssets assets, MapRenderer renderer)
	{
		assets = ProjectAssets.For(assets, project);
		var files = new List<ExportFile>();
		var dir = DirectoryOf(path);
		var stem = System.IO.Path.GetFileNameWithoutExtension(path);
		var gids = Exporter.GlobalTilesets(map, project, assets);
		int spriteFirstGid = gids.Sets.Count > 0 ? gids.Sets[^1].FirstGid + gids.Sets[^1].Count : 1;
		var sprites = map.AllObjects.Where(o => o.Kind == ObjectKind.Sprite && o.Sprite != null)
			.Select(o => o.Sprite!).Distinct().ToList();

		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("type", "map");
			w.WriteString("version", "1.10");
			w.WriteString("tiledversion", "1.11.0");
			w.WriteString("orientation", "orthogonal");
			w.WriteString("renderorder", "right-down");
			w.WriteNumber("width", map.Width);
			w.WriteNumber("height", map.Height);
			w.WriteNumber("tilewidth", map.TileSize);
			w.WriteNumber("tileheight", map.TileSize);
			w.WriteBoolean("infinite", false);
			if (map.Background is { } bg)
				w.WriteString("backgroundcolor", bg.ToHex());
			var props = map.Properties.Clone();
			props.Set("wrapX", PropertyType.Bool, map.WrapX ? "true" : "false");
			props.Set("wrapY", PropertyType.Bool, map.WrapY ? "true" : "false");
			WriteProperties(w, props);

			if (map.Layers.Any(l => l.ParallaxX != 1 || l.ParallaxY != 1))
			{
				w.WriteNumber("parallaxoriginx", map.ParallaxOrigin.x);
				w.WriteNumber("parallaxoriginy", map.ParallaxOrigin.y);
			}

			int layerId = 1, nextObject = map.NextObjectId;
			w.WriteStartArray("layers");
			WriteLayers(null);
			void WriteLayers(GroupLayer? parent)
			{
				foreach (var layer in map.ChildrenOf(parent))
				{
					w.WriteStartObject();
					w.WriteNumber("id", layerId++);
					w.WriteString("name", layer.Name);
					w.WriteBoolean("visible", layer.Visible);
					w.WriteNumber("opacity", MathF.Round(layer.Opacity, 3));
					w.WriteNumber("x", 0);
					w.WriteNumber("y", 0);
					// baked image layers already hold their picture's place
					if ((layer.OffsetX != 0 || layer.OffsetY != 0) && !Registry.For(layer).DrawsOffset)
					{
						w.WriteNumber("offsetx", layer.OffsetX);
						w.WriteNumber("offsety", layer.OffsetY);
					}
					if (layer.ParallaxX != 1 || layer.ParallaxY != 1)
					{
						w.WriteNumber("parallaxx", MathF.Round(layer.ParallaxX, 3));
						w.WriteNumber("parallaxy", MathF.Round(layer.ParallaxY, 3));
					}
					if (layer.Tint is { } tint)
						w.WriteString("tintcolor", $"#{tint.A:x2}{tint.R:x2}{tint.G:x2}{tint.B:x2}");
					WriteProperties(w, layer.Properties);
					switch (layer)
					{
						case GroupLayer g:
							w.WriteString("type", "group");
							w.WriteStartArray("layers");
							WriteLayers(g);
							w.WriteEndArray();
							break;
						case TileLayer tl:
							w.WriteString("type", "tilelayer");
							w.WriteNumber("width", map.Width);
							w.WriteNumber("height", map.Height);
							w.WriteStartArray("data");
							foreach (var cell in tl.Cells)
								w.WriteNumberValue(gids.Gid(tl, cell));
							w.WriteEndArray();
							break;
						case ObjectLayer ol:
							w.WriteString("type", "objectgroup");
							w.WriteString("draworder", ol.DrawOrder == DrawOrder.Manual ? "index" : "topdown");
							w.WriteStartArray("objects");
							foreach (var o in ol.Objects)
								WriteObject(w, o, project, assets, sprites, spriteFirstGid, gids, ref nextObject);
							w.WriteEndArray();
							break;
						default:
							// terrain and image layers: baked to a PNG of their own (Tiled adds opacity, offset and tint)
							var image = $"{stem}.{Project.MakeId(layer.Name, [])}.png";
							var png = renderer.RenderMap(new RenderOptions { Layers = l => ReferenceEquals(l, layer), Plain = true });
							files.Add(new ExportFile(Combine(dir, image), Png.Encode(png)));
							w.WriteString("type", "imagelayer");
							w.WriteString("image", image);
							w.WriteNumber("imagewidth", map.PixelWidth);
							w.WriteNumber("imageheight", map.PixelHeight);
							break;
					}
					w.WriteEndObject();
				}
			}
			// what blocks movement, as rectangles in an object group of its own (hidden, like a debug layer)
			var collision = Collisions.CollisionMap.Build(map, project, assets);
			var rects = collision.WorldRects();
			if (rects.Count > 0)
			{
				w.WriteStartObject();
				w.WriteNumber("id", layerId++);
				w.WriteString("name", "Collision");
				w.WriteString("type", "objectgroup");
				w.WriteBoolean("visible", false);
				w.WriteNumber("opacity", 1);
				w.WriteNumber("x", 0);
				w.WriteNumber("y", 0);
				w.WriteString("draworder", "topdown");
				w.WriteStartArray("objects");
				foreach (var (x, y, rw, rh) in rects)
				{
					w.WriteStartObject();
					w.WriteNumber("id", nextObject++);
					w.WriteString("name", "");
					w.WriteString("type", "collision");
					w.WriteNumber("rotation", 0);
					w.WriteBoolean("visible", true);
					w.WriteNumber("x", x);
					w.WriteNumber("y", y);
					w.WriteNumber("width", rw);
					w.WriteNumber("height", rh);
					w.WriteEndObject();
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteNumber("nextlayerid", layerId);
			w.WriteNumber("nextobjectid", nextObject);

			w.WriteStartArray("tilesets");
			foreach (var g in gids.Sets)
			{
				if (g.Set.Library != null)
				{
					WriteCollection(w, g, assets, dir, project);
					continue;
				}
				var img = assets.Image(g.Set.Image);
				w.WriteStartObject();
				w.WriteNumber("firstgid", g.FirstGid);
				w.WriteString("name", g.Set.Name);
				w.WriteNumber("tilewidth", g.Set.TileWidth);
				w.WriteNumber("tileheight", g.Set.TileHeight);
				w.WriteNumber("tilecount", g.Count);
				w.WriteNumber("columns", g.Columns);
				w.WriteNumber("margin", g.Set.Margin);
				w.WriteNumber("spacing", g.Set.Spacing);
				w.WriteString("image", Relative(dir, g.Set.Image));
				w.WriteNumber("imagewidth", img?.Width ?? g.Set.TileWidth);
				w.WriteNumber("imageheight", img?.Height ?? g.Set.TileHeight);
				var described = g.Set.Animations.Keys.Concat(g.Set.TileInfos.Where(i => !i.Value.IsDefault).Select(i => i.Key))
					.Concat(g.Set.Collisions.Where(c => c.Value.Blocks).Select(c => c.Key)).Distinct().Order().ToList();
				if (described.Count > 0)
				{
					// Tiled's own tile animations, and tiles' classes, probabilities and properties
					w.WriteStartArray("tiles");
					foreach (var tile in described)
					{
						w.WriteStartObject();
						w.WriteNumber("id", tile);
						WriteTileInfo(w, g.Set.InfoOf(tile), project);
						WriteTileCollision(w, g.Set.CollisionOf(tile), g.Set.TileWidth, g.Set.TileHeight);
						if (g.Set.Animations.TryGetValue(tile, out var anim))
						{
							w.WriteStartArray("animation");
							foreach (var f in anim.Frames)
							{
								w.WriteStartObject();
								w.WriteNumber("tileid", f.TileId);
								w.WriteNumber("duration", f.Duration);
								w.WriteEndObject();
							}
							w.WriteEndArray();
						}
						w.WriteEndObject();
					}
					w.WriteEndArray();
				}
				w.WriteEndObject();
			}
			if (sprites.Count > 0)
			{
				var sizes = sprites.Select(s => assets.Image(s) is { } i ? (i.Width, i.Height) : (16, 16)).ToList();
				var frames = sprites.Select(s => project.SpriteSize(s, p => assets.Image(p) is { } i ? (i.Width, i.Height) : (16, 16))).ToList();
				w.WriteStartObject();
				w.WriteNumber("firstgid", spriteFirstGid);
				w.WriteString("name", "Sprites");
				w.WriteNumber("tilewidth", frames.Max(s => s.w));
				w.WriteNumber("tileheight", frames.Max(s => s.h));
				w.WriteNumber("tilecount", sprites.Count);
				w.WriteNumber("columns", 0);
				w.WriteStartObject("grid");
				w.WriteString("orientation", "orthogonal");
				w.WriteNumber("width", 1);
				w.WriteNumber("height", 1);
				w.WriteEndObject();
				w.WriteNumber("margin", 0);
				w.WriteNumber("spacing", 0);
				w.WriteStartArray("tiles");
				for (int i = 0; i < sprites.Count; i++)
				{
					w.WriteStartObject();
					w.WriteNumber("id", i);
					w.WriteString("image", Relative(dir, sprites[i]));
					w.WriteNumber("imagewidth", sizes[i].Item1);
					w.WriteNumber("imageheight", sizes[i].Item2);
					if (project.SpriteSheet(sprites[i]) is { } sheet)
					{
						// sprite sheets: the first frame, as a sub-rectangle (Tiled 1.9+)
						w.WriteNumber("x", 0);
						w.WriteNumber("y", 0);
						w.WriteNumber("width", sheet.FrameWidth);
						w.WriteNumber("height", sheet.FrameHeight);
					}
					w.WriteEndObject();
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		files.Insert(0, new ExportFile(path, ms.ToArray()));
		return files;
	}

	/// <summary>A tile's class, probability and properties, Tiled's way.</summary>
	/// <summary>A tile's collision as Tiled's collision editor keeps it: an object group of boxes, ellipses and polygons.</summary>
	static void WriteTileCollision(Utf8JsonWriter w, Collision c, int width, int height)
	{
		if (!c.Blocks)
			return;
		w.WriteStartObject("objectgroup");
		w.WriteString("type", "objectgroup");
		w.WriteString("draworder", "index");
		w.WriteString("name", "");
		w.WriteNumber("opacity", 1);
		w.WriteBoolean("visible", true);
		w.WriteNumber("x", 0);
		w.WriteNumber("y", 0);
		w.WriteStartArray("objects");
		int id = 1;
		foreach (var part in c.Parts(width, height))
		{
			w.WriteStartObject();
			w.WriteNumber("id", id++);
			w.WriteString("name", "");
			w.WriteString("type", "");
			w.WriteNumber("rotation", 0);
			w.WriteBoolean("visible", true);
			if (part.Kind == ShapeKind.Polygon && part.Points is { } points)
			{
				w.WriteNumber("x", MathF.Round(points[0].X, 2));
				w.WriteNumber("y", MathF.Round(points[0].Y, 2));
				w.WriteNumber("width", 0);
				w.WriteNumber("height", 0);
				w.WriteStartArray("polygon");
				foreach (var pt in points)
				{
					w.WriteStartObject();
					w.WriteNumber("x", MathF.Round(pt.X - points[0].X, 2));
					w.WriteNumber("y", MathF.Round(pt.Y - points[0].Y, 2));
					w.WriteEndObject();
				}
				w.WriteEndArray();
			}
			else
			{
				// Tiled's ellipses fill their box: a circle's box is its square
				float d = part.Kind == ShapeKind.Circle ? Math.Min(part.W, part.H) : 0;
				float x = part.Kind == ShapeKind.Circle ? part.X + (part.W - d) / 2 : part.X, y = part.Kind == ShapeKind.Circle ? part.Y + (part.H - d) / 2 : part.Y;
				w.WriteNumber("x", MathF.Round(x, 2));
				w.WriteNumber("y", MathF.Round(y, 2));
				w.WriteNumber("width", MathF.Round(part.Kind == ShapeKind.Circle ? d : part.W, 2));
				w.WriteNumber("height", MathF.Round(part.Kind == ShapeKind.Circle ? d : part.H, 2));
				if (part.Kind == ShapeKind.Circle)
					w.WriteBoolean("ellipse", true);
			}
			w.WriteEndObject();
		}
		w.WriteEndArray();
		w.WriteEndObject();
	}

	static void WriteTileInfo(Utf8JsonWriter w, TileInfo? info, Project project)
	{
		if (info is not { IsDefault: false })
			return;
		if (info.Class.Length > 0)
			w.WriteString("type", info.Class);
		if (Math.Abs(info.Probability - 1) > 1e-6)
			w.WriteNumber("probability", MathF.Round(info.Probability, 4));
		WriteProperties(w, project.Effective(info.Properties, info.Class));
	}

	/// <summary>
	/// An image library as a Tiled image collection: one tile per image. An animated image shows its first frame
	/// (a sub-rectangle, Tiled 1.9+) and animates through extra tiles, one per frame.
	/// </summary>
	static void WriteCollection(Utf8JsonWriter w, Exporter.GlobalSet g, IMapAssets assets, string dir, Project project)
	{
		var lib = g.Set.Library!;
		var animated = Exporter.CollectionFrames(g.Set, assets);
		var sizes = Enumerable.Range(0, lib.Tiles.Count).Select(id => g.Set.Source(id, assets) is { } s ? (s.Width, s.Height) : (16, 16)).ToList();
		w.WriteStartObject();
		w.WriteNumber("firstgid", g.FirstGid);
		w.WriteString("name", g.Set.Name);
		w.WriteNumber("tilewidth", sizes.Select(s => s.Item1).DefaultIfEmpty(16).Max());
		w.WriteNumber("tileheight", sizes.Select(s => s.Item2).DefaultIfEmpty(16).Max());
		w.WriteNumber("tilecount", g.Count);
		w.WriteNumber("columns", 0);
		w.WriteNumber("margin", 0);
		w.WriteNumber("spacing", 0);
		w.WriteStartArray("tiles");
		void Tile(int id, string image, int x, int y, int width, int height, Action? extra = null)
		{
			var img = assets.Image(image);
			w.WriteStartObject();
			w.WriteNumber("id", id);
			w.WriteString("image", Relative(dir, image));
			w.WriteNumber("imagewidth", img?.Width ?? width);
			w.WriteNumber("imageheight", img?.Height ?? height);
			w.WriteNumber("x", x);
			w.WriteNumber("y", y);
			w.WriteNumber("width", width);
			w.WriteNumber("height", height);
			extra?.Invoke();
			w.WriteEndObject();
		}
		int nextFrameId = lib.Tiles.Count;
		var frameIds = new Dictionary<int, int>();
		foreach (var a in animated)
		{
			frameIds[a.tileId] = nextFrameId;
			nextFrameId += a.frames;
		}
		for (int id = 0; id < lib.Tiles.Count; id++)
		{
			if (lib.TileImage(id) is not { } image)
				continue;
			var (tw, th) = sizes[id];
			var anim = animated.FirstOrDefault(a => a.tileId == id);
			Tile(id, image, 0, 0, tw, th, () =>
			{
				WriteTileInfo(w, g.Set.InfoOf(id), project);
				var (fw, fh) = project.SpriteSize(image, p => assets.Image(p) is { } i ? (i.Width, i.Height) : (tw, th));
				WriteTileCollision(w, project.TileCollision(g.Set, id), fw, fh);
				if (anim.sheet == null)
					return;
				w.WriteStartArray("animation");
				for (int f = 0; f < anim.frames; f++)
				{
					w.WriteStartObject();
					w.WriteNumber("tileid", frameIds[id] + f);
					w.WriteNumber("duration", anim.sheet.Durations[f]);
					w.WriteEndObject();
				}
				w.WriteEndArray();
			});
		}
		foreach (var a in animated)
		{
			var img = assets.Image(a.image);
			for (int f = 0; f < a.frames; f++)
			{
				var (x, y, fw, fh) = a.sheet.FrameRect(f, img?.Width ?? a.sheet.FrameWidth);
				Tile(frameIds[a.tileId] + f, a.image, x, y, fw, fh);
			}
		}
		w.WriteEndArray();
		w.WriteEndObject();
	}

	static void WriteObject(Utf8JsonWriter w, MapObject o, Project project, IMapAssets assets, List<string> sprites, int spriteFirstGid,
		Exporter.GidTable gids, ref int nextObject)
	{
		// a block of tiles: Tiled's tile objects are one tile each, so one per tile of the block (unturned)
		if (o.Kind == ObjectKind.Tile && (o.TilesWide > 1 || o.TilesHigh > 1) && project.Tileset(o.Tileset) is { IsCollection: false } blockSet
		    && assets.Image(blockSet.Image) is { } atlas)
		{
			int cols = blockSet.Columns(atlas.Width);
			double tw = o.Width / o.TilesWide, th = o.Height / o.TilesHigh, left = o.X - o.Width / 2, top = o.Y - o.Height;
			for (int ty = 0; ty < o.TilesHigh; ty++)
				for (int tx = 0; tx < o.TilesWide; tx++)
				{
					int col = o.Flip ? o.TilesWide - 1 - tx : tx;
					var part = o.Clone();
					part.Id = tx == 0 && ty == 0 ? o.Id : nextObject++;
					part.Tile = o.Tile + ty * cols + col;
					part.TilesWide = part.TilesHigh = 1;
					part.Width = (float)tw;
					part.Height = (float)th;
					part.X = (float)(left + tx * tw + tw / 2);
					part.Y = (float)(top + (ty + 1) * th);
					part.Rotation = 0;
					WriteObject(w, part, project, assets, sprites, spriteFirstGid, gids, ref nextObject);
				}
			return;
		}
		w.WriteStartObject();
		w.WriteNumber("id", o.Id);
		w.WriteString("name", o.Name);
		w.WriteString("type", o.Class);
		w.WriteNumber("rotation", o.CanRotate ? MathF.Round(o.Rotation, 2) : 0);
		w.WriteBoolean("visible", true);
		switch (o.Kind)
		{
			case ObjectKind.Sprite or ObjectKind.Tile:
				var (sw, sh) = o.Kind == ObjectKind.Tile ? ((double)o.Width, (double)o.Height)
					: o.Sprite != null ? project.SpriteSize(o.Sprite, p => assets.Image(p) is { } img ? (img.Width, img.Height) : (16, 16)) : (16, 16);
				uint gid = (o.Kind == ObjectKind.Tile ? gids.GidOf(o.Tileset ?? "", o.Tile) : (uint)(spriteFirstGid + Math.Max(0, sprites.IndexOf(o.Sprite ?? ""))))
				           | (o.Flip ? TileLayer.FlipX : 0);
				w.WriteNumber("gid", gid);
				// Tiled anchors tile objects at their bottom-left (and turns them round it)
				var (bx, by) = ObjectEditing.FromLocal(o, -sw / 2, 0);
				w.WriteNumber("x", Math.Round(o.X + bx, 2));
				w.WriteNumber("y", Math.Round(o.Y + by, 2));
				w.WriteNumber("width", Math.Round(sw, 2));
				w.WriteNumber("height", Math.Round(sh, 2));
				break;
			case ObjectKind.Ellipse:
				w.WriteBoolean("ellipse", true);
				w.WriteNumber("x", MathF.Round(o.X, 2));
				w.WriteNumber("y", MathF.Round(o.Y, 2));
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				break;
			case ObjectKind.Text:
				w.WriteNumber("x", MathF.Round(o.X, 2));
				w.WriteNumber("y", MathF.Round(o.Y, 2));
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				w.WriteStartObject("text");
				w.WriteString("text", o.Text);
				w.WriteNumber("pixelsize", o.FontSize);
				w.WriteString("color", o.TextColor.ToHex());
				w.WriteBoolean("wrap", true);
				if (o.Bold)
					w.WriteBoolean("bold", true);
				if (o.Align != TextAlign.Left)
					w.WriteString("halign", o.Align.ToString().ToLowerInvariant());
				w.WriteEndObject();
				break;
			case ObjectKind.Point:
				w.WriteBoolean("point", true);
				w.WriteNumber("x", MathF.Round(o.X, 2));
				w.WriteNumber("y", MathF.Round(o.Y, 2));
				w.WriteNumber("width", 0);
				w.WriteNumber("height", 0);
				break;
			case ObjectKind.Circle:
				w.WriteBoolean("ellipse", true);
				w.WriteNumber("x", MathF.Round(o.X - o.Radius, 2));
				w.WriteNumber("y", MathF.Round(o.Y - o.Radius, 2));
				w.WriteNumber("width", MathF.Round(o.Radius * 2, 2));
				w.WriteNumber("height", MathF.Round(o.Radius * 2, 2));
				break;
			case ObjectKind.Polygon or ObjectKind.Polyline:
				w.WriteNumber("x", MathF.Round(o.X, 2));
				w.WriteNumber("y", MathF.Round(o.Y, 2));
				w.WriteNumber("width", 0);
				w.WriteNumber("height", 0);
				w.WriteStartArray(o.Kind == ObjectKind.Polygon ? "polygon" : "polyline");
				foreach (var p in o.Points)
				{
					w.WriteStartObject();
					w.WriteNumber("x", MathF.Round(p.X, 2));
					w.WriteNumber("y", MathF.Round(p.Y, 2));
					w.WriteEndObject();
				}
				w.WriteEndArray();
				break;
			default:
				w.WriteNumber("x", MathF.Round(o.X, 2));
				w.WriteNumber("y", MathF.Round(o.Y, 2));
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				break;
		}
		WriteProperties(w, project.Effective(o.Properties, o.Class));
		w.WriteEndObject();
	}

	/// <summary>Tiled's typed property list; colours become #AARRGGBB.</summary>
	static void WriteProperties(Utf8JsonWriter w, PropertyBag props)
	{
		if (props.Count == 0)
			return;
		var inv = CultureInfo.InvariantCulture;
		w.WriteStartArray("properties");
		foreach (var p in props)
		{
			w.WriteStartObject();
			w.WriteString("name", p.Name);
			switch (p.Type)
			{
				case PropertyType.Int:
					w.WriteString("type", "int");
					w.WriteNumber("value", long.TryParse(p.Value, NumberStyles.Integer, inv, out var i) ? i : 0);
					break;
				case PropertyType.Float:
					w.WriteString("type", "float");
					w.WriteNumber("value", double.TryParse(p.Value, NumberStyles.Float, inv, out var f) ? f : 0);
					break;
				case PropertyType.Bool:
					w.WriteString("type", "bool");
					w.WriteBoolean("value", p.Value == "true");
					break;
				case PropertyType.Color:
					w.WriteString("type", "color");
					var c = Rgba.Parse(p.Value);
					w.WriteString("value", $"#{c.A:x2}{c.R:x2}{c.G:x2}{c.B:x2}");
					break;
				case PropertyType.File:
					w.WriteString("type", "file");
					w.WriteString("value", p.Value);
					break;
				case PropertyType.Object:
					w.WriteString("type", "object");
					w.WriteNumber("value", int.TryParse(p.Value, NumberStyles.Integer, inv, out var id) ? id : 0);
					break;
				case PropertyType.Enum:
					// Tiled keeps enums as strings naming their type; several values are comma-separated, as here
					w.WriteString("type", "string");
					w.WriteString("propertytype", p.TypeName);
					w.WriteString("value", p.Value);
					break;
				case PropertyType.Class:
					w.WriteString("type", "class");
					w.WriteString("propertytype", p.TypeName);
					p.Members.WriteValues(w, "value");
					break;
				default:
					w.WriteString("type", "string");
					w.WriteString("value", p.Value);
					break;
			}
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	static string DirectoryOf(string path)
	{
		int i = path.LastIndexOf('/');
		return i < 0 ? "" : path[..i];
	}

	static string Combine(string dir, string file) => dir.Length == 0 ? file : $"{dir}/{file}";

	/// <summary>Relative path between two project-relative paths (forward slashes).</summary>
	public static string Relative(string fromDir, string to)
	{
		var a = fromDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
		var b = to.Split('/', StringSplitOptions.RemoveEmptyEntries);
		int common = 0;
		while (common < a.Length && common < b.Length - 1 && a[common] == b[common])
			common++;
		return string.Join('/', Enumerable.Repeat("..", a.Length - common).Concat(b.Skip(common)));
	}
}
