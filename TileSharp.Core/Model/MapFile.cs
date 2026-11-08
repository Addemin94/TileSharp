using TileSharp.Core.Imaging;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>
/// Reads and writes TileSharp map documents (*.tsmap, JSON). Written by hand with
/// Utf8JsonWriter/JsonDocument so it is trim-safe in the browser build.
/// Version 1 files (single terrain grid, props, landmarks, start) are migrated on load.
/// </summary>
public static class MapFile
{
	public const string Extension = ".tsmap";
	public const string Format = "tilesharp-map";
	public const int Version = 2;

	public static byte[] Write(MapDocument doc)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", Version);
			w.WriteString("id", doc.Id);
			w.WriteString("name", doc.Name);
			w.WriteNumber("width", doc.Width);
			w.WriteNumber("height", doc.Height);
			w.WriteNumber("tileSize", doc.TileSize);
			w.WriteBoolean("wrapX", doc.WrapX);
			w.WriteBoolean("wrapY", doc.WrapY);
			if (doc.Background is { } bg)
				w.WriteString("background", bg.ToHex());
			w.WriteNumber("nextObjectId", doc.NextObjectId);
			doc.Properties.WriteTyped(w, "properties");

			WriteLayers(w, doc, null);
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	/// <summary>The layers of a group (or the top level), bottom first, groups with theirs nested in "layers".</summary>
	static void WriteLayers(Utf8JsonWriter w, MapDocument doc, GroupLayer? parent)
	{
		w.WriteStartArray("layers");
		foreach (var layer in doc.ChildrenOf(parent))
			WriteLayer(w, doc, layer);
		w.WriteEndArray();
	}

	/// <summary>Offset, parallax and tint, when they aren't the defaults (shared with the exports).</summary>
	internal static void WriteLook(Utf8JsonWriter w, Layer layer)
	{
		if (layer.OffsetX != 0 || layer.OffsetY != 0)
		{
			w.WriteNumber("offsetX", layer.OffsetX);
			w.WriteNumber("offsetY", layer.OffsetY);
		}
		if (layer.ParallaxX != 1 || layer.ParallaxY != 1)
		{
			w.WriteNumber("parallaxX", MathF.Round(layer.ParallaxX, 3));
			w.WriteNumber("parallaxY", MathF.Round(layer.ParallaxY, 3));
		}
		if (layer.Tint is { } tint)
			w.WriteString("tintColor", tint.ToHex());
	}

	static void WriteLayer(Utf8JsonWriter w, MapDocument doc, Layer layer)
	{
		// a layer whose plugin isn't installed goes back exactly as it came
		if (layer is Plugins.UnknownLayer unknown)
		{
			w.WriteRawValue(unknown.RawJson);
			return;
		}
		w.WriteStartObject();
		w.WriteString("type", layer.TypeName);
		w.WriteString("name", layer.Name);
		w.WriteBoolean("visible", layer.Visible);
		w.WriteBoolean("locked", layer.Locked);
		w.WriteNumber("opacity", MathF.Round(layer.Opacity, 3));
		WriteLook(w, layer);
		layer.Properties.WriteTyped(w, "properties");
		Plugins.Registry.For(layer).Write(w, layer);
		if (layer is GroupLayer g)
			WriteLayers(w, doc, g);
		w.WriteEndObject();
	}

	internal static void WriteObject(Utf8JsonWriter w, MapObject o)
	{
		w.WriteStartObject();
		w.WriteNumber("id", o.Id);
		if (o.Name.Length > 0)
			w.WriteString("name", o.Name);
		w.WriteString("kind", o.Kind.ToString().ToLowerInvariant());
		w.WriteNumber("x", MathF.Round(o.X, 2));
		w.WriteNumber("y", MathF.Round(o.Y, 2));
		if (o.Class.Length > 0)
			w.WriteString("class", o.Class);
		if (o.Rotation != 0 && o.CanRotate)
			w.WriteNumber("rotation", MathF.Round(o.Rotation, 2));
		switch (o.Kind)
		{
			case ObjectKind.Sprite:
				w.WriteString("sprite", o.Sprite ?? "");
				if (o.Flip)
					w.WriteBoolean("flip", true);
				break;
			case ObjectKind.Tile:
				w.WriteString("tileset", o.Tileset ?? "");
				w.WriteNumber("tile", o.Tile);
				if (o.TilesWide != 1 || o.TilesHigh != 1)
				{
					w.WriteNumber("tilesWide", o.TilesWide);
					w.WriteNumber("tilesHigh", o.TilesHigh);
				}
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				if (o.Flip)
					w.WriteBoolean("flip", true);
				break;
			case ObjectKind.Circle:
				w.WriteNumber("radius", MathF.Round(o.Radius, 2));
				break;
			case ObjectKind.Rect or ObjectKind.Ellipse:
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				break;
			case ObjectKind.Text:
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
				w.WriteString("text", o.Text);
				w.WriteNumber("fontSize", o.FontSize);
				w.WriteString("color", o.TextColor.ToHex());
				if (o.Bold)
					w.WriteBoolean("bold", true);
				if (o.Align != TextAlign.Left)
					w.WriteString("align", o.Align.ToString().ToLowerInvariant());
				break;
			case ObjectKind.Polygon or ObjectKind.Polyline:
				WritePoints(w, o);
				break;
		}
		if (o.Properties.Count > 0)
			o.Properties.WriteTyped(w, "properties");
		if (o.Template != null)
		{
			w.WriteString("template", o.Template);
			w.WriteStartArray("overrides");
			foreach (var f in o.Overrides.Order())
				w.WriteStringValue(f);
			w.WriteEndArray();
		}
		w.WriteEndObject();
	}

	/// <summary>Reads a "layers" array into the map, a group's layers before the group.</summary>
	static void ReadLayers(JsonElement e, MapDocument doc, GroupLayer? parent)
	{
		foreach (var l in Json.Array(e, "layers"))
		{
			var type = Json.Str(l, "type") ?? "";
			Layer layer = Plugins.Registry.LayerType(type) is { } layerType
				? layerType.Read(l, doc)
				: new Plugins.UnknownLayer(type, l.GetRawText());
			layer.Name = Json.Str(l, "name") ?? "Layer";
			layer.Visible = Json.Bool(l, "visible", true);
			layer.Locked = Json.Bool(l, "locked", false);
			layer.Opacity = Math.Clamp(Json.Float(l, "opacity", 1f), 0f, 1f);
			layer.OffsetX = Json.Int(l, "offsetX", 0);
			layer.OffsetY = Json.Int(l, "offsetY", 0);
			layer.ParallaxX = Json.Float(l, "parallaxX", 1f);
			layer.ParallaxY = Json.Float(l, "parallaxY", 1f);
			layer.Tint = Json.Color(l, "tintColor");
			layer.Properties = PropertyBag.ReadTyped(l, "properties");
			layer.Parent = parent;
			if (layer is GroupLayer g)
				ReadLayers(l, doc, g);
			doc.Layers.Add(layer);
		}
	}

	/// <summary>Reads a map (version-1 maps are migrated into a throwaway project).</summary>
	public static MapDocument Read(byte[] json) => Read(json, new Project(), out _);

	/// <summary>
	/// Reads a map. Version-1 maps carried their own terrains: those become a terrain set in
	/// <paramref name="project"/> (and their sprite folder a sprite library), which sets
	/// <paramref name="projectChanged"/> so the caller can save the project.
	/// </summary>
	public static MapDocument Read(byte[] json, Project project, out bool projectChanged)
	{
		projectChanged = false;
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp map (format '{f}')");
		int version = Json.Int(r, "version", 1);
		if (version > Version)
			throw new InvalidDataException($"Map was saved by a newer TileSharp (version {version})");
		if (version == 1)
			return ReadV1(r, project, out projectChanged);

		var doc = new MapDocument(r.GetProperty("width").GetInt32(), r.GetProperty("height").GetInt32(),
			Json.Bool(r, "wrapX", false), Json.Bool(r, "wrapY", false))
		{
			Id = Json.Str(r, "id") ?? "map",
			Name = Json.Str(r, "name") ?? "Untitled",
			TileSize = Json.Int(r, "tileSize", 16),
			Background = Json.Color(r, "background"),
			NextObjectId = Json.Int(r, "nextObjectId", 1),
			Properties = PropertyBag.ReadTyped(r, "properties"),
		};
		ReadLayers(r, doc, null);
		// guard against hand-edited files with clashing ids
		int maxId = doc.AllObjects.Select(o => o.Id).DefaultIfEmpty(0).Max();
		doc.NextObjectId = Math.Max(doc.NextObjectId, maxId + 1);
		return doc;
	}

	/// <summary>"points": [[x, y], ...] relative to the object's position.</summary>
	internal static void WritePoints(Utf8JsonWriter w, MapObject o)
	{
		w.WriteStartArray("points");
		foreach (var p in o.Points)
		{
			w.WriteStartArray();
			w.WriteNumberValue(MathF.Round(p.X, 2));
			w.WriteNumberValue(MathF.Round(p.Y, 2));
			w.WriteEndArray();
		}
		w.WriteEndArray();
	}

	static List<System.Numerics.Vector2> ReadPoints(JsonElement o)
	{
		var list = new List<System.Numerics.Vector2>();
		if (o.TryGetProperty("points", out var pts) && pts.ValueKind == JsonValueKind.Array)
			foreach (var p in pts.EnumerateArray())
				if (p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2)
					list.Add(new System.Numerics.Vector2(p[0].GetSingle(), p[1].GetSingle()));
		return list;
	}

	internal static MapObject ReadObject(JsonElement o) => new()
	{
		Id = Json.Int(o, "id", 0),
		Name = Json.Str(o, "name") ?? "",
		Kind = Enum.TryParse<ObjectKind>(Json.Str(o, "kind"), true, out var k) ? k : ObjectKind.Point,
		Sprite = Json.Str(o, "sprite"),
		X = Json.Float(o, "x", 0),
		Y = Json.Float(o, "y", 0),
		Flip = Json.Bool(o, "flip", false),
		Radius = Json.Float(o, "radius", 32),
		Width = Json.Float(o, "width", 32),
		Height = Json.Float(o, "height", 32),
		Class = Json.Str(o, "class") ?? "",
		Rotation = Json.Float(o, "rotation", 0),
		Tileset = Json.Str(o, "tileset"),
		Tile = Json.Int(o, "tile", 0),
		TilesWide = Math.Max(1, Json.Int(o, "tilesWide", 1)),
		TilesHigh = Math.Max(1, Json.Int(o, "tilesHigh", 1)),
		Text = Json.Str(o, "text") ?? "",
		FontSize = Math.Clamp(Json.Int(o, "fontSize", 12), 4, 200),
		TextColor = Json.Color(o, "color") ?? new Rgba(255, 255, 255),
		Bold = Json.Bool(o, "bold", false),
		Align = Enum.TryParse<TextAlign>(Json.Str(o, "align"), true, out var align) ? align : TextAlign.Left,
		Points = ReadPoints(o),
		Properties = PropertyBag.ReadTyped(o, "properties"),
		Template = Json.Str(o, "template"),
		Overrides = Json.Array(o, "overrides").Select(f => f.GetString() ?? "").Where(f => f.Length > 0).ToHashSet(),
	};

	/// <summary>
	/// Version 1: one corner grid whose terrains lived in the map, terrain 0 usually being
	/// "transparent" (showing a background picture), plus props, landmarks and a start point.
	/// Becomes: background image layer, terrain layer, "Props" sprite layer, "Markers" layer.
	/// </summary>
	static MapDocument ReadV1(JsonElement r, Project project, out bool projectChanged)
	{
		projectChanged = false;
		bool both = Json.Bool(r, "wrap", true); // the oldest files had one flag for both axes
		var doc = new MapDocument(r.GetProperty("width").GetInt32(), r.GetProperty("height").GetInt32(),
			Json.Bool(r, "wrapX", both), Json.Bool(r, "wrapY", both))
		{
			Id = Json.Str(r, "id") ?? "map",
			Name = Json.Str(r, "name") ?? "Untitled",
			TileSize = Json.Int(r, "tileSize", 16),
		};

		if (Json.Str(r, "background") is { } background)
			doc.Layers.Add(new ImageLayer { Name = "Background", Image = background, RepeatX = true, RepeatY = true });

		// terrains: a transparent terrain 0 becomes "nothing painted"; everything else joins the set
		var terrains = Json.Array(r, "terrains").ToList();
		bool transparentBase = terrains.Count > 0 && Json.Str(terrains[0], "style") == "transparent";
		var setId = doc.Id + "_terrain";
		if (project.TerrainSet(setId) == null)
		{
			var set = new TerrainSet { Id = setId, Name = doc.Name };
			foreach (var t in terrains.Skip(transparentBase ? 1 : 0))
				set.Terrains.Add(Json.ReadTerrain(t));
			project.TerrainSets.Add(set);
			projectChanged = true;
		}
		var layer = doc.NewTerrainLayer("Terrain", setId);
		if (Json.Str(r, "corners") is { } corners)
		{
			var old = Convert.FromBase64String(corners);
			if (old.Length == layer.Corners.Length)
				for (int i = 0; i < old.Length; i++)
					layer.Corners[i] = transparentBase ? old[i] : (byte)Math.Min(255, old[i] + 1);
		}
		doc.Layers.Add(layer);

		var spriteFolder = (Json.Str(r, "spriteFolder") ?? "sprites").TrimEnd('/');
		if (!project.SpriteLibraries.Any(s => s.Folder == spriteFolder))
		{
			var name = Path.GetFileName(spriteFolder);
			project.SpriteLibraries.Add(new SpriteLibrary
			{
				Id = Project.MakeId(name, project.SpriteLibraries.Select(s => s.Id)),
				Name = name,
				Folder = spriteFolder,
			});
			projectChanged = true;
		}
		var props = new ObjectLayer { Name = "Props" };
		foreach (var p in Json.Array(r, "props"))
		{
			var o = doc.NewObject(ObjectKind.Sprite, p[1].GetSingle(), p[2].GetSingle());
			o.Sprite = $"{spriteFolder}/{p[0].GetString()}.png";
			o.Flip = p.GetArrayLength() > 3 && p[3].GetInt32() == 1;
			props.Objects.Add(o);
		}
		doc.Layers.Add(props);

		var markers = new ObjectLayer { Name = "Markers" };
		foreach (var l in Json.Array(r, "landmarks"))
		{
			var o = doc.NewObject(ObjectKind.Circle, l.GetProperty("x").GetSingle(), l.GetProperty("y").GetSingle());
			o.Name = Json.Str(l, "name") ?? "Landmark";
			o.Radius = l.GetProperty("r").GetSingle();
			markers.Objects.Add(o);
		}
		if (r.TryGetProperty("start", out var start))
		{
			var o = doc.NewObject(ObjectKind.Point, start[0].GetSingle(), start[1].GetSingle());
			o.Name = "start";
			markers.Objects.Add(o);
		}
		doc.Layers.Add(markers);
		return doc;
	}

	internal static byte[] PackCells(uint[] cells)
	{
		var bytes = new byte[cells.Length * 4];
		for (int i = 0; i < cells.Length; i++)
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), cells[i]);
		return bytes;
	}

	internal static uint[] UnpackCells(byte[] bytes)
	{
		var cells = new uint[bytes.Length / 4];
		for (int i = 0; i < cells.Length; i++)
			cells[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
		return cells;
	}

	public static string ToText(MapDocument doc) => Encoding.UTF8.GetString(Write(doc));
}
