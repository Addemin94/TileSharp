using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>A reference picture behind an image in the pixel editor: the copy it's drawn from, how strong, and where.</summary>
public sealed class PixelReference
{
	/// <summary>The copy of the picture, a file name in <see cref="PixelReferenceFile.Folder"/>.</summary>
	public string File { get; set; } = "";
	/// <summary>The picture's own file name, shown in the editor.</summary>
	public string Name { get; set; } = "";
	/// <summary>How strongly it shows, in percent.</summary>
	public float Opacity { get; set; } = 50;
	public bool Show { get; set; } = true;
	/// <summary>Its size in percent of the fitted size (100: fitted to the image), round its centre.</summary>
	public float Scale { get; set; } = 100;
	/// <summary>How far it's moved from its fitted place, in image pixels.</summary>
	public float X { get; set; }
	public float Y { get; set; }
}

/// <summary>
/// The pixel editor's reference pictures, per image: copies of the pictures and one index, in a dot folder of the
/// project so asset lists and pickers never see them.
/// </summary>
public static class PixelReferenceFile
{
	public const string Folder = ".tilesharp/references";
	public const string IndexPath = Folder + "/references.json";
	public const string Format = "tilesharp-references";

	public static byte[] Write(IReadOnlyDictionary<string, PixelReference> references)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			w.WriteStartArray("images");
			foreach (var (image, r) in references.OrderBy(kv => kv.Key, StringComparer.Ordinal))
			{
				w.WriteStartObject();
				w.WriteString("image", image);
				w.WriteString("file", r.File);
				w.WriteString("name", r.Name);
				w.WriteNumber("opacity", r.Opacity);
				w.WriteNumber("scale", r.Scale);
				w.WriteBoolean("show", r.Show);
				w.WriteNumber("x", r.X);
				w.WriteNumber("y", r.Y);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	public static Dictionary<string, PixelReference> Read(byte[] json)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp reference index (format '{f}')");
		var references = new Dictionary<string, PixelReference>();
		foreach (var e in Json.Array(r, "images"))
			if (Json.Str(e, "image") is { Length: > 0 } image && Json.Str(e, "file") is { Length: > 0 } file)
				references[image] = new PixelReference
				{
					File = file,
					Name = Json.Str(e, "name") ?? file,
					Opacity = Json.Float(e, "opacity", 50),
					Scale = Json.Float(e, "scale", 100),
					Show = Json.Bool(e, "show", true),
					X = Json.Float(e, "x", 0),
					Y = Json.Float(e, "y", 0),
				};
		return references;
	}
}
