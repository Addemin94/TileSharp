using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Xml;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Core.Export;

/// <summary>
/// Reads Tiled maps (<c>.tmx</c> and <c>.tmj</c>, with embedded or external <c>.tsx</c>/<c>.tsj</c> tilesets) into a
/// map and the project: tilesets with their images, tile classes, probabilities, properties, animations and collision
/// shapes; tile, object, image and group layers with offsets, parallax and tints; every kind of object.
/// Orthogonal maps only; infinite maps are cut to the area that has tiles.
/// </summary>
public static class TiledImport
{
	// ---------------------------------------------------------------- what Tiled files hold, either format

	sealed class TProp
	{
		public string Name = "", Type = "string", Value = "", PropertyType = "";
	}

	sealed class TObject
	{
		public int Id;
		public string Name = "", Class = "";
		public float X, Y, W, H, Rotation;
		public uint Gid;
		public bool Ellipse, Point, Visible = true;
		public List<Vector2>? Polygon, Polyline;
		public string? Text;
		public int FontSize = 16;
		public string? Color, HAlign;
		public bool Bold;
		public List<TProp> Props = new();
	}

	sealed class TTile
	{
		public string Class = "";
		public float Probability = 1;
		public List<TProp> Props = new();
		public List<AnimationFrame> Animation = new();
		public List<TObject> Collision = new();
		public string? Image;
	}

	sealed class TTileset
	{
		public int FirstGid = 1;
		public string Name = "Tileset";
		public int TileWidth = 16, TileHeight = 16, Columns, Count, Margin, Spacing;
		public string? Image;
		/// <summary>Folder the tileset's own paths are relative to ("" for embedded ones: the map's).</summary>
		public string Dir = "";
		public Dictionary<int, TTile> Tiles = new();
	}

	sealed class TLayer
	{
		public string Kind = "tilelayer", Name = "Layer", DrawOrder = "topdown";
		public bool Visible = true, Locked, RepeatX, RepeatY;
		public float Opacity = 1, ParallaxX = 1, ParallaxY = 1;
		public int OffsetX, OffsetY;
		public string? Tint, Image;
		public List<TProp> Props = new();
		public int Width, Height, X, Y;
		public uint[] Data = [];
		/// <summary>Infinite maps: pieces of the layer at their own places.</summary>
		public List<(int x, int y, int w, int h, uint[] data)> Chunks = new();
		public List<TObject> Objects = new();
		public List<TLayer> Children = new();
	}

	sealed class TMap
	{
		public int Width, Height, TileWidth = 16, TileHeight = 16;
		public bool Infinite;
		public string Orientation = "orthogonal";
		public string? Background;
		public List<TProp> Props = new();
		public List<TTileset> Tilesets = new();
		public List<TLayer> Layers = new();
	}

	// ---------------------------------------------------------------- entry points

	/// <summary>Reads a Tiled map (TMX or TMJ by its content) into a map; tilesets and images go into the project.</summary>
	public static MapDocument Import(byte[] data, string fileName, ImportContext ctx)
	{
		var map = IsXml(data) ? ReadTmx(data, ctx) : ReadTmj(data, ctx);
		if (map.Orientation != "orthogonal")
			throw new InvalidDataException($"Only orthogonal maps can be imported (this one is {map.Orientation}).");
		return Convert(map, System.IO.Path.GetFileNameWithoutExtension(fileName), ctx);
	}

	/// <summary>Reads a Tiled tileset (TSX or TSJ) into the project; returns it.</summary>
	public static Tileset ImportTileset(byte[] data, string fileName, ImportContext ctx)
	{
		var t = IsXml(data) ? ReadTsx(Xml(data).DocumentElement!, 1, "") : ReadTsj(Root(data), 1, "");
		if (t.Name == "Tileset")
			t.Name = System.IO.Path.GetFileNameWithoutExtension(fileName);
		return AddTileset(t, ctx);
	}

	static bool IsXml(byte[] data)
	{
		foreach (var b in data)
			if (!char.IsWhiteSpace((char)b) && b != 0xEF && b != 0xBB && b != 0xBF)
				return b == '<';
		return false;
	}

	static XmlDocument Xml(byte[] data)
	{
		var doc = new XmlDocument();
		using var ms = new MemoryStream(data);
		doc.Load(ms);
		return doc;
	}

	static JsonElement Root(byte[] data) => JsonDocument.Parse(data).RootElement.Clone();

	static string Join(string dir, string path) =>
		System.IO.Path.IsPathRooted(path) ? path : dir.Length == 0 ? path : $"{dir}/{path}";

	static string DirOf(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

	// ---------------------------------------------------------------- TMJ / TSJ (JSON)

	static TMap ReadTmj(byte[] data, ImportContext ctx)
	{
		var r = Root(data);
		var map = new TMap
		{
			Width = Json.Int(r, "width", 1), Height = Json.Int(r, "height", 1),
			TileWidth = Json.Int(r, "tilewidth", 16), TileHeight = Json.Int(r, "tileheight", 16),
			Infinite = Json.Bool(r, "infinite", false), Orientation = Json.Str(r, "orientation") ?? "orthogonal",
			Background = Json.Str(r, "backgroundcolor"), Props = JProps(r),
		};
		foreach (var t in Json.Array(r, "tilesets"))
		{
			int first = Json.Int(t, "firstgid", 1);
			if (Json.Str(t, "source") is { } source)
			{
				if (ctx.ReadFile?.Invoke(source) is not { } bytes)
				{
					ctx.Warnings.Add($"tileset {source} not found");
					continue;
				}
				map.Tilesets.Add(IsXml(bytes) ? ReadTsx(Xml(bytes).DocumentElement!, first, DirOf(source)) : ReadTsj(Root(bytes), first, DirOf(source)));
			}
			else
				map.Tilesets.Add(ReadTsj(t, first, ""));
		}
		map.Layers = Json.Array(r, "layers").Select(JLayer).ToList();
		return map;
	}

	static TTileset ReadTsj(JsonElement t, int firstGid, string dir)
	{
		var set = new TTileset
		{
			FirstGid = firstGid, Name = Json.Str(t, "name") ?? "Tileset", Dir = dir,
			TileWidth = Json.Int(t, "tilewidth", 16), TileHeight = Json.Int(t, "tileheight", 16),
			Columns = Json.Int(t, "columns", 0), Count = Json.Int(t, "tilecount", 0),
			Margin = Json.Int(t, "margin", 0), Spacing = Json.Int(t, "spacing", 0), Image = Json.Str(t, "image"),
		};
		foreach (var tile in Json.Array(t, "tiles"))
		{
			var info = new TTile
			{
				Class = Json.Str(tile, "type") ?? Json.Str(tile, "class") ?? "",
				Probability = Json.Float(tile, "probability", 1),
				Props = JProps(tile),
				Image = Json.Str(tile, "image"),
				Animation = Json.Array(tile, "animation").Select(f => new AnimationFrame(Json.Int(f, "tileid", 0), Json.Int(f, "duration", 100))).ToList(),
			};
			if (tile.TryGetProperty("objectgroup", out var og))
				info.Collision = Json.Array(og, "objects").Select(JObject).ToList();
			set.Tiles[Json.Int(tile, "id", 0)] = info;
		}
		return set;
	}

	static TLayer JLayer(JsonElement e)
	{
		var l = new TLayer
		{
			Kind = Json.Str(e, "type") ?? "tilelayer", Name = Json.Str(e, "name") ?? "Layer",
			Visible = Json.Bool(e, "visible", true), Locked = Json.Bool(e, "locked", false), Opacity = Json.Float(e, "opacity", 1),
			OffsetX = (int)Math.Round(Json.Float(e, "offsetx", 0)), OffsetY = (int)Math.Round(Json.Float(e, "offsety", 0)),
			ParallaxX = Json.Float(e, "parallaxx", 1), ParallaxY = Json.Float(e, "parallaxy", 1), Tint = Json.Str(e, "tintcolor"),
			Props = JProps(e), Width = Json.Int(e, "width", 0), Height = Json.Int(e, "height", 0),
			Image = Json.Str(e, "image"), RepeatX = Json.Bool(e, "repeatx", false), RepeatY = Json.Bool(e, "repeaty", false),
			DrawOrder = Json.Str(e, "draworder") ?? "topdown",
		};
		if (e.TryGetProperty("data", out var data))
			l.Data = JData(data, Json.Str(e, "encoding"), Json.Str(e, "compression"));
		foreach (var c in Json.Array(e, "chunks"))
			l.Chunks.Add((Json.Int(c, "x", 0), Json.Int(c, "y", 0), Json.Int(c, "width", 0), Json.Int(c, "height", 0),
				c.TryGetProperty("data", out var cd) ? JData(cd, Json.Str(e, "encoding"), Json.Str(e, "compression")) : []));
		l.Objects = Json.Array(e, "objects").Select(JObject).ToList();
		l.Children = Json.Array(e, "layers").Select(JLayer).ToList();
		return l;
	}

	static uint[] JData(JsonElement data, string? encoding, string? compression) =>
		data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().Select(v => v.GetUInt32()).ToArray()
		: encoding == "base64" ? Base64(data.GetString() ?? "", compression)
		: [];

	static TObject JObject(JsonElement o)
	{
		var obj = new TObject
		{
			Id = Json.Int(o, "id", 0), Name = Json.Str(o, "name") ?? "", Class = Json.Str(o, "type") ?? Json.Str(o, "class") ?? "",
			X = Json.Float(o, "x", 0), Y = Json.Float(o, "y", 0), W = Json.Float(o, "width", 0), H = Json.Float(o, "height", 0),
			Rotation = Json.Float(o, "rotation", 0), Gid = o.TryGetProperty("gid", out var g) ? g.GetUInt32() : 0,
			Ellipse = Json.Bool(o, "ellipse", false), Point = Json.Bool(o, "point", false), Visible = Json.Bool(o, "visible", true),
			Props = JProps(o),
		};
		if (o.TryGetProperty("polygon", out var poly))
			obj.Polygon = poly.EnumerateArray().Select(p => new Vector2(Json.Float(p, "x", 0), Json.Float(p, "y", 0))).ToList();
		if (o.TryGetProperty("polyline", out var line))
			obj.Polyline = line.EnumerateArray().Select(p => new Vector2(Json.Float(p, "x", 0), Json.Float(p, "y", 0))).ToList();
		if (o.TryGetProperty("text", out var t))
		{
			obj.Text = Json.Str(t, "text") ?? "";
			obj.FontSize = Json.Int(t, "pixelsize", 16);
			obj.Color = Json.Str(t, "color");
			obj.Bold = Json.Bool(t, "bold", false);
			obj.HAlign = Json.Str(t, "halign");
		}
		return obj;
	}

	static List<TProp> JProps(JsonElement e) => Json.Array(e, "properties").Select(p => new TProp
	{
		Name = Json.Str(p, "name") ?? "", Type = Json.Str(p, "type") ?? "string", PropertyType = Json.Str(p, "propertytype") ?? "",
		Value = p.TryGetProperty("value", out var v) ? v.ValueKind switch
		{
			JsonValueKind.String => v.GetString() ?? "",
			JsonValueKind.True => "true",
			JsonValueKind.False => "false",
			JsonValueKind.Number => v.GetRawText(),
			_ => v.GetRawText(),
		} : "",
	}).ToList();

	// ---------------------------------------------------------------- TMX / TSX (XML)

	static string? Attr(XmlElement e, string name) => e.HasAttribute(name) ? e.GetAttribute(name) : null;
	static int Int(XmlElement e, string name, int fallback) => int.TryParse(Attr(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
	static float Float(XmlElement e, string name, float fallback) => float.TryParse(Attr(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
	static bool Bool(XmlElement e, string name, bool fallback) => Attr(e, name) is { } v ? v is "1" or "true" : fallback;
	static IEnumerable<XmlElement> Kids(XmlElement e, string name) => e.ChildNodes.OfType<XmlElement>().Where(c => c.Name == name);
	static XmlElement? Kid(XmlElement e, string name) => Kids(e, name).FirstOrDefault();

	static TMap ReadTmx(byte[] data, ImportContext ctx)
	{
		var r = Xml(data).DocumentElement ?? throw new InvalidDataException("Empty TMX file");
		var map = new TMap
		{
			Width = Int(r, "width", 1), Height = Int(r, "height", 1), TileWidth = Int(r, "tilewidth", 16), TileHeight = Int(r, "tileheight", 16),
			Infinite = Bool(r, "infinite", false), Orientation = Attr(r, "orientation") ?? "orthogonal", Background = Attr(r, "backgroundcolor"),
			Props = XProps(r),
		};
		foreach (var t in Kids(r, "tileset"))
		{
			int first = Int(t, "firstgid", 1);
			if (Attr(t, "source") is { } source)
			{
				if (ctx.ReadFile?.Invoke(source) is not { } bytes)
				{
					ctx.Warnings.Add($"tileset {source} not found");
					continue;
				}
				map.Tilesets.Add(IsXml(bytes) ? ReadTsx(Xml(bytes).DocumentElement!, first, DirOf(source)) : ReadTsj(Root(bytes), first, DirOf(source)));
			}
			else
				map.Tilesets.Add(ReadTsx(t, first, ""));
		}
		map.Layers = XLayers(r);
		return map;
	}

	static List<TLayer> XLayers(XmlElement parent) => parent.ChildNodes.OfType<XmlElement>()
		.Where(e => e.Name is "layer" or "objectgroup" or "imagelayer" or "group").Select(XLayer).ToList();

	static TTileset ReadTsx(XmlElement t, int firstGid, string dir)
	{
		var set = new TTileset
		{
			FirstGid = firstGid, Name = Attr(t, "name") ?? "Tileset", Dir = dir,
			TileWidth = Int(t, "tilewidth", 16), TileHeight = Int(t, "tileheight", 16), Columns = Int(t, "columns", 0), Count = Int(t, "tilecount", 0),
			Margin = Int(t, "margin", 0), Spacing = Int(t, "spacing", 0), Image = Kid(t, "image") is { } img ? Attr(img, "source") : null,
		};
		foreach (var tile in Kids(t, "tile"))
		{
			var info = new TTile
			{
				Class = Attr(tile, "type") ?? Attr(tile, "class") ?? "",
				Probability = Float(tile, "probability", 1),
				Props = XProps(tile),
				Image = Kid(tile, "image") is { } ti ? Attr(ti, "source") : null,
			};
			if (Kid(tile, "animation") is { } anim)
				info.Animation = Kids(anim, "frame").Select(f => new AnimationFrame(Int(f, "tileid", 0), Int(f, "duration", 100))).ToList();
			if (Kid(tile, "objectgroup") is { } og)
				info.Collision = Kids(og, "object").Select(XObject).ToList();
			set.Tiles[Int(tile, "id", 0)] = info;
		}
		return set;
	}

	static TLayer XLayer(XmlElement e)
	{
		var l = new TLayer
		{
			Kind = e.Name switch { "layer" => "tilelayer", "objectgroup" => "objectgroup", "imagelayer" => "imagelayer", _ => "group" },
			Name = Attr(e, "name") ?? "Layer", Visible = Bool(e, "visible", true), Locked = Bool(e, "locked", false), Opacity = Float(e, "opacity", 1),
			OffsetX = (int)Math.Round(Float(e, "offsetx", 0)), OffsetY = (int)Math.Round(Float(e, "offsety", 0)),
			ParallaxX = Float(e, "parallaxx", 1), ParallaxY = Float(e, "parallaxy", 1), Tint = Attr(e, "tintcolor"),
			Props = XProps(e), Width = Int(e, "width", 0), Height = Int(e, "height", 0),
			RepeatX = Bool(e, "repeatx", false), RepeatY = Bool(e, "repeaty", false), DrawOrder = Attr(e, "draworder") ?? "topdown",
			Image = Kid(e, "image") is { } img ? Attr(img, "source") : null,
		};
		if (Kid(e, "data") is { } data)
		{
			string? encoding = Attr(data, "encoding"), compression = Attr(data, "compression");
			uint[] Decode(XmlElement d) => encoding switch
			{
				"csv" => d.InnerText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => uint.Parse(v, CultureInfo.InvariantCulture)).ToArray(),
				"base64" => Base64(d.InnerText.Trim(), compression),
				_ => Kids(d, "tile").Select(t => (uint)(long.TryParse(Attr(t, "gid"), out var g) ? g : 0)).ToArray(),
			};
			var chunks = Kids(data, "chunk").ToList();
			if (chunks.Count > 0)
				l.Chunks.AddRange(chunks.Select(c => (Int(c, "x", 0), Int(c, "y", 0), Int(c, "width", 0), Int(c, "height", 0), Decode(c))));
			else
				l.Data = Decode(data);
		}
		l.Objects = Kids(e, "object").Select(XObject).ToList();
		l.Children = XLayers(e);
		return l;
	}

	static TObject XObject(XmlElement o)
	{
		var obj = new TObject
		{
			Id = Int(o, "id", 0), Name = Attr(o, "name") ?? "", Class = Attr(o, "type") ?? Attr(o, "class") ?? "",
			X = Float(o, "x", 0), Y = Float(o, "y", 0), W = Float(o, "width", 0), H = Float(o, "height", 0), Rotation = Float(o, "rotation", 0),
			Gid = uint.TryParse(Attr(o, "gid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ? g : 0,
			Ellipse = Kid(o, "ellipse") != null, Point = Kid(o, "point") != null, Visible = Bool(o, "visible", true), Props = XProps(o),
		};
		static List<Vector2> Points(XmlElement e) => (Attr(e, "points") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(p => p.Split(',')).Where(p => p.Length == 2)
			.Select(p => new Vector2(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture))).ToList();
		if (Kid(o, "polygon") is { } poly)
			obj.Polygon = Points(poly);
		if (Kid(o, "polyline") is { } line)
			obj.Polyline = Points(line);
		if (Kid(o, "text") is { } t)
		{
			obj.Text = t.InnerText;
			obj.FontSize = Int(t, "pixelsize", 16);
			obj.Color = Attr(t, "color");
			obj.Bold = Bool(t, "bold", false);
			obj.HAlign = Attr(t, "halign");
		}
		return obj;
	}

	static List<TProp> XProps(XmlElement e) => Kid(e, "properties") is not { } props ? new()
		: Kids(props, "property").Select(p => new TProp
		{
			Name = Attr(p, "name") ?? "", Type = Attr(p, "type") ?? "string", PropertyType = Attr(p, "propertytype") ?? "",
			Value = Attr(p, "value") ?? p.InnerText,
		}).ToList();

	static uint[] Base64(string text, string? compression)
	{
		var bytes = System.Convert.FromBase64String(text.Trim());
		if (compression is "zlib" or "gzip")
		{
			using var input = new MemoryStream(bytes);
			using Stream z = compression == "zlib" ? new ZLibStream(input, CompressionMode.Decompress) : new GZipStream(input, CompressionMode.Decompress);
			using var output = new MemoryStream();
			z.CopyTo(output);
			bytes = output.ToArray();
		}
		else if (compression is { Length: > 0 })
			throw new InvalidDataException($"Tile data compressed with {compression} can't be read: save the map with zlib, gzip or CSV in Tiled.");
		var cells = new uint[bytes.Length / 4];
		for (int i = 0; i < cells.Length; i++)
			cells[i] = BitConverter.ToUInt32(bytes, i * 4);
		return cells;
	}

	// ---------------------------------------------------------------- into a map and the project

	/// <summary>Tiled's #AARRGGBB (or #RRGGBB) as a colour.</summary>
	static Rgba? Color(string? text)
	{
		if (string.IsNullOrEmpty(text))
			return null;
		var s = text.TrimStart('#');
		try
		{
			return s.Length == 8 ? Rgba.Parse($"#{s[2..]}{s[..2]}") : Rgba.Parse("#" + s);
		}
		catch (FormatException)
		{
			return null;
		}
	}

	static PropertyBag Bag(List<TProp> props)
	{
		var bag = new PropertyBag();
		foreach (var p in props)
		{
			var prop = new Property { Name = p.Name };
			switch (p.Type)
			{
				case "int":
					prop.Type = PropertyType.Int;
					break;
				case "float":
					prop.Type = PropertyType.Float;
					break;
				case "bool":
					prop.Type = PropertyType.Bool;
					break;
				case "color":
					prop.Type = PropertyType.Color;
					p.Value = Color(p.Value)?.ToHex() ?? "#ffffff";
					break;
				case "file":
					prop.Type = PropertyType.File;
					break;
				case "object":
					prop.Type = PropertyType.Object;
					break;
				case "class":
					// a class property's members come as JSON; kept as text
					prop.Type = PropertyType.String;
					break;
				default:
					prop.Type = p.PropertyType.Length > 0 ? PropertyType.Enum : PropertyType.String;
					prop.TypeName = p.PropertyType;
					break;
			}
			prop.Value = Property.Normalize(prop.Type, p.Value);
			if (bag.Find(prop.Name) == null)
				bag.Add(prop);
		}
		return bag;
	}

	/// <summary>Copies an image next to the imported file into the project (once); its project path.</summary>
	static string? CopyImage(string relative, ImportContext ctx, Dictionary<string, string> copied)
	{
		if (copied.TryGetValue(relative, out var done))
			return done;
		if (ctx.ReadFile?.Invoke(relative) is not { } bytes)
		{
			ctx.Warnings.Add($"image {relative} not found");
			return null;
		}
		var name = System.IO.Path.GetFileName(relative);
		var path = $"art/imported/{name}";
		for (int i = 2; ctx.Files.Any(f => f.Path == path) || ctx.Project.Tilesets.Any(t => t.Image == path); i++)
			path = $"art/imported/{System.IO.Path.GetFileNameWithoutExtension(name)}_{i}{System.IO.Path.GetExtension(name)}";
		ctx.AddFile(path, bytes);
		copied[relative] = path;
		return path;
	}

	static Tileset AddTileset(TTileset t, ImportContext ctx, Dictionary<string, string>? copied = null)
	{
		copied ??= new Dictionary<string, string>();
		var image = t.Image != null ? CopyImage(Join(t.Dir, t.Image), ctx, copied) : null;
		if (image == null && t.Image == null)
			ctx.Warnings.Add($"{t.Name} is an image collection: its tiles are placed as sprites where objects use them");
		// the same tileset imported before: use it
		if (image != null && ctx.Project.Tilesets.FirstOrDefault(s => s.Name == t.Name && s.TileWidth == t.TileWidth && s.TileHeight == t.TileHeight
		        && ctx.Files.All(f => f.Path != image)) is { } existing)
			return existing;
		var set = new Tileset
		{
			Id = Project.MakeId(t.Name, ctx.Project.Tilesets.Select(s => s.Id)),
			Name = t.Name, Image = image ?? "", TileWidth = t.TileWidth, TileHeight = t.TileHeight, Margin = t.Margin, Spacing = t.Spacing,
		};
		foreach (var (id, tile) in t.Tiles)
		{
			if (tile.Class.Length > 0 || Math.Abs(tile.Probability - 1) > 1e-6 || tile.Props.Count > 0)
				set.TileInfos[id] = new TileInfo { Class = tile.Class, Probability = tile.Probability, Properties = Bag(tile.Props) };
			if (tile.Animation.Count > 0)
			{
				var anim = new TileAnimation();
				anim.Frames.AddRange(tile.Animation);
				set.Animations[id] = anim;
			}
			if (CollisionOf(tile.Collision) is { Blocks: true } c)
				set.Collisions[id] = c;
		}
		if (image != null)
			ctx.Project.Tilesets.Add(set);
		return set;
	}

	/// <summary>A tile's Tiled collision objects as shapes: boxes, ellipses (their circle) and polygons.</summary>
	static Collision CollisionOf(List<TObject> objects)
	{
		var shapes = new List<TileShape>();
		foreach (var o in objects)
		{
			if (o.Polygon is { Count: >= 3 } poly)
				shapes.Add(TileShape.Polygon(poly.Select(p => new Vector2(o.X + p.X, o.Y + p.Y)).ToList()));
			else if (o.W > 0 && o.H > 0 && o.Polyline == null && !o.Point)
				shapes.Add(new TileShape(o.Ellipse ? ShapeKind.Circle : ShapeKind.Box, o.X, o.Y, o.W, o.H));
		}
		return Collision.Of(shapes);
	}

	const uint FlipH = 0x80000000, FlipV = 0x40000000, FlipDiag = 0x20000000, Rotated120 = 0x10000000, GidMask = 0x0FFFFFFF;

	static MapDocument Convert(TMap t, string name, ImportContext ctx)
	{
		if (t.TileWidth != t.TileHeight)
			ctx.Warnings.Add($"tiles are {t.TileWidth} × {t.TileHeight}: cells are {t.TileWidth} square");
		// infinite maps: just the part with tiles
		int ox = 0, oy = 0, w = t.Width, h = t.Height;
		if (t.Infinite)
		{
			var chunks = Flatten(t.Layers).SelectMany(l => l.Chunks).ToList();
			if (chunks.Count > 0)
			{
				ox = chunks.Min(c => c.x);
				oy = chunks.Min(c => c.y);
				w = chunks.Max(c => c.x + c.w) - ox;
				h = chunks.Max(c => c.y + c.h) - oy;
			}
			ctx.Warnings.Add("an infinite map: cut to the area with tiles");
		}
		var doc = new MapDocument(Math.Max(1, w), Math.Max(1, h))
		{
			Name = name, TileSize = Math.Max(1, t.TileWidth), Background = Color(t.Background), Properties = Bag(t.Props),
		};
		var copied = new Dictionary<string, string>();
		var sets = t.Tilesets.OrderBy(s => s.FirstGid).Select(s => (s, set: AddTileset(s, ctx, copied))).ToList();
		(TTileset src, Tileset set, int id)? Resolve(uint gid)
		{
			gid &= GidMask;
			if (gid == 0)
				return null;
			for (int i = sets.Count - 1; i >= 0; i--)
				if (gid >= sets[i].s.FirstGid)
					return (sets[i].s, sets[i].set, (int)(gid - sets[i].s.FirstGid));
			return null;
		}
		int skipped = 0, maxId = 0;

		void AddLayers(List<TLayer> layers, GroupLayer? parent)
		{
			foreach (var l in layers)
			{
				Layer? layer = l.Kind switch
				{
					"tilelayer" => TileLayerOf(l),
					"objectgroup" => ObjectLayerOf(l),
					"imagelayer" => ImageLayerOf(l),
					"group" => new GroupLayer(),
					_ => null,
				};
				if (layer == null)
					continue;
				layer.Name = l.Name;
				layer.Visible = l.Visible;
				layer.Locked = l.Locked;
				layer.Opacity = Math.Clamp(l.Opacity, 0, 1);
				layer.OffsetX = l.OffsetX;
				layer.OffsetY = l.OffsetY;
				layer.ParallaxX = l.ParallaxX;
				layer.ParallaxY = l.ParallaxY;
				layer.Tint = Color(l.Tint);
				layer.Properties = Bag(l.Props);
				layer.Parent = parent;
				if (layer is GroupLayer g)
					AddLayers(l.Children, g); // a group's layers come before it
				doc.Layers.Add(layer);
			}
		}

		TileLayer TileLayerOf(TLayer l)
		{
			var layer = doc.NewTileLayer(l.Name);
			void Put(int x, int y, uint gid)
			{
				if (Resolve(gid) is not var (_, set, id) || !doc.TryCellIndex(x - ox, y - oy, out int i))
					return;
				if (set.Image.Length == 0)
				{
					skipped++;
					return;
				}
				layer.Cells[i] = TileLayer.Make(layer.LocalIndex(set.Id), id, (gid & FlipH) != 0, (gid & FlipV) != 0, (gid & FlipDiag) != 0);
			}
			for (int i = 0; i < l.Data.Length; i++)
				Put(i % Math.Max(1, l.Width > 0 ? l.Width : t.Width), i / Math.Max(1, l.Width > 0 ? l.Width : t.Width), l.Data[i]);
			foreach (var (cx, cy, cw, _, data) in l.Chunks)
				for (int i = 0; i < data.Length; i++)
					Put(cx + i % Math.Max(1, cw), cy + i / Math.Max(1, cw), data[i]);
			return layer;
		}

		ObjectLayer ObjectLayerOf(TLayer l)
		{
			var layer = new ObjectLayer { DrawOrder = l.DrawOrder == "index" ? DrawOrder.Manual : DrawOrder.YSort };
			foreach (var o in l.Objects)
			{
				var obj = new MapObject
				{
					Id = o.Id, Name = o.Name, Class = o.Class, X = o.X - ox * doc.TileSize, Y = o.Y - oy * doc.TileSize,
					Rotation = o.Rotation, Properties = Bag(o.Props),
				};
				maxId = Math.Max(maxId, o.Id);
				if (o.Gid != 0 && Resolve(o.Gid) is var (src, set, id))
				{
					// Tiled stands tile objects on their bottom-left corner, TileSharp on the bottom middle
					var (mx, my) = Editing.ObjectEditing.FromLocal(new MapObject { Kind = ObjectKind.Tile, Rotation = o.Rotation }, o.W / 2, 0);
					obj.X += (float)mx;
					obj.Y += (float)my;
					obj.Flip = (o.Gid & FlipH) != 0;
					obj.Width = o.W;
					obj.Height = o.H;
					if (set.Image.Length > 0)
					{
						obj.Kind = ObjectKind.Tile;
						obj.Tileset = set.Id;
						obj.Tile = id;
					}
					else if (src.Tiles.TryGetValue(id, out var tile) && tile.Image != null && CopyImage(Join(src.Dir, tile.Image), ctx, copied) is { } sprite)
					{
						obj.Kind = ObjectKind.Sprite;
						obj.Sprite = sprite;
					}
					else
					{
						skipped++;
						continue;
					}
				}
				else if (o.Point)
					obj.Kind = ObjectKind.Point;
				else if (o.Polygon is { Count: >= 3 } poly)
				{
					obj.Kind = ObjectKind.Polygon;
					obj.Points = poly;
				}
				else if (o.Polyline is { Count: >= 2 } line)
				{
					obj.Kind = ObjectKind.Polyline;
					obj.Points = line;
				}
				else if (o.Text != null)
				{
					obj.Kind = ObjectKind.Text;
					obj.Text = o.Text;
					obj.Width = Math.Max(1, o.W);
					obj.Height = Math.Max(1, o.H);
					obj.FontSize = Math.Clamp(o.FontSize, 4, 200);
					obj.TextColor = Color(o.Color) ?? new Rgba(0, 0, 0);
					obj.Bold = o.Bold;
					obj.Align = o.HAlign switch { "center" => TextAlign.Center, "right" => TextAlign.Right, _ => TextAlign.Left };
				}
				else if (o.Ellipse && Math.Abs(o.W - o.H) < 0.01 && o.W > 0 && o.Rotation == 0)
				{
					// Tiled has no circles: a round ellipse is one, by its centre
					obj.Kind = ObjectKind.Circle;
					obj.Radius = o.W / 2;
					obj.X += o.W / 2;
					obj.Y += o.H / 2;
				}
				else if (o.Ellipse)
				{
					obj.Kind = ObjectKind.Ellipse;
					obj.Width = Math.Max(1, o.W);
					obj.Height = Math.Max(1, o.H);
				}
				else if (o.W > 0 || o.H > 0)
				{
					obj.Kind = ObjectKind.Rect;
					obj.Width = Math.Max(1, o.W);
					obj.Height = Math.Max(1, o.H);
				}
				else
					obj.Kind = ObjectKind.Point;
				layer.Objects.Add(obj);
			}
			return layer;
		}

		ImageLayer ImageLayerOf(TLayer l) => new()
		{
			Image = l.Image != null ? CopyImage(l.Image, ctx, copied) : null,
			RepeatX = l.RepeatX,
			RepeatY = l.RepeatY,
		};

		AddLayers(t.Layers, null);
		// ids Tiled gave twice, or none: fresh ones
		var seen = new HashSet<int>();
		foreach (var o in doc.AllObjects)
			if (o.Id <= 0 || !seen.Add(o.Id))
			{
				o.Id = ++maxId;
				seen.Add(o.Id);
			}
		doc.NextObjectId = maxId + 1;
		if (skipped > 0)
			ctx.Warnings.Add($"{skipped} tiles from image collections were left out");
		return doc;
	}

	static IEnumerable<TLayer> Flatten(IEnumerable<TLayer> layers) => layers.SelectMany(l => new[] { l }.Concat(Flatten(l.Children)));
}

/// <summary>File › Import Map… for Tiled maps.</summary>
internal sealed class TiledImporter : IMapImporter
{
	public string Id => "tiled";
	public string DisplayName => "Tiled map";
	public IReadOnlyList<string> Extensions => ["tmx", "tmj", "json"];
	public MapDocument Import(byte[] data, string fileName, ImportContext ctx) => TiledImport.Import(data, fileName, ctx);
}
