using System.Text;
using System.Text.Json;
using TileSharp.Core.Model;

namespace TileSharp.Core.Collisions;

/// <summary>
/// The collision export, meant to be read by a game:
/// <code>
/// { "format": "tilesharp-collision", "version": 1, "map": "village",
///   "cellSize": 16, "resolution": 2, "step": 8, "width": 80, "height": 60, "wrap": [true, true],
///   "rects":  [[x, y, w, h], ...],                 // world pixels; everything that blocks, merged
///   "shapes": [{ "kind": "box", "x", "y", "w", "h", "sprite": "art/props/tree.png" },
///              { "kind": "circle", "cx", "cy", "r", "sprite": "..." }],   // exact sprite shapes (also in rects)
///   "grid":   ["0011...", ...] }                   // optional: one string per row, '1' = blocked
/// </code>
/// </summary>
public static class CollisionExport
{
	public const string Format = "tilesharp-collision";

	public static byte[] Write(MapDocument map, CollisionMap cm, bool includeGrid)
	{
		using var ms = new MemoryStream();
		using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteNumber("version", 1);
			w.WriteString("map", map.Id);
			w.WriteNumber("cellSize", cm.CellSize);
			w.WriteNumber("resolution", cm.Resolution);
			w.WriteNumber("step", cm.Step);
			w.WriteNumber("width", cm.Width);
			w.WriteNumber("height", cm.Height);
			w.WriteStartArray("wrap");
			w.WriteBooleanValue(map.WrapX);
			w.WriteBooleanValue(map.WrapY);
			w.WriteEndArray();
			w.WriteStartArray("rects");
			foreach (var (x, y, rw, rh) in cm.WorldRects())
			{
				w.WriteStartArray();
				w.WriteNumberValue(x);
				w.WriteNumberValue(y);
				w.WriteNumberValue(rw);
				w.WriteNumberValue(rh);
				w.WriteEndArray();
			}
			w.WriteEndArray();
			w.WriteStartArray("shapes");
			foreach (var s in cm.Shapes)
			{
				w.WriteStartObject();
				if (s.Points is { } points)
				{
					w.WriteString("kind", "polygon");
					w.WriteStartArray("points");
					for (int i = 0; i + 1 < points.Length; i += 2)
					{
						w.WriteStartArray();
						w.WriteNumberValue(MathF.Round(points[i], 2));
						w.WriteNumberValue(MathF.Round(points[i + 1], 2));
						w.WriteEndArray();
					}
					w.WriteEndArray();
				}
				else if (s.IsCircle)
				{
					w.WriteString("kind", "circle");
					w.WriteNumber("cx", MathF.Round(s.CenterX, 2));
					w.WriteNumber("cy", MathF.Round(s.CenterY, 2));
					w.WriteNumber("r", MathF.Round(s.Radius, 2));
				}
				else
				{
					w.WriteString("kind", "box");
					w.WriteNumber("x", MathF.Round(s.X, 2));
					w.WriteNumber("y", MathF.Round(s.Y, 2));
					w.WriteNumber("w", MathF.Round(s.W, 2));
					w.WriteNumber("h", MathF.Round(s.H, 2));
				}
				w.WriteString("sprite", s.Source);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			if (includeGrid)
			{
				w.WriteStartArray("grid");
				var row = new StringBuilder(cm.Width);
				for (int y = 0; y < cm.Height; y++)
				{
					row.Clear();
					for (int x = 0; x < cm.Width; x++)
						row.Append(cm.Solid[y * cm.Width + x] ? '1' : '0');
					w.WriteStringValue(row.ToString());
				}
				w.WriteEndArray();
			}
			w.WriteEndObject();
		}
		return ms.ToArray();
	}
}
