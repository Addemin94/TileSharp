using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

public static class ObjectEditing
{
	/// <summary>
	/// Topmost object under a world point, searching the given layers from top to bottom.
	/// Within a layer, shapes (drawn over sprites) win, then the sprite with the largest Y
	/// (sprites are drawn back to front by Y). Wraps on wrapping axes.
	/// </summary>
	/// <param name="tolerance">Pick distance in world pixels for points and shape outlines.</param>
	public static MapObject? HitTest(MapDocument doc, IEnumerable<ObjectLayer> layers, double worldX, double worldY,
		Func<string, (int w, int h)> spriteSize, double tolerance = 6, Func<MapObject, bool>? filter = null)
	{
		foreach (var layer in layers.Reverse())
		{
			MapObject? shape = null, sprite = null;
			foreach (var o in layer.Objects)
			{
				if ((filter != null && !filter(o)) || !Contains(doc, o, worldX, worldY, spriteSize, tolerance))
					continue;
				if (o.Kind == ObjectKind.Sprite)
				{
					if (sprite == null || o.Y >= sprite.Y)
						sprite = o;
				}
				else
					shape = o;
			}
			if ((shape ?? sprite) is { } hit)
				return hit;
		}
		return null;
	}

	/// <summary>The size an image object is drawn at: a sprite's frame, a tile object's own size.</summary>
	public static (double w, double h) ImageSize(MapObject o, Func<string, (int w, int h)> spriteSize) =>
		o.Kind == ObjectKind.Tile ? (o.Width, o.Height) : o.Sprite != null ? spriteSize(o.Sprite) : (16, 16);

	/// <summary>A world offset from the object's anchor, turned into the object's own (unrotated) frame.</summary>
	public static (double x, double y) ToLocal(MapObject o, double dx, double dy)
	{
		if (o.Rotation == 0 || !o.CanRotate)
			return (dx, dy);
		double a = -o.Rotation * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
		return (dx * cos - dy * sin, dx * sin + dy * cos);
	}

	/// <summary>A point of the object's own frame in world offsets from its anchor (turned by its rotation).</summary>
	public static (double x, double y) FromLocal(MapObject o, double lx, double ly)
	{
		if (o.Rotation == 0 || !o.CanRotate)
			return (lx, ly);
		double a = o.Rotation * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
		return (lx * cos - ly * sin, lx * sin + ly * cos);
	}

	/// <summary>The object's outline corners in its own frame (image objects stand on their bottom centre).</summary>
	public static IEnumerable<(double x, double y)> LocalCorners(MapObject o, Func<string, (int w, int h)> spriteSize)
	{
		switch (o.Kind)
		{
			case ObjectKind.Sprite or ObjectKind.Tile:
				var (w, h) = ImageSize(o, spriteSize);
				return [(-w / 2, -h), (w / 2, -h), (w / 2, 0), (-w / 2, 0)];
			case ObjectKind.Rect or ObjectKind.Ellipse or ObjectKind.Text:
				return [(0, 0), (o.Width, 0), (o.Width, o.Height), (0, o.Height)];
			case ObjectKind.Polygon or ObjectKind.Polyline:
				return o.Points.Select(p => ((double)p.X, (double)p.Y));
			case ObjectKind.Circle:
				return [(-o.Radius, -o.Radius), (o.Radius, o.Radius)];
			default:
				return [(-4, -4), (4, 4)];
		}
	}

	public static bool Contains(MapDocument doc, MapObject o, double worldX, double worldY,
		Func<string, (int w, int h)> spriteSize, double tolerance = 6)
	{
		var (dx, dy) = ToLocal(o, doc.DeltaX(worldX - o.X), doc.DeltaY(worldY - o.Y));
		switch (o.Kind)
		{
			case ObjectKind.Sprite or ObjectKind.Tile:
				var (w, h) = ImageSize(o, spriteSize);
				return dx >= -w / 2.0 && dx <= w / 2.0 && dy >= -h && dy <= 0;
			case ObjectKind.Ellipse:
			{
				double rx = o.Width / 2 + tolerance, ry = o.Height / 2 + tolerance, ex = dx - o.Width / 2, ey = dy - o.Height / 2;
				return rx > 0 && ry > 0 && ex * ex / (rx * rx) + ey * ey / (ry * ry) <= 1;
			}
			case ObjectKind.Point:
				return dx * dx + dy * dy <= tolerance * tolerance * 2;
			case ObjectKind.Circle:
				return Math.Sqrt(dx * dx + dy * dy) <= o.Radius + tolerance;
			case ObjectKind.Polygon:
				return Inside(o.Points, dx, dy) || NearPath(o.Points, dx, dy, tolerance, closed: true);
			case ObjectKind.Polyline:
				return NearPath(o.Points, dx, dy, tolerance, closed: false);
			default:
				return dx >= -tolerance && dy >= -tolerance && dx <= o.Width + tolerance && dy <= o.Height + tolerance;
		}
	}

	/// <summary>Even-odd point-in-polygon test (points relative to the object).</summary>
	public static bool Inside(IReadOnlyList<System.Numerics.Vector2> pts, double x, double y)
	{
		bool inside = false;
		for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
			if ((pts[i].Y > y) != (pts[j].Y > y) && x < (pts[j].X - pts[i].X) * (y - pts[i].Y) / (pts[j].Y - pts[i].Y) + pts[i].X)
				inside = !inside;
		return inside;
	}

	/// <summary>Whether (x, y) lies within <paramref name="tolerance"/> of the path's segments.</summary>
	public static bool NearPath(IReadOnlyList<System.Numerics.Vector2> pts, double x, double y, double tolerance, bool closed)
	{
		int n = pts.Count;
		if (n == 1)
			return Math.Abs(pts[0].X - x) <= tolerance && Math.Abs(pts[0].Y - y) <= tolerance;
		for (int i = 0; i < n - (closed ? 0 : 1); i++)
		{
			var a = pts[i];
			var b = pts[(i + 1) % n];
			if (SegmentDistance(a.X, a.Y, b.X, b.Y, x, y) <= tolerance)
				return true;
		}
		return false;
	}

	public static double SegmentDistance(double ax, double ay, double bx, double by, double px, double py)
	{
		double vx = bx - ax, vy = by - ay, len = vx * vx + vy * vy;
		double t = len == 0 ? 0 : Math.Clamp(((px - ax) * vx + (py - ay) * vy) / len, 0, 1);
		double dx = ax + t * vx - px, dy = ay + t * vy - py;
		return Math.Sqrt(dx * dx + dy * dy);
	}

	/// <summary>World-space bounds (left, top, width, height) of an object's visible shape, rotation included.</summary>
	public static (double x, double y, double w, double h) Bounds(MapObject o, Func<string, (int w, int h)> spriteSize)
	{
		var corners = LocalCorners(o, spriteSize).Select(c => o.Kind == ObjectKind.Circle ? c : FromLocal(o, c.x, c.y)).ToList();
		if (corners.Count == 0)
			return (o.X - 4, o.Y - 4, 8, 8);
		double x0 = corners.Min(c => c.x), y0 = corners.Min(c => c.y), x1 = corners.Max(c => c.x), y1 = corners.Max(c => c.y);
		return (o.X + x0, o.Y + y0, x1 - x0, y1 - y0);
	}

	/// <summary>Whether the object's shape touches a world rectangle (for selecting with a box).</summary>
	public static bool Touches(MapObject o, double x, double y, double w, double h, Func<string, (int w, int h)> spriteSize)
	{
		var (bx, by, bw, bh) = Bounds(o, spriteSize);
		return bx < x + w && bx + bw > x && by < y + h && by + bh > y;
	}
}

/// <summary>Runs several commands as one undo step.</summary>
public sealed class CompositeCommand(string name, IReadOnlyList<IEditCommand> commands) : IEditCommand
{
	public string Name => name;
	public IReadOnlyList<IEditCommand> Commands => commands;

	public void Do()
	{
		foreach (var c in commands)
			c.Do();
	}

	public void Undo()
	{
		for (int i = commands.Count - 1; i >= 0; i--)
			commands[i].Undo();
	}
}

/// <summary>A command that changes objects; lists the object states (positions, sizes) it touches, for redraws.</summary>
public interface IObjectCommand
{
	IEnumerable<MapObject> AffectedStates { get; }
}

public sealed class AddObjectCommand(ObjectLayer layer, MapObject obj, string name = "Add object") : IEditCommand, IObjectCommand
{
	public string Name => name;
	public IEnumerable<MapObject> AffectedStates => [obj];
	public void Do() => layer.Objects.Add(obj);
	public void Undo() => layer.Objects.Remove(obj);
}

/// <summary>Adds or removes several objects as one step (scatter strokes, sprite lines, erasing).</summary>
public sealed class ObjectBatchCommand : IEditCommand, IObjectCommand
{
	readonly ObjectLayer _layer;
	readonly List<MapObject> _objects;
	readonly bool _add;
	int[] _indices = [];

	public ObjectBatchCommand(ObjectLayer layer, IEnumerable<MapObject> objects, bool add, string name)
	{
		_layer = layer;
		_objects = objects.ToList();
		_add = add;
		Name = name;
	}

	public string Name { get; }
	public int Count => _objects.Count;
	public IEnumerable<MapObject> AffectedStates => _objects;

	public void Do()
	{
		if (_add)
			_layer.Objects.AddRange(_objects);
		else
			Remove();
	}

	public void Undo()
	{
		if (_add)
		{
			foreach (var o in _objects)
				_layer.Objects.Remove(o);
			return;
		}
		// put them back where they were, lowest index first
		for (int i = 0; i < _objects.Count; i++)
			_layer.Objects.Insert(Math.Clamp(_indices[i], 0, _layer.Objects.Count), _objects[i]);
	}

	void Remove()
	{
		var order = _objects.Select((o, i) => (o, index: _layer.Objects.IndexOf(o))).OrderBy(t => t.index).ToList();
		_objects.Clear();
		_objects.AddRange(order.Select(t => t.o));
		_indices = order.Select(t => t.index).ToArray();
		foreach (var o in _objects)
			_layer.Objects.Remove(o);
	}

	/// <summary>Builds a removal that is already applied (for Record): remembers where the objects were.</summary>
	public static ObjectBatchCommand Removed(ObjectLayer layer, IReadOnlyList<(MapObject o, int index)> removed, string name)
	{
		var sorted = removed.OrderBy(r => r.index).ToList();
		return new ObjectBatchCommand(layer, sorted.Select(r => r.o), add: false, name) { _indices = sorted.Select(r => r.index).ToArray() };
	}
}

public sealed class RemoveObjectCommand(ObjectLayer layer, MapObject obj) : IEditCommand, IObjectCommand
{
	int _index = -1;

	public IEnumerable<MapObject> AffectedStates => [obj];

	public string Name => $"Delete {obj.Label}";

	public void Do()
	{
		_index = layer.Objects.IndexOf(obj);
		layer.Objects.Remove(obj);
	}

	public void Undo() => layer.Objects.Insert(Math.Clamp(_index, 0, layer.Objects.Count), obj);
}

/// <summary>Records an object's state before and after an edit (move, resize, rename, properties...).</summary>
public sealed class ObjectEditCommand : IEditCommand, IObjectCommand
{
	readonly MapObject _obj, _before, _after;

	/// <param name="before">A clone taken before the edit; the object's current state is the "after".</param>
	public ObjectEditCommand(string name, MapObject obj, MapObject before)
	{
		Name = name;
		_obj = obj;
		_before = before;
		_after = obj.Clone();
	}

	public string Name { get; }
	public IEnumerable<MapObject> AffectedStates => [_before, _after];
	public bool ChangesAnything => SameState(_before, _after) == false;

	public void Do() => _obj.CopyFrom(_after);
	public void Undo() => _obj.CopyFrom(_before);

	static bool SameState(MapObject a, MapObject b) => a.SameAs(b);
}

/// <summary>Moves an object to another object layer (keeps its id).</summary>
public sealed class MoveObjectToLayerCommand(ObjectLayer from, ObjectLayer to, MapObject obj) : IEditCommand, IObjectCommand
{
	int _index;

	public IEnumerable<MapObject> AffectedStates => [obj];

	public string Name => $"Move {obj.Label} to {to.Name}";

	public void Do()
	{
		_index = from.Objects.IndexOf(obj);
		from.Objects.Remove(obj);
		to.Objects.Add(obj);
	}

	public void Undo()
	{
		to.Objects.Remove(obj);
		from.Objects.Insert(Math.Clamp(_index, 0, from.Objects.Count), obj);
	}
}

public sealed class AddLayerCommand(MapDocument doc, Layer layer, int index) : IEditCommand
{
	public string Name => $"Add layer {layer.Name}";
	public void Do() => doc.Layers.Insert(Math.Clamp(index, 0, doc.Layers.Count), layer);
	public void Undo() => doc.Layers.Remove(layer);
}

public sealed class RemoveLayerCommand(MapDocument doc, Layer layer) : IEditCommand
{
	int _index;

	public string Name => $"Delete layer {layer.Name}";

	public void Do()
	{
		_index = doc.Layers.IndexOf(layer);
		doc.Layers.Remove(layer);
	}

	public void Undo() => doc.Layers.Insert(Math.Clamp(_index, 0, doc.Layers.Count), layer);
}

public sealed class MoveLayerCommand(MapDocument doc, Layer layer, int newIndex) : IEditCommand
{
	int _oldIndex;

	public string Name => $"Move layer {layer.Name}";

	public void Do()
	{
		_oldIndex = doc.Layers.IndexOf(layer);
		doc.Layers.Remove(layer);
		doc.Layers.Insert(Math.Clamp(newIndex, 0, doc.Layers.Count), layer);
	}

	public void Undo()
	{
		doc.Layers.Remove(layer);
		doc.Layers.Insert(Math.Clamp(_oldIndex, 0, doc.Layers.Count), layer);
	}
}

/// <summary>
/// Any change to the layer list's order and groups (moving in and out of groups, grouping, ungrouping, deleting a
/// group with its layers): the order and every layer's group are kept from before and after, so undo is exact.
/// </summary>
public sealed class LayerTreeCommand : IEditCommand
{
	readonly MapDocument _doc;
	readonly (Layer layer, GroupLayer? parent)[] _before;
	(Layer layer, GroupLayer? parent)[] _after = [];
	readonly Action<MapDocument> _change;

	public string Name { get; }

	public LayerTreeCommand(MapDocument doc, string name, Action<MapDocument> change)
	{
		_doc = doc;
		Name = name;
		_change = change;
		_before = Snapshot();
	}

	(Layer, GroupLayer?)[] Snapshot() => _doc.Layers.Select(l => (l, l.Parent)).ToArray();

	/// <summary>Whether the change did anything (after <see cref="Do"/>).</summary>
	public bool Changed => !_before.SequenceEqual(_after);

	public void Do()
	{
		if (_after.Length == 0)
		{
			_change(_doc);
			_after = Snapshot();
		}
		else
			Apply(_after);
	}

	public void Undo() => Apply(_before);

	void Apply((Layer layer, GroupLayer? parent)[] state)
	{
		_doc.Layers.Clear();
		foreach (var (layer, parent) in state)
		{
			layer.Parent = parent;
			_doc.Layers.Add(layer);
		}
	}
}

/// <summary>Moving layers through the list and in and out of groups, as the Layers panel shows them (top first).</summary>
public static class LayerTree
{
	/// <summary>
	/// Moves a layer (with everything in it) one step up the Layers panel: past the layer above it, into an open group
	/// above it (at its bottom), or out of its group when it's the group's top layer. False when it can't go further.
	/// </summary>
	public static bool MoveUp(MapDocument doc, Layer layer)
	{
		var (s, e) = doc.BlockOf(layer);
		if (e + 1 >= doc.Layers.Count)
			return false;
		var above = doc.Layers[e + 1];
		if (above == layer.Parent)
		{
			// the group's top layer: out of the group, above it
			doc.Layers.RemoveAt(e + 1);
			doc.Layers.Insert(s, above);
			layer.Parent = above.Parent;
			return true;
		}
		// the sibling above (the bottom of its block is right above us)
		var sibling = above;
		while (sibling.Parent != layer.Parent && sibling.Parent != null)
			sibling = sibling.Parent;
		if (sibling is GroupLayer { Collapsed: false } open)
		{
			layer.Parent = open; // into the group, at the bottom
			return true;
		}
		var (ss, se) = doc.BlockOf(sibling);
		Swap(doc, (s, e), (ss, se));
		return true;
	}

	/// <summary>One step down the Layers panel: past the layer below, into an open group below (at its top), or out of its group.</summary>
	public static bool MoveDown(MapDocument doc, Layer layer)
	{
		var (s, e) = doc.BlockOf(layer);
		if (layer.Parent is { } parent)
		{
			var (ps, _) = doc.BlockOf(parent);
			if (s == ps)
			{
				// the group's bottom layer: out of the group, below it
				var block = doc.Layers.GetRange(s, e - s + 1);
				doc.Layers.RemoveRange(s, e - s + 1);
				var (gs, _) = doc.BlockOf(parent);
				doc.Layers.InsertRange(gs, block);
				layer.Parent = parent.Parent;
				return true;
			}
		}
		if (s == 0)
			return false;
		var below = doc.Layers[s - 1]; // a sibling: blocks end with their group
		if (below is GroupLayer { Collapsed: false } open)
		{
			// into the group, at the top
			var block = doc.Layers.GetRange(s, e - s + 1);
			doc.Layers.RemoveRange(s, e - s + 1);
			doc.Layers.InsertRange(doc.Layers.IndexOf(open), block);
			layer.Parent = open;
			return true;
		}
		Swap(doc, doc.BlockOf(below), (s, e));
		return true;
	}

	/// <summary>Swaps two neighbouring blocks (<paramref name="lower"/> right below <paramref name="upper"/>).</summary>
	static void Swap(MapDocument doc, (int s, int e) lower, (int s, int e) upper)
	{
		var a = doc.Layers.GetRange(lower.s, lower.e - lower.s + 1);
		var b = doc.Layers.GetRange(upper.s, upper.e - upper.s + 1);
		int start = Math.Min(lower.s, upper.s);
		doc.Layers.RemoveRange(start, a.Count + b.Count);
		if (lower.s < upper.s)
		{
			doc.Layers.InsertRange(start, b);
			doc.Layers.InsertRange(start + b.Count, a);
		}
		else
		{
			doc.Layers.InsertRange(start, a);
			doc.Layers.InsertRange(start + a.Count, b);
		}
	}

	/// <summary>Puts a layer (with what's in it) into a new group in its place.</summary>
	public static void Wrap(MapDocument doc, Layer layer, GroupLayer group)
	{
		var (_, e) = doc.BlockOf(layer);
		group.Parent = layer.Parent;
		layer.Parent = group;
		doc.Layers.Insert(e + 1, group);
	}

	/// <summary>Takes a group away, leaving its layers where they are, in the group's place.</summary>
	public static void Ungroup(MapDocument doc, GroupLayer group)
	{
		foreach (var l in doc.Layers.Where(l => l.Parent == group))
			l.Parent = group.Parent;
		doc.Layers.Remove(group);
	}

	/// <summary>Removes a layer and, for a group, everything in it.</summary>
	public static void Remove(MapDocument doc, Layer layer)
	{
		var (s, e) = doc.BlockOf(layer);
		doc.Layers.RemoveRange(s, e - s + 1);
	}
}

/// <summary>
/// Lets a command tell the editor which cells it changed (x, y, width, height in cells), so only
/// that part of the map is redrawn. Commands without it redraw everything.
/// </summary>
public interface IDirtyCells
{
	IEnumerable<(int x, int y, int w, int h)> DirtyCells { get; }
}

/// <summary>Lets a command say it changes nothing that is drawn (names, custom properties...).</summary>
public interface IAffectsRendering
{
	bool AffectsRendering { get; }
}

/// <summary>Undoable change of any value through a getter/setter pair.</summary>
public sealed class SetValueCommand<T>(string name, Func<T> get, Action<T> set, T value, bool affectsRendering = true)
	: IEditCommand, IAffectsRendering
{
	T _old = default!;

	public string Name => name;
	public bool AffectsRendering => affectsRendering;

	public void Do()
	{
		_old = get();
		set(value);
	}

	public void Undo() => set(_old);
}

public enum AlignMode { Left, Center, Right, Top, Middle, Bottom }

/// <summary>Arranging several objects at once: align, distribute, nudge, turn, flip, reorder.</summary>
public static class ObjectArrange
{
	/// <summary>
	/// Applies <paramref name="edit"/> to every object and returns the (already applied) undo step, or null when
	/// nothing changed. Record it.
	/// </summary>
	public static IEditCommand? EditAll(string name, IReadOnlyList<MapObject> objects, Action<MapObject> edit)
	{
		var steps = new List<IEditCommand>();
		foreach (var o in objects)
		{
			var before = o.Clone();
			edit(o);
			var cmd = new ObjectEditCommand(name, o, before);
			if (cmd.ChangesAnything)
				steps.Add(cmd);
		}
		return steps.Count == 0 ? null : new CompositeCommand(name, steps);
	}

	/// <summary>Lines the objects up with the outermost (or middle) edge of them all.</summary>
	public static IEditCommand? Align(IReadOnlyList<MapObject> objects, AlignMode mode, Func<string, (int w, int h)> spriteSize)
	{
		if (objects.Count < 2)
			return null;
		var bounds = objects.ToDictionary(o => o, o => ObjectEditing.Bounds(o, spriteSize));
		double left = bounds.Values.Min(b => b.x), right = bounds.Values.Max(b => b.x + b.w);
		double top = bounds.Values.Min(b => b.y), bottom = bounds.Values.Max(b => b.y + b.h);
		return EditAll($"Align {mode.ToString().ToLowerInvariant()}", objects, o =>
		{
			var b = bounds[o];
			double dx = mode switch
			{
				AlignMode.Left => left - b.x,
				AlignMode.Right => right - (b.x + b.w),
				AlignMode.Center => (left + right) / 2 - (b.x + b.w / 2),
				_ => 0,
			};
			double dy = mode switch
			{
				AlignMode.Top => top - b.y,
				AlignMode.Bottom => bottom - (b.y + b.h),
				AlignMode.Middle => (top + bottom) / 2 - (b.y + b.h / 2),
				_ => 0,
			};
			o.X = (float)Math.Round(o.X + dx);
			o.Y = (float)Math.Round(o.Y + dy);
		});
	}

	/// <summary>Spaces the objects evenly between the first and the last (by their centres), across or down.</summary>
	public static IEditCommand? Distribute(IReadOnlyList<MapObject> objects, bool horizontal, Func<string, (int w, int h)> spriteSize)
	{
		if (objects.Count < 3)
			return null;
		double Centre(MapObject o)
		{
			var b = ObjectEditing.Bounds(o, spriteSize);
			return horizontal ? b.x + b.w / 2 : b.y + b.h / 2;
		}
		var sorted = objects.OrderBy(Centre).ToList();
		double first = Centre(sorted[0]), last = Centre(sorted[^1]);
		var targets = sorted.Select((o, i) => (o, d: first + (last - first) * i / (sorted.Count - 1) - Centre(o))).ToDictionary(t => t.o, t => t.d);
		return EditAll(horizontal ? "Distribute across" : "Distribute down", sorted, o =>
		{
			if (horizontal)
				o.X = (float)Math.Round(o.X + targets[o]);
			else
				o.Y = (float)Math.Round(o.Y + targets[o]);
		});
	}

	public static IEditCommand? Nudge(IReadOnlyList<MapObject> objects, float dx, float dy) =>
		EditAll("Nudge", objects, o =>
		{
			o.X += dx;
			o.Y += dy;
		});
}

/// <summary>Raises or lowers objects within their layer (their drawing order when the layer is in manual order).</summary>
public sealed class ReorderObjectsCommand : IEditCommand, IObjectCommand
{
	readonly ObjectLayer _layer;
	readonly List<MapObject> _before, _after;

	/// <param name="how">"raise", "lower", "front" or "back".</param>
	public ReorderObjectsCommand(ObjectLayer layer, IReadOnlyCollection<MapObject> objects, string how)
	{
		_layer = layer;
		_before = layer.Objects.ToList();
		var list = layer.Objects.ToList();
		var moving = list.Where(objects.Contains).ToList();
		switch (how)
		{
			case "front":
				list.RemoveAll(objects.Contains);
				list.AddRange(moving);
				break;
			case "back":
				list.RemoveAll(objects.Contains);
				list.InsertRange(0, moving);
				break;
			case "raise":
				for (int i = list.Count - 2; i >= 0; i--)
					if (objects.Contains(list[i]) && !objects.Contains(list[i + 1]))
						(list[i], list[i + 1]) = (list[i + 1], list[i]);
				break;
			default:
				for (int i = 1; i < list.Count; i++)
					if (objects.Contains(list[i]) && !objects.Contains(list[i - 1]))
						(list[i], list[i - 1]) = (list[i - 1], list[i]);
				break;
		}
		_after = list;
		Name = how switch { "front" => "Bring to front", "back" => "Send to back", "raise" => "Raise", _ => "Lower" };
	}

	public string Name { get; }
	public bool ChangesAnything => !_before.SequenceEqual(_after);
	public IEnumerable<MapObject> AffectedStates => _after;

	public void Do()
	{
		_layer.Objects.Clear();
		_layer.Objects.AddRange(_after);
	}

	public void Undo()
	{
		_layer.Objects.Clear();
		_layer.Objects.AddRange(_before);
	}
}

/// <summary>Objects as text on the clipboard (so they can be pasted into another map, or another TileSharp).</summary>
public static class ObjectClipboard
{
	public const string Format = "tilesharp-objects";

	public static string Write(IEnumerable<MapObject> objects)
	{
		using var ms = new MemoryStream();
		using (var w = new System.Text.Json.Utf8JsonWriter(ms))
		{
			w.WriteStartObject();
			w.WriteString("format", Format);
			w.WriteStartArray("objects");
			foreach (var o in objects)
				MapFile.WriteObject(w, o);
			w.WriteEndArray();
			w.WriteEndObject();
		}
		return System.Text.Encoding.UTF8.GetString(ms.ToArray());
	}

	/// <summary>The objects in clipboard text (empty when it isn't TileSharp objects).</summary>
	public static List<MapObject> Read(string? text)
	{
		if (string.IsNullOrWhiteSpace(text) || !text.Contains(Format))
			return [];
		try
		{
			using var jd = System.Text.Json.JsonDocument.Parse(text);
			if (Json.Str(jd.RootElement, "format") != Format)
				return [];
			return Json.Array(jd.RootElement, "objects").Select(MapFile.ReadObject).ToList();
		}
		catch (System.Text.Json.JsonException)
		{
			return [];
		}
	}

	/// <summary>
	/// Copies for a map: fresh ids, moved so their bounds' centre lands at (<paramref name="x"/>, <paramref name="y"/>)
	/// (or kept where they were when null).
	/// </summary>
	public static List<MapObject> Place(MapDocument map, IReadOnlyList<MapObject> objects, Func<string, (int w, int h)> spriteSize, double? x, double? y)
	{
		if (objects.Count == 0)
			return [];
		double cx = 0, cy = 0;
		if (x != null && y != null)
		{
			var b = objects.Select(o => ObjectEditing.Bounds(o, spriteSize)).ToList();
			double left = b.Min(r => r.x), right = b.Max(r => r.x + r.w), top = b.Min(r => r.y), bottom = b.Max(r => r.y + r.h);
			cx = Math.Round(x.Value - (left + right) / 2);
			cy = Math.Round(y.Value - (top + bottom) / 2);
		}
		return objects.Select(o =>
		{
			var c = o.Clone();
			c.Id = map.NextObjectId++;
			c.X += (float)cx;
			c.Y += (float)cy;
			(c.X, c.Y) = map.WrapPosition(c.X, c.Y);
			return c;
		}).ToList();
	}
}
