using System.Text.Json;
using TileSharp.Core.Imaging;

namespace TileSharp.Core.Model;

/// <summary>Where a surface layer's image goes.</summary>
public enum SurfaceLayout
{
	/// <summary>Repeated like a texture, at world coordinates (seamless across cells and wrapping maps).</summary>
	Repeat,
	/// <summary>Strewn: copies of the image at random places (sparkles, bubbles, flowers), each at its own point in its animation.</summary>
	Scatter,
}

/// <summary>
/// One layer of a <see cref="Surface"/>: an image you draw (still or animated), where it shows (a range of distances
/// from the terrain's edge), how it's laid out and whether it moves. Layers are drawn bottom to top.
/// </summary>
public sealed class SurfaceLayer
{
	/// <summary>Distances (px) that mean "as far as it goes": the whole inside, or the whole outside.</summary>
	public const int Far = 999;

	public string Name { get; set; } = "Layer";
	/// <summary>Project-relative image; animated when it has a sidecar.</summary>
	public string? Image { get; set; }
	public SurfaceLayout Layout { get; set; } = SurfaceLayout.Repeat;
	/// <summary>
	/// Shown where the distance from the terrain's edge (px) is between these: 0 is the edge, positive inside,
	/// negative outside (e.g. foam on the beach). Within a cell distances reach about half a cell.
	/// </summary>
	public int From { get; set; }
	public int To { get; set; } = Far;
	/// <summary>Drift in pixels per second (Repeat).</summary>
	public float SpeedX { get; set; }
	public float SpeedY { get; set; }
	/// <summary>Scatter: the chance (0..1) that a spot holds a copy.</summary>
	public float Density { get; set; } = 0.15f;
	public float Opacity { get; set; } = 1;
	public bool Visible { get; set; } = true;

	public SurfaceLayer Clone() => (SurfaceLayer)MemberwiseClone();
}

/// <summary>
/// A look you build yourself for terrains: water, lava, swaying grass... A stack of layers, each an image you draw
/// in the pixel editor (animated ones play), placed by distance from the terrain's edge, repeated or strewn, still
/// or drifting. Terrains that use a surface are drawn with it, in the terrain's own edge shape. Each surface is its
/// own file (<see cref="SurfaceFile"/>).
/// </summary>
public sealed class Surface
{
	public string Id { get; set; } = "surface";
	public string Name { get; set; } = "Surface";
	/// <summary>Its file, project-relative; null until saved as one.</summary>
	public string? Path { get; set; }
	/// <summary>Bottom to top.</summary>
	public List<SurfaceLayer> Layers { get; } = new();
	/// <summary>Palette swatch and the colour used where nothing is drawn yet (overviews).</summary>
	public Rgba Color { get; set; } = new(90, 120, 160);

	public IEnumerable<string> Images => Layers.Select(l => l.Image).OfType<string>().Distinct();

	public void CopyFrom(Surface other)
	{
		Name = other.Name;
		Color = other.Color;
		Layers.Clear();
		Layers.AddRange(other.Layers.Select(l => l.Clone()));
	}

	public Surface Clone()
	{
		var c = new Surface { Id = Id };
		c.CopyFrom(this);
		return c;
	}
}

public static class SurfaceFile
{
	public const string Extension = ".tssurface";
	public const string Format = "tilesharp-surface";
	/// <summary>Where new surfaces (and their images) go.</summary>
	public const string Folder = "surfaces";

	public static byte[] Write(Surface s)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			w.WriteString("id", s.Id);
			w.WriteString("name", s.Name);
			w.WriteString("color", s.Color.ToHex());
			w.WriteStartArray("layers");
			foreach (var l in s.Layers)
			{
				w.WriteStartObject();
				w.WriteString("name", l.Name);
				if (l.Image != null)
					w.WriteString("image", l.Image);
				w.WriteString("layout", l.Layout.ToString().ToLowerInvariant());
				w.WriteNumber("from", l.From);
				w.WriteNumber("to", l.To);
				if (l.SpeedX != 0 || l.SpeedY != 0)
				{
					w.WriteNumber("speedX", MathF.Round(l.SpeedX, 2));
					w.WriteNumber("speedY", MathF.Round(l.SpeedY, 2));
				}
				if (l.Layout == SurfaceLayout.Scatter)
					w.WriteNumber("density", MathF.Round(l.Density, 3));
				if (l.Opacity < 1)
					w.WriteNumber("opacity", MathF.Round(l.Opacity, 3));
				if (!l.Visible)
					w.WriteBoolean("visible", false);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return ms.ToArray();
	}

	public static Surface Read(byte[] json, string? path = null)
	{
		using var jd = JsonDocument.Parse(json);
		var r = jd.RootElement;
		if (Json.Str(r, "format") is { } f && f != Format)
			throw new InvalidDataException($"Not a TileSharp surface (format '{f}')");
		var s = new Surface
		{
			Id = Json.Str(r, "id") ?? "surface",
			Name = Json.Str(r, "name") ?? "Surface",
			Color = Json.Color(r, "color") ?? new Rgba(90, 120, 160),
			Path = path,
		};
		foreach (var l in Json.Array(r, "layers"))
			s.Layers.Add(new SurfaceLayer
			{
				Name = Json.Str(l, "name") ?? "Layer",
				Image = Json.Str(l, "image"),
				Layout = Enum.TryParse<SurfaceLayout>(Json.Str(l, "layout"), true, out var layout) ? layout : SurfaceLayout.Repeat,
				From = Json.Int(l, "from", 0),
				To = Json.Int(l, "to", SurfaceLayer.Far),
				SpeedX = Json.Float(l, "speedX", 0),
				SpeedY = Json.Float(l, "speedY", 0),
				Density = Json.Float(l, "density", 0.15f),
				Opacity = Json.Float(l, "opacity", 1),
				Visible = Json.Bool(l, "visible", true),
			});
		return s;
	}

	/// <summary>A free path for a surface's own file: surfaces/{name}.tssurface.</summary>
	public static string DefaultPath(Surface s, IEnumerable<string> taken)
	{
		var stems = taken.Where(p => p.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase))
			.Select(p => System.IO.Path.GetFileNameWithoutExtension(p).ToLowerInvariant());
		return $"{Folder}/{Project.MakeId(s.Name, stems)}{Extension}";
	}
}
