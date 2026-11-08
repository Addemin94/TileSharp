using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Plugins;

// ---------------------------------------------------------------------------------------------- objects

/// <summary>
/// Selecting, moving, resizing and turning objects; shared by the Select tools and the object creation tools.
/// Sprite tools only pick sprites and tiles, shape tools only shapes, so the two never get in each other's way.
/// Click selects (Shift or Ctrl adds and removes), a drag on empty space selects with a box, dragging moves
/// everything selected. The selected object's handles resize it, and the round handle above it turns it
/// (Shift: 15° steps). Arrows nudge (Shift: a cell), Ctrl+A/C/X/V/D select all, copy, cut, paste and duplicate,
/// PgUp/PgDn raise and lower (Shift: to the front or back).
/// </summary>
public abstract class ObjectToolBase : MapTool
{
	enum Drag { None, Move, ResizeCircle, ResizeBox, ResizeImage, Vertex, Rotate, Create, Box }

	Drag _drag;
	MapObject? _object;
	List<(MapObject o, MapObject before)> _moving = new();
	ObjectLayer? _createLayer;
	Point _grab, _start, _boxEnd;
	int _vertex;
	double _startAngle;
	bool _boxAdds;

	/// <summary>Whether this tool picks sprites and tiles (otherwise shapes).</summary>
	protected abstract bool ForSprites { get; }

	protected bool Accepts(MapObject o) => o.IsImage == ForSprites;

	public override bool WorksOn(Layer? layer) => layer is ObjectLayer;

	/// <summary>Where objects land: whole pixels or a cell fraction (Ctrl does the other).</summary>
	public override IEnumerable<Setting> Options(EditorContext ctx) =>
	[
		new("Snap", SettingKind.Choice, () => SnapSettings.Choice, v => SnapSettings.Choice = v as string ?? SnapSettings.Choices[0])
		{
			Choices = SnapSettings.Choices,
			Tooltip = "Where objects land when placed, moved and resized. Ctrl does the other: half cells while this is Pixels, pixels otherwise.",
		},
	];

	/// <summary>A new object for a click on empty space (null: none), added for real on release.</summary>
	protected virtual MapObject? CreateAt(ToolContext ctx, float x, float y) => null;

	protected bool Dragging => _drag != Drag.None;

	List<ObjectLayer> Searchable(ToolContext ctx)
	{
		var d = ctx.Map!;
		// object tools prefer the active layer; Select searches every visible, unlocked object layer
		var layers = d.Layers.OfType<ObjectLayer>().Where(l => l.IsShown && !l.IsLocked).ToList();
		if (this is not SelectTool && ctx.Tab!.ActiveLayer is ObjectLayer al)
			layers = layers.Where(l => l == al).ToList();
		return layers;
	}

	/// <summary>Where the round turning handle of an object sits (world), above its top in its own frame.</summary>
	public static Point RotateHandle(MapObject o, Func<string, (int w, int h)> spriteSize, double zoom)
	{
		var corners = ObjectEditing.LocalCorners(o, spriteSize).ToList();
		double top = corners.Min(c => c.y), mid = (corners.Min(c => c.x) + corners.Max(c => c.x)) / 2;
		var (x, y) = ObjectEditing.FromLocal(o, mid, top - 18 / zoom);
		return new Point(o.X + x, o.Y + y);
	}

	/// <summary>Where the resize handle of a box or a tile object sits (world).</summary>
	public static Point? ResizeHandle(MapObject o)
	{
		(double x, double y)? local = o.IsBox ? (o.Width, o.Height) : o.Kind == ObjectKind.Tile ? (o.Width / 2, -o.Height) : null;
		if (local is not { } l)
			return null;
		var (x, y) = ObjectEditing.FromLocal(o, l.x, l.y);
		return new Point(o.X + x, o.Y + y);
	}

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (ctx.Tab is not { } tab || ctx.Session is not { } session)
			return;
		var d = tab.Map;
		double tolerance = 6 / ctx.Zoom;
		bool additive = input.Modifiers.HasFlag(KeyModifiers.Shift) || input.Modifiers.HasFlag(KeyModifiers.Control) && this is SelectTool;
		var hit = ObjectEditing.HitTest(d, Searchable(ctx), input.World.X, input.World.Y, session.SpriteSize, tolerance, Accepts);

		// handles of the selected object win over everything
		if (tab.SelectedObjects.Count == 1 && tab.SelectedObject is { } sel && Accepts(sel) && d.LayerOf(sel) is { Locked: false, Visible: true })
		{
			bool Near(Point p) => Math.Abs(d.DeltaX(input.World.X - p.X)) <= tolerance * 1.5 && Math.Abs(d.DeltaY(input.World.Y - p.Y)) <= tolerance * 1.5;
			if (sel.CanRotate && Near(RotateHandle(sel, session.SpriteSize, ctx.Zoom)))
			{
				Begin(ctx, [sel], Drag.Rotate, input.World);
				_startAngle = Math.Atan2(d.DeltaY(input.World.Y - sel.Y), d.DeltaX(input.World.X - sel.X)) * 180 / Math.PI;
				return;
			}
			var (lx, ly) = ObjectEditing.ToLocal(sel, d.DeltaX(input.World.X - sel.X), d.DeltaY(input.World.Y - sel.Y));
			if (sel.HasPoints)
				for (int i = 0; i < sel.Points.Count; i++)
					if (Math.Abs(lx - sel.Points[i].X) <= tolerance * 1.5 && Math.Abs(ly - sel.Points[i].Y) <= tolerance * 1.5)
					{
						_vertex = i;
						Begin(ctx, [sel], Drag.Vertex, input.World);
						return;
					}
			if (sel.Kind == ObjectKind.Circle && Math.Abs(Math.Sqrt(lx * lx + ly * ly) - sel.Radius) <= tolerance * 1.5)
			{
				Begin(ctx, [sel], Drag.ResizeCircle, input.World);
				return;
			}
			if (ResizeHandle(sel) is { } handle && Near(handle))
			{
				Begin(ctx, [sel], sel.IsBox ? Drag.ResizeBox : Drag.ResizeImage, input.World);
				return;
			}
		}
		if (hit != null)
		{
			if (additive)
			{
				tab.ToggleObject(hit);
				tab.ObjectInspector?.Refresh();
				return;
			}
			if (!tab.IsSelected(hit))
				tab.SelectObjects([hit]);
			// drag every selected object this tool handles, on layers that can be edited
			var group = tab.SelectedObjects.Where(o => Accepts(o) && d.LayerOf(o) is { Locked: false, Visible: true }).ToList();
			Begin(ctx, group.Count > 0 ? group : [hit], Drag.Move, input.World, hit);
			return;
		}
		if (this is SelectTool)
		{
			// empty space: select with a box
			_boxAdds = additive;
			if (!additive)
				tab.SelectObjects(tab.SelectedObjects.Where(o => !Accepts(o)));
			_drag = Drag.Box;
			_start = _boxEnd = input.World;
			return;
		}
		if (tab.ActiveLayer is not ObjectLayer layer || !ctx.CanEdit(layer))
			return;
		var snapped = ctx.Snap(input.World);
		var (x, y) = d.WrapPosition(snapped.x, snapped.y);
		if (CreateAt(ctx, x, y) is not { } created)
			return;
		layer.Objects.Add(created);
		_createLayer = layer;
		tab.SelectedObject = created;
		Begin(ctx, [created], Drag.Create, input.World);
	}

	void Begin(ToolContext ctx, List<MapObject> objects, Drag mode, Point world, MapObject? grabbed = null)
	{
		_drag = mode;
		_object = grabbed ?? objects[0];
		_moving = objects.Select(o => (o, o.Clone())).ToList();
		_start = world;
		_grab = new Point(ctx.Map!.DeltaX(world.X - _object.X), ctx.Map.DeltaY(world.Y - _object.Y));
		// drawn live (and left out of the chunks) while they move
		ctx.Editor!.SetLive(objects.Where(o => o.IsImage));
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (_drag == Drag.Box)
		{
			_boxEnd = input.World;
			ctx.Redraw();
			return;
		}
		if (_object is not { } o || ctx.Map is not { } d)
			return;
		var (sx, sy) = ctx.Snap(input.World);
		switch (_drag)
		{
			case Drag.Move:
			{
				// everything moves by whole pixels (Ctrl: the grabbed object snaps to half cells, the rest keep their distance)
				var lead = _moving.First(m => m.o == o).before;
				float dx, dy;
				if (input.Modifiers.HasFlag(KeyModifiers.Control))
				{
					var (mx, my) = ctx.Snap(new Point(input.World.X - _grab.X, input.World.Y - _grab.Y));
					(dx, dy) = (mx - lead.X, my - lead.Y);
				}
				else
					(dx, dy) = ((float)Math.Round(d.DeltaX(input.World.X - _start.X)), (float)Math.Round(d.DeltaY(input.World.Y - _start.Y)));
				foreach (var (m, before) in _moving)
				{
					m.X = before.X + dx;
					m.Y = before.Y + dy;
				}
				break;
			}
			case Drag.Rotate:
			{
				double angle = Math.Atan2(d.DeltaY(input.World.Y - o.Y), d.DeltaX(input.World.X - o.X)) * 180 / Math.PI;
				double r = _moving[0].before.Rotation + angle - _startAngle;
				r = input.Modifiers.HasFlag(KeyModifiers.Shift) ? Math.Round(r / 15) * 15 : Math.Round(r);
				o.Rotation = (float)(((r % 360) + 360) % 360);
				break;
			}
			case Drag.ResizeCircle:
			case Drag.Create when o.Kind == ObjectKind.Circle && o.Template == null:
			{
				double dx = d.DeltaX(sx - o.X), dy = d.DeltaY(sy - o.Y);
				o.Radius = (float)Math.Round(Math.Sqrt(dx * dx + dy * dy));
				break;
			}
			case Drag.ResizeBox:
			{
				var (lx, ly) = ObjectEditing.ToLocal(o, d.DeltaX(sx - o.X), d.DeltaY(sy - o.Y));
				o.Width = (float)Math.Max(1, Math.Round(lx));
				o.Height = (float)Math.Max(1, Math.Round(ly));
				break;
			}
			case Drag.ResizeImage:
			{
				// a tile object grows round its bottom centre; Shift keeps its proportions
				var before = _moving[0].before;
				var (lx, ly) = ObjectEditing.ToLocal(o, d.DeltaX(sx - o.X), d.DeltaY(sy - o.Y));
				double w = Math.Max(1, Math.Round(Math.Abs(lx) * 2)), h = Math.Max(1, Math.Round(-ly));
				if (input.Modifiers.HasFlag(KeyModifiers.Shift) && before.Width > 0 && before.Height > 0)
				{
					double k = Math.Max(w / before.Width, h / before.Height);
					(w, h) = (Math.Round(before.Width * k), Math.Round(before.Height * k));
				}
				o.Width = (float)w;
				o.Height = (float)h;
				break;
			}
			case Drag.Create when o.IsBox && o.Template == null:
			{
				// a new box may be dragged in any direction from where it started
				var (aX, aY) = ctx.Snap(_start);
				o.X = Math.Min(aX, sx);
				o.Y = Math.Min(aY, sy);
				o.Width = Math.Abs(sx - aX);
				o.Height = Math.Abs(sy - aY);
				break;
			}
			case Drag.Vertex when _vertex < o.Points.Count:
			{
				var (lx, ly) = ObjectEditing.ToLocal(o, d.DeltaX(sx - o.X), d.DeltaY(sy - o.Y));
				o.Points[_vertex] = new System.Numerics.Vector2((float)lx, (float)ly);
				break;
			}
			case Drag.Create:
				o.X = sx;
				o.Y = sy;
				break;
		}
		ctx.Editor!.NotifyChanged();
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (ctx.Tab is not { } tab)
			return;
		var d = tab.Map;
		if (_drag == Drag.Box)
		{
			double x = Math.Min(_start.X, _boxEnd.X), y = Math.Min(_start.Y, _boxEnd.Y);
			double w = Math.Abs(_boxEnd.X - _start.X), h = Math.Abs(_boxEnd.Y - _start.Y);
			if (w * ctx.Zoom > 3 || h * ctx.Zoom > 3)
			{
				var inBox = Searchable(ctx).SelectMany(l => l.Objects).Where(o => Accepts(o) && ObjectEditing.Touches(o, x, y, w, h, ctx.Session!.SpriteSize));
				tab.SelectObjects(_boxAdds ? tab.SelectedObjects.Concat(inBox) : tab.SelectedObjects.Where(o => !Accepts(o)).Concat(inBox));
			}
			Reset(ctx);
			ctx.Redraw();
			return;
		}
		if (_object is not { } o)
			return;
		foreach (var (m, _) in _moving)
			(m.X, m.Y) = d.WrapPosition(m.X, m.Y);
		if (_drag == Drag.Create && _createLayer != null)
		{
			_createLayer.Objects.Remove(o);
			if (o.Kind == ObjectKind.Circle && o.Radius < 4 && o.Template == null)
				o.Radius = d.TileSize * 2; // a click without dragging makes a default-sized shape
			if (o.IsBox && (o.Width < 2 || o.Height < 2) && o.Template == null)
			{
				o.Width = d.TileSize * (o.Kind == ObjectKind.Text ? 6 : 2);
				o.Height = d.TileSize * 2;
			}
			tab.Execute(new AddObjectCommand(_createLayer, o, o.Template != null ? $"Place {o.Label}" : $"Add {o.Kind.ToString().ToLowerInvariant()}"));
			tab.SelectedObject = o;
		}
		else
		{
			string verb = _drag switch { Drag.Move => "Move", Drag.Vertex => "Reshape", Drag.Rotate => "Turn", _ => "Resize" };
			var steps = _moving.Select(m => new ObjectEditCommand(_moving.Count == 1 ? $"{verb} {m.o.Label}" : $"{verb} {_moving.Count} objects", m.o, m.before))
				.Where(c => c.ChangesAnything).Cast<IEditCommand>().ToList();
			if (steps.Count == 1)
				tab.Editor.Record(steps[0]);
			else if (steps.Count > 1)
				tab.Editor.Record(new CompositeCommand($"{verb} {steps.Count} objects", steps));
		}
		Reset(ctx);
		tab.RefreshInspectors();
	}

	/// <summary>Abandons the drag; an object still being created is taken out again, moved ones go back.</summary>
	public override void Cancel(ToolContext ctx)
	{
		if (_drag == Drag.Create && _createLayer != null && _object != null)
			_createLayer.Objects.Remove(_object);
		else if (_drag is not (Drag.None or Drag.Box))
			foreach (var (o, before) in _moving)
				o.CopyFrom(before);
		Reset(ctx);
	}

	void Reset(ToolContext ctx)
	{
		ctx.Editor?.SetLive([]);
		_object = null;
		_moving = new();
		_createLayer = null;
		_drag = Drag.None;
	}

	public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers)
	{
		if (ctx.Tab is not { } tab || ctx.Map is not { } d || _drag != Drag.None)
			return false;
		bool ctrl = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta), shift = modifiers.HasFlag(KeyModifiers.Shift);
		var selected = tab.SelectedObjects.Where(o => d.LayerOf(o) is { Locked: false }).ToList();
		switch (key)
		{
			case Key.A when ctrl:
				var all = (tab.ActiveLayer is ObjectLayer al ? [al] : Searchable(ctx)).SelectMany(l => l.Objects).Where(Accepts).ToList();
				tab.SelectObjects(all);
				ctx.Status($"Selected {all.Count} object{(all.Count == 1 ? "" : "s")}");
				return true;
			case Key.C when ctrl && selected.Count > 0:
				ctx.Main.CopyObjects(selected, cut: false);
				return true;
			case Key.X when ctrl && selected.Count > 0:
				ctx.Main.CopyObjects(selected, cut: true);
				return true;
			case Key.V when ctrl:
				_ = ctx.Main.PasteObjectsAsync(ctx.MouseInside ? ctx.MouseWorld : null);
				return true;
			case Key.D when ctrl && selected.Count > 0:
				ctx.Main.DuplicateObjects(selected);
				return true;
			case Key.Escape when tab.SelectedObjects.Count > 0:
				tab.SelectObjects([]);
				return true;
			case Key.Left or Key.Right or Key.Up or Key.Down when selected.Count > 0 && !ctrl:
			{
				float step = shift ? d.TileSize : 1;
				float dx = key == Key.Left ? -step : key == Key.Right ? step : 0, dy = key == Key.Up ? -step : key == Key.Down ? step : 0;
				if (ObjectArrange.Nudge(selected, dx, dy) is { } cmd)
					tab.Editor.Record(cmd);
				tab.Editor.NotifyChanged();
				tab.RefreshInspectors();
				return true;
			}
			case Key.PageUp or Key.PageDown when selected.Count > 0:
				ctx.Main.ReorderObjects(key == Key.PageUp ? shift ? "front" : "raise" : shift ? "back" : "lower");
				return true;
		}
		return false;
	}

	/// <summary>The selection box while it's being dragged.</summary>
	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (_drag != Drag.Box)
			return;
		var a = ctx.WorldToScreen(_start);
		var b = ctx.WorldToScreen(_boxEnd);
		var r = new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
		var accent = Color.FromRgb(53, 116, 240);
		dc.DrawRectangle(new SolidColorBrush(accent, 0.12), new Pen(new SolidColorBrush(accent), 1, new DashStyle([4, 3], 0)), r);
	}
}

internal sealed class SelectTool(bool shapes) : ObjectToolBase
{
	protected override bool ForSprites => !shapes;
	public override string Id => shapes ? "SelectShapes" : "Select";
	public override string DisplayName => shapes ? "Select / move shapes" : "Select / move sprites";
	public override string Icon => "I.Select";
	public override string Group => shapes ? ToolGroups.Shapes : ToolGroups.Sprites;
	public override Key? Shortcut => Key.V;
	public override string Hint(EditorContext ctx) => shapes
		? "Click a shape (Shift adds more), or drag a box round several; drag to move. The handles reshape, the round one turns it. Arrows nudge, Ctrl+C/V/D copy, paste, duplicate."
		: "Click a sprite or tile (Shift adds more), or drag a box round several; drag to move. The round handle turns it. F flips, Del deletes, Ctrl+C/V/D copy, paste, duplicate.";
}

internal sealed class CreateObjectTool(ObjectKind kind) : ObjectToolBase
{
	protected override bool ForSprites => kind == ObjectKind.Sprite;
	public override string Group => ForSprites ? ToolGroups.Sprites : ToolGroups.Shapes;
	public override string Id => kind.ToString();
	public override string DisplayName => kind switch
	{
		ObjectKind.Sprite => "Place sprite or tile",
		ObjectKind.Point => "Point",
		ObjectKind.Circle => "Circle",
		ObjectKind.Ellipse => "Ellipse",
		ObjectKind.Text => "Text",
		_ => "Rectangle",
	};
	public override string Icon => kind switch
	{
		ObjectKind.Sprite => "I.Sprite",
		ObjectKind.Point => "I.Point",
		ObjectKind.Circle => "I.Circle",
		ObjectKind.Ellipse => "I.Ellipse",
		ObjectKind.Text => "I.Text",
		_ => "I.Rect",
	};
	public override Key? Shortcut => kind switch
	{
		ObjectKind.Sprite => Key.P,
		ObjectKind.Point => Key.T,
		ObjectKind.Circle => Key.C,
		ObjectKind.Ellipse => Key.E,
		ObjectKind.Text => Key.X,
		_ => Key.R,
	};
	public override string Hint(EditorContext ctx) => kind switch
	{
		ObjectKind.Sprite => "Click to place the selected sprite, or the tiles selected in a tileset (Ctrl snaps to half cells). F flips, Del deletes.",
		ObjectKind.Point => "Click to place a point.",
		ObjectKind.Circle => "Drag from the centre to draw a circle.",
		ObjectKind.Ellipse => "Drag to draw an ellipse.",
		ObjectKind.Text => "Drag a box for the text (or click), then type it in Properties.",
		_ => "Drag to draw a rectangle.",
	};

	protected override MapObject? CreateAt(ToolContext ctx, float x, float y)
	{
		var d = ctx.Map!;
		switch (kind)
		{
			case ObjectKind.Sprite when ctx.Palette.ObjectTiles() is { } tiles:
			{
				// the tiles selected in a tileset: one object, a single tile or a block
				var t = d.NewObject(ObjectKind.Tile, x, y);
				(t.Tileset, t.Tile, t.TilesWide, t.TilesHigh, var w, var h) = tiles;
				t.Width = w;
				t.Height = h;
				return t;
			}
			case ObjectKind.Sprite when ctx.Palette.SpriteSet is { Count: > 0 } set:
				// several selected: each click places one of them at random
				var o = d.NewObject(ObjectKind.Sprite, x, y);
				o.Sprite = set[set.Count == 1 ? 0 : Random.Shared.Next(set.Count)].Path;
				return o;
			case ObjectKind.Sprite:
				ctx.Status("Pick a sprite in the Sprites palette first.");
				return null;
			case ObjectKind.Circle:
				var c = d.NewObject(ObjectKind.Circle, x, y);
				c.Radius = 0;
				return c;
			case ObjectKind.Rect or ObjectKind.Ellipse or ObjectKind.Text:
				var r = d.NewObject(kind, x, y);
				r.Width = r.Height = 0;
				if (kind == ObjectKind.Text)
					r.Text = "Text";
				return r;
			default:
				return d.NewObject(kind, x, y);
		}
	}

	/// <summary>Ghost of the sprite about to be placed.</summary>
	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (kind != ObjectKind.Sprite || Dragging || !ctx.MouseInside || ctx.ActiveLayer is not ObjectLayer || ctx.Session is not { } session)
			return;
		if (ctx.Palette.ObjectTiles() is { } tiles)
		{
			// the tiles about to be placed
			var probe = new MapObject { Kind = ObjectKind.Tile, Tileset = tiles.tileset, Tile = tiles.tile, TilesWide = tiles.wide, TilesHigh = tiles.high, Width = tiles.w, Height = tiles.h };
			if (Core.Rendering.MapRenderer.ImageSource(probe, session.Project, session.Assets, 0) is not { } source || session.Assets.Bitmap(source.image) is not { } atlas)
				return;
			var (px, py) = ctx.Snap(ctx.MouseWorld, false);
			var corner = ctx.WorldToScreen(new Point(Math.Round(px - tiles.w / 2), Math.Round(py - tiles.h)));
			using (dc.PushOpacity(0.55))
				dc.DrawImage(atlas, new Rect(source.src.x, source.src.y, source.src.w, source.src.h), new Rect(corner, new Size(tiles.w * ctx.Zoom, tiles.h * ctx.Zoom)));
			return;
		}
		if (ctx.Palette.SelectedSprite is not { } sprite || session.Assets.Bitmap(sprite.Path) is not { } bmp)
			return;
		var src = ctx.Canvas.SpriteSource(session.Project, sprite.Path, bmp);
		double w = src.Width, h = src.Height;
		var (sx, sy) = ctx.Snap(ctx.MouseWorld, false);
		var tl = ctx.WorldToScreen(new Point(Math.Round(sx - w / 2), Math.Round(sy - h)));
		using (dc.PushOpacity(0.55))
			dc.DrawImage(bmp, src, new Rect(tl, new Size(w * ctx.Zoom, h * ctx.Zoom)));
	}
}

/// <summary>Places instances of the template picked in the palette; dragging moves the new one into place.</summary>
public sealed class PlaceTemplateTool : ObjectToolBase
{
	public const string ToolId = "Template";
	protected override bool ForSprites => false;
	public override string Group => ToolGroups.Shapes;
	public override string Id => ToolId;
	public override string DisplayName => "Place template";
	public override string Icon => "I.Template";
	public override Key? Shortcut => Key.N;

	public override string Hint(EditorContext ctx) => ctx.Palette.SelectedTemplate is { } t
		? $"Click to place {t.Name} (Ctrl snaps to half cells). Its instances follow it when you update the template."
		: "Pick a template under Templates in the palette (select an object and Save as template to make one).";

	protected override MapObject? CreateAt(ToolContext ctx, float x, float y)
	{
		if (ctx.Palette.SelectedTemplate is not { } t)
		{
			ctx.Status("Pick a template in the palette first.");
			return null;
		}
		return ObjectTemplates.Instantiate(t, ctx.Map!, x, y);
	}
}

/// <summary>
/// Polygon (closed) and path (open polyline) shapes: click to add points. Clicking the first point,
/// double-clicking, right-clicking or Enter finishes; Backspace takes back a point; Esc cancels.
/// </summary>
internal sealed class PolyTool(bool closed) : MapTool
{
	readonly List<Point> _points = new();
	ObjectLayer? _layer;
	long _lastClick;
	Point _lastClickScreen;

	public override string Id => closed ? "Polygon" : "Polyline";
	public override string DisplayName => closed ? "Polygon" : "Path (polyline)";
	public override string Icon => closed ? "I.Polygon" : "I.Path";
	public override string Group => ToolGroups.Shapes;
	public override Key? Shortcut => closed ? Key.P : Key.L;
	public override bool UsesRightButton => true;
	public override bool WorksOn(Layer? layer) => layer is ObjectLayer;

	public override string Hint(EditorContext ctx) => closed
		? "Click to add points; click the first point, double-click or press Enter to close it. Backspace takes a point back."
		: "Click to add points; double-click, right-click or Enter finishes the path. Backspace takes a point back.";

	int Needed => closed ? 3 : 2;

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (input.Right)
		{
			Finish(ctx);
			return;
		}
		if (ctx.ActiveLayer is not ObjectLayer layer || !ctx.CanEdit(layer))
			return;
		if (_layer != null && _layer != layer)
			Reset();
		_layer = layer;
		var (sx, sy) = ctx.Snap(input.World);
		var p = new Point(sx, sy);
		long now = Environment.TickCount64;
		bool doubleClick = now - _lastClick < 400 && Distance(input.Screen, _lastClickScreen) < 6;
		_lastClick = now;
		_lastClickScreen = input.Screen;
		if (doubleClick && _points.Count >= Needed)
		{
			Finish(ctx);
			return;
		}
		if (closed && _points.Count >= 3 && Distance(ctx.WorldToScreen(_points[0]), input.Screen) <= 8)
		{
			Finish(ctx);
			return;
		}
		if (_points.Count == 0 || Distance(_points[^1], p) > 0.5)
			_points.Add(p);
	}

	public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers)
	{
		if (_points.Count == 0)
			return false;
		switch (key)
		{
			case Key.Enter:
				Finish(ctx);
				break;
			case Key.Back:
				_points.RemoveAt(_points.Count - 1);
				break;
			case Key.Escape:
				Reset();
				break;
			default:
				return false;
		}
		ctx.Redraw();
		return true;
	}

	void Finish(ToolContext ctx)
	{
		if (_layer == null || ctx.Tab is not { } tab || ctx.Map is not { } d)
		{
			Reset();
			return;
		}
		if (_points.Count < Needed)
		{
			ctx.Status(closed ? "A polygon needs at least 3 points." : "A path needs at least 2 points.");
			return;
		}
		var first = _points[0];
		var (x, y) = d.WrapPosition((float)first.X, (float)first.Y);
		var o = d.NewObject(closed ? ObjectKind.Polygon : ObjectKind.Polyline, x, y);
		o.Points = _points.Select(p => new System.Numerics.Vector2((float)(p.X - first.X), (float)(p.Y - first.Y))).ToList();
		tab.Execute(new AddObjectCommand(_layer, o, closed ? "Add polygon" : "Add path"));
		tab.SelectedObject = o;
		tab.ObjectInspector?.Refresh();
		Reset();
	}

	void Reset()
	{
		_points.Clear();
		_layer = null;
	}

	public override void Cancel(ToolContext ctx) => Reset();

	static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside && _points.Count == 0)
			return;
		var (mx, my) = ctx.Snap(ctx.MouseWorld);
		var mouse = ctx.WorldToScreen(new Point(mx, my));
		if (_points.Count == 0)
		{
			dc.DrawEllipse(null, ToolPens.Shadow, mouse, 3, 3);
			dc.DrawEllipse(null, ToolPens.Cursor, mouse, 3, 3);
			return;
		}
		var screen = _points.Select(ctx.WorldToScreen).ToList();
		bool closing = closed && _points.Count >= 3 && Distance(screen[0], ctx.WorldToScreen(ctx.MouseWorld)) <= 8;
		var geometry = new StreamGeometry();
		using (var g = geometry.Open())
		{
			g.BeginFigure(screen[0], closed);
			foreach (var p in screen.Skip(1))
				g.LineTo(p);
			g.LineTo(closing ? screen[0] : mouse);
			g.EndFigure(closed && (closing || _points.Count >= 2));
		}
		var accent = Color.FromRgb(53, 116, 240);
		dc.DrawGeometry(closed ? new SolidColorBrush(accent, 0.15) : null, ToolPens.Shadow, geometry);
		dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 1.5), geometry);
		for (int i = 0; i < screen.Count; i++)
		{
			double r = i == 0 && closing ? 6 : 3.5;
			dc.DrawEllipse(i == 0 ? new SolidColorBrush(accent) : Brushes.White, ToolPens.Shadow, screen[i], r, r);
		}
		ToolDraw.Label(dc, $"{_points.Count} point{(_points.Count == 1 ? "" : "s")}", mouse);
	}
}
