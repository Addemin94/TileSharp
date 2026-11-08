using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Plugins;

/// <summary>
/// Shared by the sprite tools that add or remove many sprites at once: changes go straight onto the map
/// while you drag and become one undo step when you let go (Esc or a tool change takes them back).
/// Sprites come from the palette's selection; select several (Ctrl+click) to mix them at random.
/// </summary>
internal abstract class SpriteBatchTool : MapTool
{
	protected readonly Random Rng = new();
	protected ObjectLayer? Layer;
	protected bool Erasing;
	List<MapObject> _snapshot = new();
	readonly List<MapObject> _added = new();

	public override string Group => ToolGroups.Sprites;
	public override bool WorksOn(Layer? layer) => layer is ObjectLayer;
	protected bool Busy => Layer != null;

	protected static IReadOnlyList<string> SpriteSet(EditorContext ctx) => ctx.Palette.SpriteSet.Select(s => s.Path).ToList();

	protected static Setting SetLabel(EditorContext ctx) => Setting.Text(ctx.Palette.SpriteSetText);

	protected static Setting FlipOption() =>
		Setting.Toggle("I.Flip", "Flip at random, for variety", () => SpriteSettings.RandomFlip, v => SpriteSettings.RandomFlip = v);

	protected static Setting RadiusOption() =>
		Setting.Slider("Radius", 8, 256, () => SpriteSettings.Radius, v => SpriteSettings.Radius = v, "Brush radius in pixels");

	/// <summary>Starts a stroke on the active layer; false (with a message) when there's nothing to do.</summary>
	protected bool Begin(ToolContext ctx, bool erasing)
	{
		if (ctx.ActiveLayer is not ObjectLayer layer || !ctx.CanEdit(layer))
			return false;
		if (!erasing && SpriteSet(ctx).Count == 0)
		{
			ctx.Status("Pick a sprite in the Sprites palette first (Ctrl+click picks several to mix).");
			return false;
		}
		Layer = layer;
		Erasing = erasing;
		_snapshot = layer.Objects.ToList();
		_added.Clear();
		return true;
	}

	protected MapObject Place(ToolContext ctx, double x, double y, string sprite, bool flip)
	{
		var d = ctx.Map!;
		var (wx, wy) = d.WrapPosition((float)Math.Round(x), (float)Math.Round(y));
		var o = d.NewObject(ObjectKind.Sprite, wx, wy);
		o.Sprite = sprite;
		o.Flip = flip;
		Layer!.Objects.Add(o);
		_added.Add(o);
		ctx.Editor?.InvalidateObject(o);
		return o;
	}

	protected string PickSprite(IReadOnlyList<string> set, Random rng) => set[rng.Next(set.Count)];
	protected bool PickFlip(Random rng) => SpriteSettings.RandomFlip && rng.Next(2) == 0;

	/// <summary>Removes the sprites matching <paramref name="hit"/> from the layer.</summary>
	protected int RemoveWhere(ToolContext ctx, Func<MapObject, bool> hit)
	{
		if (Layer == null)
			return 0;
		var gone = Layer.Objects.Where(o => o.Kind == ObjectKind.Sprite && hit(o)).ToList();
		foreach (var o in gone)
		{
			Layer.Objects.Remove(o);
			ctx.Editor?.InvalidateObject(o);
		}
		return gone.Count;
	}

	/// <summary>Whether a sprite's picture touches a circle (wrapping on wrapping axes).</summary>
	protected static bool TouchesCircle(ToolContext ctx, MapObject o, double cx, double cy, double radius)
	{
		var d = ctx.Map!;
		var (x, y, w, h) = ObjectEditing.Bounds(o, ctx.Session!.SpriteSize);
		// nearest point of the sprite's box to the centre, measured across seams
		double left = cx + d.DeltaX(x - cx), top = cy + d.DeltaY(y - cy);
		double nx = Math.Clamp(cx, left, left + w), ny = Math.Clamp(cy, top, top + h);
		return (nx - cx) * (nx - cx) + (ny - cy) * (ny - cy) <= radius * radius;
	}

	/// <summary>Anchors of the sprites near a point, unwrapped to sit around it (for spacing checks).</summary>
	protected List<(double x, double y)> NearbyAnchors(ToolContext ctx, double cx, double cy, double reach)
	{
		var d = ctx.Map!;
		var list = new List<(double x, double y)>();
		if (Layer == null)
			return list;
		foreach (var o in Layer.Objects)
		{
			if (o.Kind != ObjectKind.Sprite)
				continue;
			double dx = d.DeltaX(o.X - cx), dy = d.DeltaY(o.Y - cy);
			if (Math.Abs(dx) <= reach && Math.Abs(dy) <= reach)
				list.Add((cx + dx, cy + dy));
		}
		return list;
	}

	/// <summary>Turns the stroke into one undo step.</summary>
	protected void Commit(ToolContext ctx, string addName, string removeName)
	{
		if (Layer is not { } layer)
			return;
		if (_added.Count > 0)
			ctx.Record(new ObjectBatchCommand(layer, _added, add: true, addName));
		else
		{
			var now = layer.Objects.ToHashSet();
			var removed = _snapshot.Select((o, i) => (o, i)).Where(t => !now.Contains(t.o)).ToList();
			if (removed.Count > 0)
				ctx.Record(ObjectBatchCommand.Removed(layer, removed, removeName));
		}
		if (ctx.Tab is { } tab && tab.SelectedObject is { } sel && ctx.Map!.LayerOf(sel) == null)
			tab.SelectedObject = null;
		End();
	}

	/// <summary>Takes back everything the unfinished stroke did.</summary>
	protected void Rollback(ToolContext ctx)
	{
		if (Layer is { } layer)
		{
			var changed = layer.Objects.Except(_snapshot).Concat(_snapshot.Except(layer.Objects)).ToList();
			layer.Objects.Clear();
			layer.Objects.AddRange(_snapshot);
			foreach (var o in changed)
				ctx.Editor?.InvalidateObject(o);
		}
		End();
	}

	void End()
	{
		Layer = null;
		_added.Clear();
		_snapshot = new();
	}

	public override void Cancel(ToolContext ctx) => Rollback(ctx);

	public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers)
	{
		if (key != Key.Escape || !Busy)
			return false;
		Rollback(ctx);
		ctx.Redraw();
		return true;
	}
}

/// <summary>A brush that scatters sprites: evenly spaced, never stacked. Right-drag thins them out again.</summary>
internal sealed class ScatterTool : SpriteBatchTool
{
	Point? _lastDab;

	public override string Id => "Scatter";
	public override string DisplayName => "Scatter brush";
	public override string Icon => "I.Scatter";
	public override Key? Shortcut => Key.S;
	public override bool UsesRightButton => true;
	public override string Hint(EditorContext ctx) =>
		"Drag to scatter the selected sprites (Ctrl+click several in the palette to mix). Right-drag removes them again.";

	public override IEnumerable<Setting> Options(EditorContext ctx) =>
	[
		SetLabel(ctx),
		RadiusOption(),
		Setting.Slider("Amount", 1, 20, () => SpriteSettings.Amount, v => SpriteSettings.Amount = v, "Sprites added per dab"),
		Setting.Slider("Spacing", 0, 128, () => SpriteSettings.Spacing, v => SpriteSettings.Spacing = v, "Minimum distance between sprites, in pixels"),
		FlipOption(),
	];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (!Begin(ctx, erasing: input.Right))
			return;
		_lastDab = null;
		Dab(ctx, input.World);
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (!Busy || _lastDab is not { } last)
			return;
		double step = Math.Max(4, SpriteSettings.Radius * 0.5);
		if (Math.Abs(input.World.X - last.X) + Math.Abs(input.World.Y - last.Y) >= step)
			Dab(ctx, input.World);
	}

	void Dab(ToolContext ctx, Point at)
	{
		_lastDab = at;
		double r = SpriteSettings.Radius;
		if (Erasing)
		{
			var set = SpriteSet(ctx).ToHashSet();
			RemoveWhere(ctx, o => (set.Count == 0 || set.Contains(o.Sprite ?? "")) && TouchesCircle(ctx, o, at.X, at.Y, r));
			return;
		}
		var sprites = SpriteSet(ctx);
		var existing = NearbyAnchors(ctx, at.X, at.Y, r + SpriteSettings.Spacing);
		foreach (var (x, y) in Scatter.InCircle(Rng, at.X, at.Y, r, SpriteSettings.Amount, SpriteSettings.Spacing, existing))
			Place(ctx, x, y, PickSprite(sprites, Rng), PickFlip(Rng));
	}

	public override void Release(ToolContext ctx, ToolInput input) => Commit(ctx, "Scatter sprites", "Remove scattered sprites");

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (ctx.MouseInside)
			ToolDraw.Circle(dc, ctx.WorldToScreen(ctx.MouseWorld), SpriteSettings.Radius * ctx.Zoom);
	}
}

/// <summary>Drag a rectangle to fill it with scattered sprites (a forest, a field of flowers); right-drag clears it.</summary>
internal sealed class ScatterAreaTool : SpriteBatchTool
{
	Point _start, _end;

	public override string Id => "ScatterArea";
	public override string DisplayName => "Scatter in area";
	public override string Icon => "I.ScatterArea";
	public override Key? Shortcut => Key.A;
	public override bool UsesRightButton => true;
	public override string Hint(EditorContext ctx) =>
		"Drag a rectangle to fill it with the selected sprites. Right-drag clears them from it. Shift makes it square.";

	public override IEnumerable<Setting> Options(EditorContext ctx) =>
	[
		SetLabel(ctx),
		Setting.Slider("Spacing", 4, 128, () => Math.Max(4, SpriteSettings.Spacing), v => SpriteSettings.Spacing = v, "Distance between sprites, in pixels"),
		Setting.Slider("Density %", 5, 100, () => SpriteSettings.Density, v => SpriteSettings.Density = v, "Lower leaves gaps, for a more natural look"),
		FlipOption(),
	];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (!Begin(ctx, erasing: input.Right))
			return;
		_start = _end = input.World;
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (!Busy)
			return;
		_end = input.World;
		if (input.Shift)
		{
			var (dx, dy) = ToolDraw.Constrain((int)(_end.X - _start.X), (int)(_end.Y - _start.Y), line: false);
			_end = new Point(_start.X + dx, _start.Y + dy);
		}
		ctx.Redraw();
	}

	Rect Area => new(_start, _end);

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (!Busy)
			return;
		var a = Area;
		if (Erasing)
		{
			var set = SpriteSet(ctx).ToHashSet();
			RemoveWhere(ctx, o => (set.Count == 0 || set.Contains(o.Sprite ?? "")) && InArea(ctx, o, a));
			Commit(ctx, "", "Clear sprites");
			return;
		}
		if (a.Width < 2 || a.Height < 2)
		{
			Rollback(ctx);
			return;
		}
		double spacing = Math.Max(4, SpriteSettings.Spacing);
		var sprites = SpriteSet(ctx);
		var c = a.Center;
		var existing = NearbyAnchors(ctx, c.X, c.Y, Math.Max(a.Width, a.Height) / 2 + spacing);
		foreach (var (x, y) in Scatter.InRect(Rng, a.X, a.Y, a.Width, a.Height, spacing, SpriteSettings.Density / 100.0, existing))
			Place(ctx, x, y, PickSprite(sprites, Rng), PickFlip(Rng));
		Commit(ctx, "Scatter sprites in area", "");
	}

	static bool InArea(ToolContext ctx, MapObject o, Rect a)
	{
		var d = ctx.Map!;
		double x = a.Center.X + d.DeltaX(o.X - a.Center.X), y = a.Center.Y + d.DeltaY(o.Y - a.Center.Y);
		return a.Contains(new Point(x, y));
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!Busy)
			return;
		var r = new Rect(ctx.WorldToScreen(Area.TopLeft), ctx.WorldToScreen(Area.BottomRight));
		ToolDraw.Area(dc, r);
		var a = Area;
		ToolDraw.Label(dc, Erasing ? "Clear" : $"{a.Width:0} × {a.Height:0} px", ctx.WorldToScreen(_end));
	}
}

/// <summary>Sprites in a row along a dragged line: fences, hedges, avenues of trees.</summary>
internal sealed class SpriteLineTool : SpriteBatchTool
{
	Point _start, _end;
	int _seed;

	public override string Id => "SpriteLine";
	public override string DisplayName => "Line of sprites";
	public override string Icon => "I.SpriteLine";
	public override Key? Shortcut => Key.L;
	public override string Hint(EditorContext ctx) =>
		"Drag to place a row of sprites. Shift snaps to 45°, Ctrl to half cells, Esc cancels.";

	public override IEnumerable<Setting> Options(EditorContext ctx) =>
	[
		SetLabel(ctx),
		Setting.Slider("Spacing", 0, 256, () => SpriteSettings.LineSpacing, v => SpriteSettings.LineSpacing = v,
			"Distance between sprites in pixels; 0 uses the sprites' width"),
		FlipOption(),
	];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (!Begin(ctx, erasing: false))
			return;
		var (x, y) = ctx.Snap(input.World);
		_start = _end = new Point(x, y);
		_seed = Environment.TickCount;
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (!Busy)
			return;
		var (x, y) = ctx.Snap(input.World);
		_end = new Point(x, y);
		if (input.Shift)
		{
			// snap the direction to multiples of 45 degrees, keeping the length
			double dx = _end.X - _start.X, dy = _end.Y - _start.Y, len = Math.Sqrt(dx * dx + dy * dy);
			double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
			_end = new Point(_start.X + Math.Round(Math.Cos(angle) * len), _start.Y + Math.Round(Math.Sin(angle) * len));
		}
		ctx.Redraw();
	}

	/// <summary>Where the sprites go and which ones, the same for the preview and the result.</summary>
	List<(double x, double y, string sprite, bool flip)> Plan(ToolContext ctx)
	{
		var sprites = SpriteSet(ctx);
		if (sprites.Count == 0 || ctx.Session is not { } session)
			return [];
		double spacing = SpriteSettings.LineSpacing > 0 ? SpriteSettings.LineSpacing : Math.Max(4, sprites.Max(s => session.SpriteSize(s).w));
		var rng = new Random(_seed);
		return Scatter.AlongLine(_start.X, _start.Y, _end.X, _end.Y, spacing)
			.Select(p => (p.x, p.y, PickSprite(sprites, rng), PickFlip(rng))).ToList();
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (!Busy)
			return;
		foreach (var (x, y, sprite, flip) in Plan(ctx))
			Place(ctx, x, y, sprite, flip);
		Commit(ctx, "Line of sprites", "");
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!Busy || ctx.Session is not { } session)
			return;
		var plan = Plan(ctx);
		using (dc.PushOpacity(0.6))
			foreach (var (x, y, sprite, flip) in plan)
			{
				if (session.Assets.Bitmap(sprite) is not { } bmp)
					continue;
				var src = ctx.Canvas.SpriteSource(session.Project, sprite, bmp);
				var tl = ctx.WorldToScreen(new Point(Math.Round(x - src.Width / 2), Math.Round(y - src.Height)));
				var dst = new Rect(tl, new Size(src.Width * ctx.Zoom, src.Height * ctx.Zoom));
				if (!flip)
				{
					dc.DrawImage(bmp, src, dst);
					continue;
				}
				var m = Matrix.CreateTranslation(-dst.Center.X, 0) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(dst.Center.X, 0);
				using (dc.PushTransform(m))
					dc.DrawImage(bmp, src, dst);
			}
		dc.DrawLine(ToolPens.Shadow, ctx.WorldToScreen(_start), ctx.WorldToScreen(_end));
		dc.DrawLine(ToolPens.Cursor, ctx.WorldToScreen(_start), ctx.WorldToScreen(_end));
		ToolDraw.Label(dc, $"{plan.Count} sprite{(plan.Count == 1 ? "" : "s")}", ctx.WorldToScreen(_end));
	}
}

/// <summary>Removes sprites under a round brush, optionally only the ones selected in the palette.</summary>
internal sealed class SpriteEraserTool : SpriteBatchTool
{
	public override string Id => "EraseSprites";
	public override string DisplayName => "Sprite eraser";
	public override string Icon => "I.Eraser";
	public override Key? Shortcut => Key.E;
	public override string Hint(EditorContext ctx) => SpriteSettings.OnlySelected
		? "Drag to remove the sprites selected in the palette."
		: "Drag to remove sprites.";

	public override IEnumerable<Setting> Options(EditorContext ctx) =>
	[
		RadiusOption(),
		Setting.Toggle("I.Sprite", "Only the sprites selected in the palette", () => SpriteSettings.OnlySelected, v => SpriteSettings.OnlySelected = v, refreshes: true),
	];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (Begin(ctx, erasing: true))
			Erase(ctx, input.World);
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (Busy)
			Erase(ctx, input.World);
	}

	void Erase(ToolContext ctx, Point at)
	{
		var set = SpriteSettings.OnlySelected ? SpriteSet(ctx).ToHashSet() : null;
		RemoveWhere(ctx, o => (set == null || set.Contains(o.Sprite ?? "")) && TouchesCircle(ctx, o, at.X, at.Y, SpriteSettings.Radius));
	}

	public override void Release(ToolContext ctx, ToolInput input) => Commit(ctx, "", "Erase sprites");

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (ctx.MouseInside)
			ToolDraw.Circle(dc, ctx.WorldToScreen(ctx.MouseWorld), SpriteSettings.Radius * ctx.Zoom);
	}
}
