using System.Text.Json;

namespace TileSharp.Core.Model;

/// <summary>
/// An animated image's frames and timing, kept next to it: <c>water.png</c> has <c>water.anim.json</c>. Moving,
/// copying or deleting the image in TileSharp takes the sidecar along; other tools just ignore it.
/// </summary>
public static class AnimationFile
{
	public const string Extension = ".anim.json";
	public const string Format = "tilesharp-animation";

	/// <summary>The sidecar of an image: art/water.png → art/water.anim.json.</summary>
	public static string PathFor(string imagePath) =>
		(imagePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? imagePath[..^4] : imagePath) + Extension;

	/// <summary>The image a sidecar belongs to: art/water.anim.json → art/water.png.</summary>
	public static string ImageFor(string sidecarPath) => sidecarPath[..^Extension.Length] + ".png";

	public static byte[] Write(SpriteSheet sheet)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			w.WriteNumber("frameWidth", sheet.FrameWidth);
			w.WriteNumber("frameHeight", sheet.FrameHeight);
			w.WriteStartArray("durations");
			foreach (var d in sheet.Durations)
				w.WriteNumberValue(d);
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	public static SpriteSheet Read(byte[] json, string imagePath)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp animation (format '{f}')");
		return new SpriteSheet
		{
			Path = imagePath,
			FrameWidth = Math.Max(1, Json.Int(r, "frameWidth", 16)),
			FrameHeight = Math.Max(1, Json.Int(r, "frameHeight", 16)),
			Durations = Json.Array(r, "durations").Select(d => Math.Max(1, d.GetInt32())).ToList(),
			InOwnFile = true,
		};
	}
}
