using System.Text.Json;

namespace TileSharp.Core.Model;

public enum CollisionKind
{
	/// <summary>Walkable.</summary>
	None,
	/// <summary>The whole tile (or sprite frame) blocks.</summary>
	Solid,
	/// <summary>A rectangle inside it blocks.</summary>
	Box,
	/// <summary>A circle inside it blocks (the largest circle centred in the rectangle).</summary>
	Circle,
	/// <summary>The whole tile is walkable even if what's below blocks: bridges and docks over water.</summary>
	Walkable,
	/// <summary>Several shapes block: boxes, circles and polygons (<see cref="Collision.Parts"/>).</summary>
	Shapes,
}

public enum ShapeKind { Box, Circle, Polygon }

/// <summary>
/// One shape of a tile's or sprite's collision, in its pixels: a box, the circle in a box, or a polygon (its points,
/// with the box being their bounds).
/// </summary>
public readonly record struct TileShape(ShapeKind Kind, float X, float Y, float W, float H, System.Numerics.Vector2[]? Points = null)
{
	public static TileShape Polygon(IReadOnlyList<System.Numerics.Vector2> points)
	{
		float x0 = points.Min(p => p.X), y0 = points.Min(p => p.Y);
		return new TileShape(ShapeKind.Polygon, x0, y0, points.Max(p => p.X) - x0, points.Max(p => p.Y) - y0, points.ToArray());
	}

	/// <summary>The outline as points: a box's corners, a polygon's points, a circle's as many as it needs to look round.</summary>
	public IReadOnlyList<System.Numerics.Vector2> Outline(int circleSegments = 24)
	{
		switch (Kind)
		{
			case ShapeKind.Polygon:
				return Points ?? [];
			case ShapeKind.Circle:
			{
				float r = Math.Min(W, H) / 2, cx = X + W / 2, cy = Y + H / 2;
				return Enumerable.Range(0, circleSegments)
					.Select(i => new System.Numerics.Vector2(cx + r * MathF.Cos(i * MathF.Tau / circleSegments), cy + r * MathF.Sin(i * MathF.Tau / circleSegments)))
					.ToArray();
			}
			default:
				return [new(X, Y), new(X + W, Y), new(X + W, Y + H), new(X, Y + H)];
		}
	}

	/// <summary>Whether a point (in the tile's pixels) is in it.</summary>
	public bool Contains(float px, float py) => Kind switch
	{
		ShapeKind.Circle => (px - X - W / 2) * (px - X - W / 2) + (py - Y - H / 2) * (py - Y - H / 2) <= Math.Min(W, H) * Math.Min(W, H) / 4,
		ShapeKind.Polygon => Points != null && Editing.ObjectEditing.Inside(Points, px, py),
		_ => px >= X && px < X + W && py >= Y && py < Y + H,
	};

	internal void Write(Utf8JsonWriter w)
	{
		w.WriteStartObject();
		w.WriteString("kind", Kind.ToString().ToLowerInvariant());
		if (Kind == ShapeKind.Polygon && Points != null)
		{
			w.WriteStartArray("points");
			foreach (var p in Points)
			{
				w.WriteStartArray();
				w.WriteNumberValue(MathF.Round(p.X, 2));
				w.WriteNumberValue(MathF.Round(p.Y, 2));
				w.WriteEndArray();
			}
			w.WriteEndArray();
		}
		else
		{
			w.WriteStartArray("rect");
			foreach (var v in new[] { X, Y, W, H })
				w.WriteNumberValue(MathF.Round(v, 2));
			w.WriteEndArray();
		}
		w.WriteEndObject();
	}

	internal static TileShape? Read(JsonElement e)
	{
		var kind = Enum.TryParse<ShapeKind>(Json.Str(e, "kind"), true, out var k) ? k : ShapeKind.Box;
		if (kind == ShapeKind.Polygon)
		{
			var pts = Json.Array(e, "points").Where(p => p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2)
				.Select(p => new System.Numerics.Vector2(p[0].GetSingle(), p[1].GetSingle())).ToList();
			return pts.Count >= 3 ? Polygon(pts) : null;
		}
		var r = Json.Array(e, "rect").Select(v => v.GetSingle()).ToArray();
		return r.Length == 4 ? new TileShape(kind, r[0], r[1], r[2], r[3]) : null;
	}
}

/// <summary>
/// What part of a tile or sprite blocks movement. The rectangle is in the image's pixels, relative to the
/// tile's (or sprite frame's) top-left; for a circle it's the square the circle fills.
/// </summary>
public readonly record struct Collision(CollisionKind Kind, float X = 0, float Y = 0, float W = 0, float H = 0, TileShape[]? Shapes = null)
{
	public static readonly Collision None = new(CollisionKind.None);
	public static readonly Collision Solid = new(CollisionKind.Solid);

	/// <summary>Several shapes (a single one stays a plain box or circle).</summary>
	public static Collision Of(IReadOnlyList<TileShape> shapes) => shapes.Count switch
	{
		0 => None,
		1 when shapes[0].Kind == ShapeKind.Box => new Collision(CollisionKind.Box, shapes[0].X, shapes[0].Y, shapes[0].W, shapes[0].H),
		1 when shapes[0].Kind == ShapeKind.Circle => new Collision(CollisionKind.Circle, shapes[0].X, shapes[0].Y, shapes[0].W, shapes[0].H),
		_ => new Collision(CollisionKind.Shapes, Shapes: shapes.ToArray()),
	};

	public bool Blocks => Kind == CollisionKind.Solid || (Kind is CollisionKind.Box or CollisionKind.Circle && W > 0 && H > 0)
	                      || (Kind == CollisionKind.Shapes && Shapes is { Length: > 0 });

	/// <summary>Makes what's under it walkable.</summary>
	public bool Clears => Kind == CollisionKind.Walkable;

	/// <summary>The shapes that block (or clear), for a tile or frame of the given size.</summary>
	public IReadOnlyList<TileShape> Parts(int width, int height) => Kind switch
	{
		CollisionKind.Solid or CollisionKind.Walkable => [new TileShape(ShapeKind.Box, 0, 0, width, height)],
		CollisionKind.Box => [new TileShape(ShapeKind.Box, X, Y, W, H)],
		CollisionKind.Circle => [new TileShape(ShapeKind.Circle, X, Y, W, H)],
		CollisionKind.Shapes => Shapes ?? [],
		_ => [],
	};

	/// <summary>The rectangle it covers, for a tile or frame of the given size (all of it when solid or walkable).</summary>
	public (float x, float y, float w, float h) Area(int width, int height)
	{
		if (Kind is CollisionKind.Solid or CollisionKind.Walkable)
			return (0, 0, width, height);
		if (Kind != CollisionKind.Shapes)
			return (X, Y, W, H);
		var parts = Parts(width, height);
		if (parts.Count == 0)
			return (0, 0, 0, 0);
		float x0 = parts.Min(p => p.X), y0 = parts.Min(p => p.Y);
		return (x0, y0, parts.Max(p => p.X + p.W) - x0, parts.Max(p => p.Y + p.H) - y0);
	}

	/// <summary>Circle centre and radius (relative to the tile or frame).</summary>
	public (float cx, float cy, float r) CircleShape => (X + W / 2, Y + H / 2, Math.Min(W, H) / 2);

	/// <summary>The bottom of a sprite (a third of its height, the middle half of its width): trunks, posts, feet.</summary>
	public static Collision Footprint(int width, int height)
	{
		float h = MathF.Max(2, MathF.Round(height / 3f)), w = MathF.Max(2, MathF.Round(width / 2f));
		return new Collision(CollisionKind.Box, MathF.Round((width - w) / 2), height - h, w, h);
	}

	public string Describe => Kind switch
	{
		CollisionKind.None => "walkable",
		CollisionKind.Solid => "solid",
		CollisionKind.Walkable => "walkable over what's below",
		CollisionKind.Box => $"box {W:0} × {H:0}",
		CollisionKind.Shapes => Shapes is { Length: 1 } one ? $"{one[0].Kind.ToString().ToLowerInvariant()}" : $"{Shapes?.Length ?? 0} shapes",
		_ => $"circle ⌀{Math.Min(W, H):0}",
	};

	internal void Write(Utf8JsonWriter w)
	{
		w.WriteStartObject();
		w.WriteString("kind", Kind.ToString().ToLowerInvariant());
		if (Kind is CollisionKind.Box or CollisionKind.Circle)
		{
			w.WriteStartArray("rect");
			foreach (var v in new[] { X, Y, W, H })
				w.WriteNumberValue(MathF.Round(v, 2));
			w.WriteEndArray();
		}
		if (Kind == CollisionKind.Shapes)
		{
			w.WriteStartArray("shapes");
			foreach (var shape in Shapes ?? [])
				shape.Write(w);
			w.WriteEndArray();
		}
		w.WriteEndObject();
	}

	internal static Collision Read(JsonElement e)
	{
		var kind = Enum.TryParse<CollisionKind>(Json.Str(e, "kind"), true, out var k) ? k : CollisionKind.None;
		if (kind == CollisionKind.Shapes)
			return Of(Json.Array(e, "shapes").Select(TileShape.Read).OfType<TileShape>().ToList());
		var r = Json.Array(e, "rect").Select(v => v.GetSingle()).ToArray();
		return r.Length == 4 ? new Collision(kind, r[0], r[1], r[2], r[3]) : new Collision(kind);
	}
}
