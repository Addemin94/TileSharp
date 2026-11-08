using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Core.Rendering;

namespace TileSharp.Core.Export;

/// <summary>
/// Tiled's other formats, made from the same map as the <c>.tmj</c> export so they hold exactly the same: TMX (XML) for
/// tools and engines that read only that, and Lua tables (what Tiled's Lua export writes, read by LÖVE's STI).
/// </summary>
public static class TiledFormats
{
	static string Num(JsonElement v) => v.GetRawText();

	static string Value(JsonElement v) => v.ValueKind switch
	{
		JsonValueKind.String => v.GetString() ?? "",
		JsonValueKind.True => "true",
		JsonValueKind.False => "false",
		_ => Num(v),
	};

	// ---------------------------------------------------------------- TMX

	/// <summary>A Tiled JSON map (<see cref="TiledExport"/>'s) as TMX.</summary>
	public static byte[] ToTmx(byte[] tmj)
	{
		using var doc = JsonDocument.Parse(tmj);
		var r = doc.RootElement;
		using var ms = new MemoryStream();
		using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
		{
			w.WriteStartDocument();
			w.WriteStartElement("map");
			Attrs(w, r, "version", "tiledversion", "orientation", "renderorder", "width", "height", "tilewidth", "tileheight", "infinite",
				"backgroundcolor", "parallaxoriginx", "parallaxoriginy", "nextlayerid", "nextobjectid");
			Properties(w, r);
			foreach (var t in Array(r, "tilesets"))
				Tileset(w, t);
			Layers(w, r);
			w.WriteEndElement();
			w.WriteEndDocument();
		}
		return ms.ToArray();
	}

	static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
		e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

	/// <summary>Copies the listed values as attributes (bools as 0/1, as TMX has them).</summary>
	static void Attrs(XmlWriter w, JsonElement e, params string[] names)
	{
		foreach (var n in names)
			if (e.TryGetProperty(n, out var v) && v.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null))
				w.WriteAttributeString(n, v.ValueKind switch { JsonValueKind.True => "1", JsonValueKind.False => "0", _ => Value(v) });
	}

	static void Properties(XmlWriter w, JsonElement e)
	{
		var props = Array(e, "properties").ToList();
		if (props.Count == 0)
			return;
		w.WriteStartElement("properties");
		foreach (var p in props)
		{
			w.WriteStartElement("property");
			Attrs(w, p, "name", "type", "propertytype");
			if (p.TryGetProperty("value", out var v))
			{
				if (v.ValueKind == JsonValueKind.Object)
				{
					// a class: its members nested
					w.WriteStartElement("properties");
					foreach (var m in v.EnumerateObject())
					{
						w.WriteStartElement("property");
						w.WriteAttributeString("name", m.Name);
						w.WriteAttributeString("value", Value(m.Value));
						w.WriteEndElement();
					}
					w.WriteEndElement();
				}
				else if (v.ValueKind == JsonValueKind.String && (v.GetString() ?? "").Contains('\n'))
					w.WriteString(v.GetString());
				else
					w.WriteAttributeString("value", Value(v));
			}
			w.WriteEndElement();
		}
		w.WriteEndElement();
	}

	static void Tileset(XmlWriter w, JsonElement t)
	{
		w.WriteStartElement("tileset");
		Attrs(w, t, "firstgid", "name", "tilewidth", "tileheight", "spacing", "margin", "tilecount", "columns");
		Properties(w, t);
		if (t.TryGetProperty("image", out var image))
		{
			w.WriteStartElement("image");
			w.WriteAttributeString("source", image.GetString());
			if (t.TryGetProperty("imagewidth", out var iw))
				w.WriteAttributeString("width", Value(iw));
			if (t.TryGetProperty("imageheight", out var ih))
				w.WriteAttributeString("height", Value(ih));
			w.WriteEndElement();
		}
		foreach (var tile in Array(t, "tiles"))
		{
			w.WriteStartElement("tile");
			Attrs(w, tile, "id", "type", "probability", "x", "y", "width", "height");
			Properties(w, tile);
			if (tile.TryGetProperty("image", out var img))
			{
				w.WriteStartElement("image");
				w.WriteAttributeString("source", img.GetString());
				if (tile.TryGetProperty("imagewidth", out var iw))
					w.WriteAttributeString("width", Value(iw));
				if (tile.TryGetProperty("imageheight", out var ih))
					w.WriteAttributeString("height", Value(ih));
				w.WriteEndElement();
			}
			if (tile.TryGetProperty("objectgroup", out var og))
			{
				w.WriteStartElement("objectgroup");
				Attrs(w, og, "draworder");
				foreach (var o in Array(og, "objects"))
					Object(w, o);
				w.WriteEndElement();
			}
			var frames = Array(tile, "animation").ToList();
			if (frames.Count > 0)
			{
				w.WriteStartElement("animation");
				foreach (var f in frames)
				{
					w.WriteStartElement("frame");
					Attrs(w, f, "tileid", "duration");
					w.WriteEndElement();
				}
				w.WriteEndElement();
			}
			w.WriteEndElement();
		}
		w.WriteEndElement();
	}

	static void Layers(XmlWriter w, JsonElement parent)
	{
		foreach (var l in Array(parent, "layers"))
		{
			string type = l.TryGetProperty("type", out var t) ? t.GetString() ?? "tilelayer" : "tilelayer";
			w.WriteStartElement(type switch { "tilelayer" => "layer", "objectgroup" => "objectgroup", "imagelayer" => "imagelayer", _ => "group" });
			Attrs(w, l, "id", "name", "class", "x", "y", "width", "height", "opacity", "visible", "locked", "tintcolor", "offsetx", "offsety",
				"parallaxx", "parallaxy", "draworder", "repeatx", "repeaty");
			Properties(w, l);
			switch (type)
			{
				case "tilelayer":
				{
					var data = Array(l, "data").Select(v => v.GetUInt32()).ToList();
					int width = l.TryGetProperty("width", out var wv) ? wv.GetInt32() : 1;
					w.WriteStartElement("data");
					w.WriteAttributeString("encoding", "csv");
					var csv = new StringBuilder("\n");
					for (int i = 0; i < data.Count; i++)
					{
						csv.Append(data[i].ToString(CultureInfo.InvariantCulture));
						if (i < data.Count - 1)
							csv.Append(',');
						if ((i + 1) % Math.Max(1, width) == 0)
							csv.Append('\n');
					}
					w.WriteString(csv.ToString());
					w.WriteEndElement();
					break;
				}
				case "objectgroup":
					foreach (var o in Array(l, "objects"))
						Object(w, o);
					break;
				case "imagelayer" when l.TryGetProperty("image", out var image):
					w.WriteStartElement("image");
					w.WriteAttributeString("source", image.GetString());
					if (l.TryGetProperty("imagewidth", out var iw))
						w.WriteAttributeString("width", Value(iw));
					if (l.TryGetProperty("imageheight", out var ih))
						w.WriteAttributeString("height", Value(ih));
					w.WriteEndElement();
					break;
				case "group":
					Layers(w, l);
					break;
			}
			w.WriteEndElement();
		}
	}

	static void Object(XmlWriter w, JsonElement o)
	{
		w.WriteStartElement("object");
		Attrs(w, o, "id", "name", "type", "x", "y", "width", "height", "rotation", "gid", "visible");
		Properties(w, o);
		if (o.TryGetProperty("ellipse", out var e) && e.ValueKind == JsonValueKind.True)
			w.WriteElementString("ellipse", "");
		if (o.TryGetProperty("point", out var p) && p.ValueKind == JsonValueKind.True)
			w.WriteElementString("point", "");
		foreach (var kind in new[] { "polygon", "polyline" })
			if (o.TryGetProperty(kind, out var pts))
			{
				w.WriteStartElement(kind);
				w.WriteAttributeString("points", string.Join(" ", pts.EnumerateArray().Select(pt => $"{Value(pt.GetProperty("x"))},{Value(pt.GetProperty("y"))}")));
				w.WriteEndElement();
			}
		if (o.TryGetProperty("text", out var text))
		{
			w.WriteStartElement("text");
			Attrs(w, text, "pixelsize", "color", "halign", "valign", "wrap");
			if (text.TryGetProperty("bold", out var bold) && bold.ValueKind == JsonValueKind.True)
				w.WriteAttributeString("bold", "1");
			w.WriteString(text.TryGetProperty("text", out var t) ? t.GetString() : "");
			w.WriteEndElement();
		}
		w.WriteEndElement();
	}

	// ---------------------------------------------------------------- Lua

	/// <summary>A Tiled JSON map as the Lua table Tiled's Lua export writes (<c>return { ... }</c>).</summary>
	public static byte[] ToLua(byte[] tmj)
	{
		using var doc = JsonDocument.Parse(tmj);
		var sb = new StringBuilder("return ");
		Lua(sb, doc.RootElement, 0);
		sb.Append('\n');
		return Encoding.UTF8.GetBytes(sb.ToString());
	}

	static void Lua(StringBuilder sb, JsonElement v, int depth)
	{
		string pad = new(' ', (depth + 1) * 2), end = new(' ', depth * 2);
		switch (v.ValueKind)
		{
			case JsonValueKind.Object:
				sb.Append("{\n");
				foreach (var p in v.EnumerateObject())
				{
					sb.Append(pad).Append(LuaKey(p.Name)).Append(" = ");
					Lua(sb, p.Value, depth + 1);
					sb.Append(",\n");
				}
				sb.Append(end).Append('}');
				break;
			case JsonValueKind.Array:
				// tile data: numbers on long lines, like Tiled
				var items = v.EnumerateArray().ToList();
				if (items.Count > 0 && items.All(i => i.ValueKind == JsonValueKind.Number))
				{
					sb.Append("{ ").Append(string.Join(", ", items.Select(Num))).Append(" }");
					break;
				}
				sb.Append("{\n");
				foreach (var i in items)
				{
					sb.Append(pad);
					Lua(sb, i, depth + 1);
					sb.Append(",\n");
				}
				sb.Append(end).Append('}');
				break;
			case JsonValueKind.String:
				sb.Append('"').Append((v.GetString() ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n")).Append('"');
				break;
			case JsonValueKind.True:
				sb.Append("true");
				break;
			case JsonValueKind.False:
				sb.Append("false");
				break;
			case JsonValueKind.Null:
				sb.Append("nil");
				break;
			default:
				sb.Append(Num(v));
				break;
		}
	}

	static string LuaKey(string name) =>
		name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_')
			? name
			: $"[\"{name.Replace("\"", "\\\"")}\"]";
}

/// <summary>Each tile and terrain layer as a CSV grid, one file per layer, for games that read plain grids.</summary>
public static class CsvExport
{
	/// <summary>
	/// <c>{stem}.{layer}.csv</c> next to <paramref name="path"/>: tile layers hold gids as in the JSON and Tiled exports
	/// (0 empty, flip bits on top), terrain layers their terrain per cell (1 = the set's first, 0 none; corner sets give
	/// each cell its top-left corner).
	/// </summary>
	public static IEnumerable<ExportFile> Write(string path, MapDocument map, Project project, IMapAssets assets)
	{
		var dir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
		var stem = System.IO.Path.GetFileNameWithoutExtension(path);
		var gids = Exporter.GlobalTilesets(map, project, ProjectAssets.For(assets, project));
		var taken = new List<string>();
		foreach (var layer in map.Layers)
		{
			Func<int, int, string>? cell = layer switch
			{
				TileLayer tl => (x, y) => gids.Gid(tl, map.GetTile(tl, x, y)).ToString(CultureInfo.InvariantCulture),
				TerrainLayer t => (x, y) => map.GetCorner(t, x, y).ToString(CultureInfo.InvariantCulture),
				_ => null,
			};
			if (cell == null)
				continue;
			var id = Project.MakeId(layer.Name, taken);
			taken.Add(id);
			var sb = new StringBuilder();
			for (int y = 0; y < map.Height; y++)
			{
				for (int x = 0; x < map.Width; x++)
				{
					if (x > 0)
						sb.Append(',');
					sb.Append(cell(x, y));
				}
				sb.Append('\n');
			}
			yield return new ExportFile($"{dir}{stem}.{id}.csv", Encoding.UTF8.GetBytes(sb.ToString()));
		}
	}
}

internal sealed class TmxExporter : IExporter
{
	public string Id => "tmx";
	public string DisplayName => "Tiled map (.tmx)";
	public string Description => "Tiled's XML map, the same as the .tmj export";
	public string DefaultPath => "export/tiled/{map}.tmx";

	public IEnumerable<ExportFile> Export(ExportContext ctx)
	{
		var files = TiledExport.Write(ctx.Path, ctx.Map, ctx.Project, ctx.Assets, ctx.Renderer).ToList();
		files[0] = new ExportFile(ctx.Path, TiledFormats.ToTmx(files[0].Data));
		return files;
	}
}

internal sealed class LuaExporter : IExporter
{
	public string Id => "lua";
	public string DisplayName => "Lua (Tiled's)";
	public string Description => "the map as a Lua table, as Tiled writes it (LÖVE's STI reads it)";
	public string DefaultPath => "export/{map}.lua";

	public IEnumerable<ExportFile> Export(ExportContext ctx)
	{
		var files = TiledExport.Write(ctx.Path, ctx.Map, ctx.Project, ctx.Assets, ctx.Renderer).ToList();
		files[0] = new ExportFile(ctx.Path, TiledFormats.ToLua(files[0].Data));
		return files;
	}
}

internal sealed class CsvExporter : IExporter
{
	public string Id => "csv";
	public string DisplayName => "CSV grids";
	public string Description => "a CSV file per tile or terrain layer";
	public string DefaultPath => "export/{map}.csv";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => CsvExport.Write(ctx.Path, ctx.Map, ctx.Project, ctx.Assets);
}
