using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Plugins;

// ---------------------------------------------------------------------------------------------- paint

/// <summary>Brush (paint terrain / stamp tiles, optionally random tiles) and Eraser. Shift+click draws a line from the last stroke.</summary>
internal sealed class PaintTool(bool erase) : MapTool
{
	TerrainStroke? _terrain;
	TileStroke? _tiles;
	(int x, int y)? _last;
	(int x, int y) _anchor;
	bool _picking;
	// where the previous stroke ended, for Shift+click lines
	(Layer layer, int x, int y, (int x, int y) anchor)? _strokeEnd;
	readonly Random _rng = new();
	readonly HashSet<(int, int)> _visited = new();

	public override string Id => erase ? "Erase" : "Brush";
	public override string DisplayName => erase ? "Eraser" : "Brush / stamp";
	public override string Icon => erase ? "I.Eraser" : "I.Brush";
	public override string Group => ToolGroups.Draw;
	public override Key? Shortcut => erase ? Key.E : Key.B;
	public override bool WorksOn(Layer? layer) => BuiltInTools.IsPaintable(layer);

	public override string Hint(EditorContext ctx) => (erase, ctx.ActiveLayer) switch
	{
		(true, _) => "Erase. Shift+click erases a line from the last point, [ ] change the size.",
		(false, TerrainLayer) => "Paint terrain. Shift+click draws a line from the last point, Alt+click picks, [ ] change the size.",
		(false, TileLayer) when DrawSettings.Random => "Paint random tiles from the stamp. Shift+click draws a line, [ ] change the size.",
		(false, TileLayer) => "Stamp tiles. Shift+click draws a line, X / Y flip the stamp, the dice paints random tiles.",
		_ => "",
	};

	public override IEnumerable<Setting> Options(EditorContext ctx) => (erase, ctx.ActiveLayer) switch
	{
		(false, TileLayer) when DrawSettings.Random => [..BuiltInTools.StampOptions(ctx), ..BuiltInTools.RandomOptions(), BuiltInTools.SizeOption(ctx)],
		(false, TileLayer) => [..BuiltInTools.StampOptions(ctx), ..BuiltInTools.RandomOptions()],
		_ => [BuiltInTools.SizeOption(ctx)],
	};

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (!erase && input.Alt)
		{
			_picking = true;
			PickTool.Instance.Press(ctx, input);
			return;
		}
		switch (ctx.ActiveLayer)
		{
			case TerrainLayer t when ctx.CanEdit(t):
				_terrain = new TerrainStroke(ctx.Map!, t, erase ? "Erase terrain" : $"Paint {ctx.Palette.SelectedTerrain?.Name}");
				_last = input.Shift && _strokeEnd is { } te && te.layer == t ? (te.x, te.y) : null;
				DabTerrain(ctx);
				break;
			case TileLayer tl when ctx.CanEdit(tl):
				if (!erase && ctx.Palette.Stamp == null)
				{
					ctx.Status("Pick tiles in the Tiles palette first.");
					return;
				}
				_tiles = new TileStroke(ctx.Map!, tl, erase ? "Erase tiles" : DrawSettings.Random ? "Paint random tiles" : "Stamp tiles");
				_last = null;
				_visited.Clear();
				if (input.Shift && _strokeEnd is { } se && se.layer == tl)
				{
					_last = (se.x, se.y);
					_anchor = se.anchor;
				}
				DabTiles(ctx);
				break;
		}
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (_picking)
			PickTool.Instance.Move(ctx, input);
		else if (_terrain != null)
			DabTerrain(ctx);
		else if (_tiles != null)
			DabTiles(ctx);
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_picking)
		{
			_picking = false;
			PickTool.Instance.Release(ctx, input);
			return;
		}
		if (_terrain is { Count: > 0 })
			ctx.Record(_terrain);
		if (_tiles is { Count: > 0 })
			ctx.Record(_tiles);
		if (_last is { } end && (_terrain?.Layer ?? (Layer?)_tiles?.Layer) is { } layer)
			_strokeEnd = (layer, end.x, end.y, _anchor);
		Cancel(ctx);
	}

	public override void Cancel(ToolContext ctx)
	{
		_terrain = null;
		_tiles = null;
		_last = null;
		_picking = false;
	}

	/// <summary>Paints at the nearest vertex, filling the gap from the previous dab so fast strokes stay solid.</summary>
	void DabTerrain(ToolContext ctx)
	{
		if (_terrain == null || ctx.Editor is not { } ed)
			return;
		var (vx, vy) = TerrainEditing.PointAt(ed.Map, ctx.TerrainSetOf(_terrain.Layer), ctx.MouseWorld.X, ctx.MouseWorld.Y);
		if (_last == (vx, vy))
			return;
		byte terrain = erase ? (byte)0 : ctx.Palette.PaintTerrain;
		var changed = new List<int>();
		var (fx, fy) = _last ?? (vx, vy);
		int steps = Math.Max(Math.Abs(vx - fx), Math.Abs(vy - fy));
		for (int i = 0; i <= steps; i++)
		{
			int x = steps == 0 ? vx : fx + (vx - fx) * i / steps, y = steps == 0 ? vy : fy + (vy - fy) * i / steps;
			foreach (var (bx, by) in TerrainEditing.Brush(x, y, ctx.BrushSize))
				if (_terrain.Set(bx, by, terrain) && ed.Map.TryVertexIndex(bx, by, out int index))
					changed.Add(index);
		}
		_last = (vx, vy);
		if (changed.Count > 0)
			ed.InvalidateVertices(changed);
	}

	void DabTiles(ToolContext ctx)
	{
		if (_tiles == null || ctx.Editor is not { } ed)
			return;
		var (cx, cy) = ctx.Cell;
		if (_last == (cx, cy))
			return;
		var before = _tiles.ChangedIndices.ToHashSet();
		var (fx, fy) = _last ?? (cx, cy);
		int steps = Math.Max(Math.Abs(cx - fx), Math.Abs(cy - fy));
		var stamp = erase ? null : ctx.Palette.StampFor(_tiles.Layer);
		for (int i = 0; i <= steps; i++)
		{
			int x = steps == 0 ? cx : fx + (cx - fx) * i / steps, y = steps == 0 ? cy : fy + (cy - fy) * i / steps;
			if (stamp != null && DrawSettings.Random)
				TileEditing.PaintCells(_tiles, stamp, TerrainEditing.Brush(x, y, ctx.BrushSize), 0, 0, _rng, DrawSettings.DensityFraction, _visited);
			else if (stamp != null)
			{
				// keep big stamps on their own grid while dragging so patterns line up
				int ox = x - (stamp.Width - 1) / 2, oy = y - (stamp.Height - 1) / 2;
				if (_last != null && (stamp.Width > 1 || stamp.Height > 1) && ((ox - _anchor.x) % stamp.Width != 0 || (oy - _anchor.y) % stamp.Height != 0))
					continue;
				if (_last == null)
					_anchor = (ox, oy);
				TileEditing.Stamp(_tiles, stamp, ox, oy);
			}
			else
				TileEditing.Erase(_tiles, x, y, ctx.BrushSize);
		}
		_last = (cx, cy);
		var changed = _tiles.ChangedIndices.Where(i => !before.Contains(i)).ToList();
		if (changed.Count > 0)
			ed.InvalidateCells(_tiles.Layer, changed);
	}

	public override void RenderWorld(ToolContext ctx, DrawingContext dc)
	{
		if (erase || _picking || DrawSettings.Random || !ctx.MouseInside || ctx.ActiveLayer is not TileLayer || ctx.Palette.Stamp is not { } stamp
		    || ctx.Session is not { } session || ctx.Map is not { } d)
			return;
		// semi-transparent preview of the stamp under the cursor
		var (cx, cy) = ctx.Cell;
		int ox = cx - (stamp.Width - 1) / 2, oy = cy - (stamp.Height - 1) / 2, ts = d.TileSize;
		var assets = session.Assets;
		using (dc.PushOpacity(0.6))
			for (int y = 0; y < stamp.Height; y++)
				for (int x = 0; x < stamp.Width; x++)
				{
					uint c = stamp[x, y];
					int si = TileLayer.SetOf(c);
					if (c == 0 || si < 0 || si >= ctx.Palette.StampTilesets.Count)
						continue;
					if (session.Project.Tileset(ctx.Palette.StampTilesets[si]) is not { } set
					    || set.Source(TileLayer.TileOf(c), assets) is not { } tile || assets.Bitmap(tile.Image) is not { } bmp)
						continue;
					var src = new Rect(tile.X, tile.Y, tile.Width, tile.Height);
					var dst = new Rect((ox + x) * ts, (oy + y + 1) * ts - tile.Height, tile.Width, tile.Height);
					bool fx = (c & TileLayer.FlipX) != 0, fy = (c & TileLayer.FlipY) != 0, fd = (c & TileLayer.FlipD) != 0;
					if (!fx && !fy && !fd)
					{
						dc.DrawImage(bmp, src, dst);
						continue;
					}
					// across the diagonal first, then the flips (Tiled's order)
					var m = Matrix.CreateTranslation(-dst.Center.X, -dst.Center.Y) * (fd ? new Matrix(0, 1, 1, 0, 0, 0) : Matrix.Identity)
						* Matrix.CreateScale(fx ? -1 : 1, fy ? -1 : 1) * Matrix.CreateTranslation(dst.Center.X, dst.Center.Y);
					using (dc.PushTransform(m))
						dc.DrawImage(bmp, src, dst);
				}
		dc.DrawRectangle(null, new Pen(ToolPens.Cursor.Brush, 1 / ctx.Zoom), new Rect(ox * ts, oy * ts, stamp.Width * ts, stamp.Height * ts));
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside || ctx.Map is not { } d)
			return;
		if (_picking)
		{
			PickTool.Instance.RenderOverlay(ctx, dc);
			return;
		}
		switch (ctx.ActiveLayer)
		{
			case TerrainLayer tl:
			{
				var set = ctx.TerrainSetOf(tl);
				var (cx, cy) = TerrainEditing.PointAt(d, set, ctx.MouseWorld.X, ctx.MouseWorld.Y);
				foreach (var (vx, vy) in TerrainEditing.Brush(cx, cy, ctx.BrushSize))
				{
					var (px, py) = TerrainEditing.PointCenter(d, set, vx, vy);
					var p = ctx.WorldToScreen(new Point(px, py));
					dc.DrawEllipse(null, ToolPens.Shadow, p, 3, 3);
					dc.DrawEllipse(null, ToolPens.Cursor, p, 3, 3);
				}
				break;
			}
			case TileLayer when erase || DrawSettings.Random:
			{
				var (cx, cy) = ctx.Cell;
				foreach (var (x, y) in TerrainEditing.Brush(cx, cy, ctx.BrushSize))
					ctx.OutlineCells(dc, x, y);
				break;
			}
		}
	}
}

internal sealed class FillTool : MapTool
{
	public override string Id => "Fill";
	public override string DisplayName => "Fill";
	public override string Icon => "I.Fill";
	public override string Group => ToolGroups.Draw;
	public override Key? Shortcut => Key.G;
	public override bool WorksOn(Layer? layer) => BuiltInTools.IsPaintable(layer);
	public override string Hint(EditorContext ctx) => ctx.ActiveLayer is TileLayer && DrawSettings.Random
		? "Fill the connected area with random tiles from the stamp."
		: "Fill the connected area (wraps across seams).";
	public override IEnumerable<Setting> Options(EditorContext ctx) =>
		ctx.ActiveLayer is TileLayer ? [..BuiltInTools.StampOptions(ctx).Take(1), ..BuiltInTools.RandomOptions()] : [];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		var d = ctx.Map!;
		switch (ctx.ActiveLayer)
		{
			case TerrainLayer t when ctx.CanEdit(t):
			{
				var (vx, vy) = TerrainEditing.PointAt(d, ctx.TerrainSetOf(t), input.World.X, input.World.Y);
				var stroke = new TerrainStroke(d, t, $"Fill {ctx.Palette.SelectedTerrain?.Name}");
				TerrainEditing.FloodFill(d, stroke, vx, vy, ctx.Palette.PaintTerrain);
				if (stroke.Count > 0)
				{
					ctx.Editor!.InvalidateVertices(stroke.ChangedIndices);
					ctx.Record(stroke);
				}
				break;
			}
			case TileLayer tl when ctx.CanEdit(tl) && ctx.Palette.StampFor(tl) is { } stamp:
			{
				var (cx, cy) = ctx.Cell;
				var stroke = new TileStroke(d, tl, DrawSettings.Random ? "Fill random tiles" : "Fill tiles");
				TileEditing.FloodFill(d, stroke, cx, cy, stamp, DrawSettings.Random ? new Random() : null, DrawSettings.DensityFraction);
				if (stroke.Count > 0)
				{
					ctx.Editor!.InvalidateCells(tl, stroke.ChangedIndices);
					ctx.Record(stroke);
				}
				break;
			}
		}
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (ctx.MouseInside && ctx.ActiveLayer is TileLayer)
		{
			var (cx, cy) = ctx.Cell;
			ctx.OutlineCells(dc, cx, cy);
		}
	}
}

internal enum PaintShape
{
	Line,
	Rect,
	Ellipse,
}

/// <summary>
/// Line, rectangle and ellipse for terrain and tiles. The shape is painted for real while you drag
/// (so you see exactly what you'll get) and becomes one undo step on release.
/// </summary>
internal sealed class ShapePaintTool(PaintShape shape) : MapTool
{
	TerrainStroke? _terrain;
	TileStroke? _tiles;
	(int x, int y) _start, _end;
	int _seed;

	public override string Id => shape switch { PaintShape.Line => "DrawLine", PaintShape.Rect => "DrawRect", _ => "DrawEllipse" };
	public override string DisplayName => shape switch { PaintShape.Line => "Line", PaintShape.Rect => "Rectangle", _ => "Ellipse" };
	public override string Icon => shape switch { PaintShape.Line => "I.Line", PaintShape.Rect => "I.Rect", _ => "I.Ellipse" };
	public override string Group => ToolGroups.Draw;
	public override Key? Shortcut => shape switch { PaintShape.Line => Key.L, PaintShape.Rect => Key.R, _ => Key.O };
	public override bool WorksOn(Layer? layer) => BuiltInTools.IsPaintable(layer);

	bool Outline => shape == PaintShape.Line || !DrawSettings.Filled;

	public override string Hint(EditorContext ctx)
	{
		string what = shape switch { PaintShape.Line => "a line", PaintShape.Rect => "a rectangle", _ => "an ellipse" };
		string shift = shape == PaintShape.Line ? "Shift snaps to 45°" : "Shift makes it square";
		return $"Drag to draw {what}. {shift}, Esc cancels.";
	}

	public override IEnumerable<Setting> Options(EditorContext ctx)
	{
		var list = new List<Setting>();
		if (ctx.ActiveLayer is TileLayer && !DrawSettings.Erase)
		{
			list.AddRange(BuiltInTools.StampOptions(ctx).Take(1));
			list.AddRange(BuiltInTools.RandomOptions());
		}
		if (shape != PaintShape.Line)
			list.Add(Setting.Toggle("I.Filled", "Filled (off: outline only)", () => DrawSettings.Filled, v => DrawSettings.Filled = v, refreshes: true));
		if (Outline)
			list.Add(BuiltInTools.SizeOption(ctx, "Line thickness ([ and ])"));
		list.Add(Setting.Toggle("I.Eraser", "Erase instead of paint", () => DrawSettings.Erase, v => DrawSettings.Erase = v, refreshes: true));
		return list;
	}

	(int x, int y) GridPoint(ToolContext ctx, Point world) => ctx.ActiveLayer is TerrainLayer t
		? TerrainEditing.PointAt(ctx.Map!, ctx.TerrainSetOf(t), world.X, world.Y)
		: TileEditing.CellAt(ctx.Map!, world.X, world.Y);

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (!ctx.CanEdit(ctx.ActiveLayer))
			return;
		if (ctx.ActiveLayer is TileLayer tl && !DrawSettings.Erase && ctx.Palette.StampFor(tl) == null)
		{
			ctx.Status("Pick tiles in the Tiles palette first.");
			return;
		}
		_start = _end = GridPoint(ctx, input.World);
		_seed = Environment.TickCount;
		Repaint(ctx);
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (_terrain == null && _tiles == null)
			return;
		var p = GridPoint(ctx, input.World);
		if (input.Shift)
		{
			var (dx, dy) = ToolDraw.Constrain(p.x - _start.x, p.y - _start.y, shape == PaintShape.Line);
			p = (_start.x + dx, _start.y + dy);
		}
		if (p == _end)
			return;
		_end = p;
		Repaint(ctx);
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_terrain is { Count: > 0 })
			ctx.Record(_terrain);
		if (_tiles is { Count: > 0 })
			ctx.Record(_tiles);
		_terrain = null;
		_tiles = null;
	}

	public override void Cancel(ToolContext ctx) => Revert(ctx);

	public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers)
	{
		if (key != Key.Escape || (_terrain == null && _tiles == null))
			return false;
		Revert(ctx);
		ctx.Redraw();
		return true;
	}

	/// <summary>Takes the preview back off the map.</summary>
	void Revert(ToolContext ctx)
	{
		if (_terrain != null)
		{
			_terrain.Undo();
			ctx.Editor?.InvalidateVertices(_terrain.ChangedIndices);
		}
		if (_tiles != null)
		{
			_tiles.Undo();
			ctx.Editor?.InvalidateCells(_tiles.Layer, _tiles.ChangedIndices);
		}
		_terrain = null;
		_tiles = null;
	}

	IEnumerable<(int x, int y)> Cells(int size)
	{
		var (x0, y0) = _start;
		var (x1, y1) = _end;
		var cells = shape switch
		{
			PaintShape.Line => TileEditing.LineCells(x0, y0, x1, y1),
			PaintShape.Rect => TileEditing.RectCells(x0, y0, x1, y1, DrawSettings.Filled),
			_ => TileEditing.EllipseCells(x0, y0, x1, y1, DrawSettings.Filled),
		};
		return Outline && size > 0 ? cells.SelectMany(c => TerrainEditing.Brush(c.x, c.y, size)).Distinct() : cells;
	}

	/// <summary>Undoes the last preview and paints the shape as it is now.</summary>
	void Repaint(ToolContext ctx)
	{
		if (ctx.Editor is not { } ed)
			return;
		var d = ed.Map;
		string verb = DrawSettings.Erase ? "Erase" : "Draw";
		string name = $"{verb} {DisplayName.ToLowerInvariant()}";
		switch (ctx.ActiveLayer)
		{
			case TerrainLayer t:
			{
				var old = _terrain;
				old?.Undo();
				_terrain = new TerrainStroke(d, t, name);
				byte value = DrawSettings.Erase ? (byte)0 : ctx.Palette.PaintTerrain;
				foreach (var (x, y) in Cells(ctx.BrushSize))
					_terrain.Set(x, y, value);
				ed.InvalidateVertices(old == null ? _terrain.ChangedIndices : old.ChangedIndices.Concat(_terrain.ChangedIndices).ToList());
				break;
			}
			case TileLayer tl:
			{
				var old = _tiles;
				old?.Undo();
				_tiles = new TileStroke(d, tl, name);
				var cells = Cells(ctx.BrushSize);
				if (DrawSettings.Erase)
					foreach (var (x, y) in cells)
						_tiles.Set(x, y, 0);
				else if (ctx.Palette.StampFor(tl) is { } stamp)
					TileEditing.PaintCells(_tiles, stamp, cells, Math.Min(_start.x, _end.x), Math.Min(_start.y, _end.y),
						DrawSettings.Random ? new Random(_seed) : null, DrawSettings.DensityFraction);
				ed.InvalidateCells(tl, old == null ? _tiles.ChangedIndices : old.ChangedIndices.Concat(_tiles.ChangedIndices).ToList());
				break;
			}
		}
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside || ctx.Map is not { } d)
			return;
		bool active = _terrain != null || _tiles != null;
		if (ctx.ActiveLayer is TerrainLayer tl)
		{
			var set = ctx.TerrainSetOf(tl);
			var (vx, vy) = active ? _end : TerrainEditing.PointAt(d, set, ctx.MouseWorld.X, ctx.MouseWorld.Y);
			var (px, py) = TerrainEditing.PointCenter(d, set, vx, vy);
			var p = ctx.WorldToScreen(new Point(px, py));
			dc.DrawEllipse(null, ToolPens.Shadow, p, 3, 3);
			dc.DrawEllipse(null, ToolPens.Cursor, p, 3, 3);
		}
		else if (!active)
		{
			var (cx, cy) = ctx.Cell;
			ctx.OutlineCells(dc, cx, cy);
		}
		if (active)
		{
			int w = Math.Abs(_end.x - _start.x) + 1, h = Math.Abs(_end.y - _start.y) + 1;
			string text = shape == PaintShape.Line ? $"{Math.Max(w, h)}" : $"{w} × {h}";
			ToolDraw.Label(dc, text, ctx.WorldToScreen(ctx.MouseWorld));
		}
	}
}

internal sealed class PickTool : MapTool
{
	public static readonly PickTool Instance = new();
	Point? _start;

	public override string Id => "Pick";
	public override string DisplayName => "Picker";
	public override string Icon => "I.Picker";
	public override string Group => ToolGroups.Draw;
	public override Key? Shortcut => Key.I;
	public override bool WorksOn(Layer? layer) => BuiltInTools.IsPaintable(layer);
	public override string Hint(EditorContext ctx) => ctx.ActiveLayer is TileLayer ? "Click or drag to pick tiles as the stamp." : "Click to pick a terrain.";

	public override void Press(ToolContext ctx, ToolInput input)
	{
		switch (ctx.ActiveLayer)
		{
			case TerrainLayer t:
			{
				var (vx, vy) = TerrainEditing.PointAt(ctx.Map!, ctx.TerrainSetOf(t), input.World.X, input.World.Y);
				byte value = ctx.Map!.GetCorner(t, vx, vy);
				if (value > 0)
					ctx.Palette.SelectTerrain(value);
				break;
			}
			case TileLayer:
				_start = input.World;
				break;
		}
	}

	(int x, int y, int w, int h) Rect(ToolContext ctx)
	{
		var (cx, cy) = ctx.Cell;
		if (_start is not { } s)
			return (cx, cy, 1, 1);
		var (sx, sy) = TileEditing.CellAt(ctx.Map!, s.X, s.Y);
		return (Math.Min(cx, sx), Math.Min(cy, sy), Math.Abs(cx - sx) + 1, Math.Abs(cy - sy) + 1);
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_start == null || ctx.ActiveLayer is not TileLayer tl || ctx.Map is not { } d)
			return;
		var (x0, y0, w, h) = Rect(ctx);
		_start = null;
		var cells = new uint[w * h];
		for (int y = 0; y < h; y++)
			for (int x = 0; x < w; x++)
				cells[y * w + x] = d.GetTile(tl, x0 + x, y0 + y);
		if (cells.Any(c => c != 0))
		{
			ctx.Palette.SetPickedStamp(new TileStamp(w, h, cells), tl.Tilesets);
			ctx.SetTool("Brush");
		}
	}

	public override void Cancel(ToolContext ctx) => _start = null;

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (ctx.MouseInside && ctx.ActiveLayer is TileLayer)
		{
			var (x, y, w, h) = Rect(ctx);
			ctx.OutlineCells(dc, x, y, w, h);
		}
	}
}


/// <summary>
/// The Draw mode's default tool: selects cells and never paints, so a stray click does nothing. Three ways to
/// pick: a rectangle (drag), the magic wand (the joined cells holding the same tile or terrain; or double-click
/// in any mode) and "same" (every cell of the map holding it). Shift adds to the selection, Ctrl takes away.
/// The selection can be cleared (Del), filled with the stamp or terrain, copied as the stamp (Ctrl+C, Ctrl+X
/// cuts) and pasted into (Ctrl+V). It stays while you switch tools.
/// </summary>
public sealed class SelectCellsTool : MapTool
{
	public const string ToolId = "SelectCells";

	public enum Mode { Rectangle, Wand, Same }

	/// <summary>How a click or drag picks cells (lasts the session).</summary>
	public static Mode PickMode = Mode.Rectangle;

	(int x, int y)? _dragStart;
	(int x, int y) _dragEnd;
	KeyModifiers _dragKeys;
	long _lastClick;
	(int x, int y) _lastCell;
	// the selection: the map and its cells (wrapped onto the map)
	MapDocument? _map;
	HashSet<(int x, int y)> _cells = new();

	public override string Id => ToolId;
	public override string DisplayName => "Select cells";
	public override string Icon => "I.Marquee";
	public override string Group => ToolGroups.Draw;
	public override Key? Shortcut => Key.M;
	public override bool WorksOn(Layer? layer) => BuiltInTools.IsPaintable(layer);

	/// <summary>The selected cells on this map, if any.</summary>
	HashSet<(int x, int y)>? Selection(EditorContext ctx) => _map != null && _map == ctx.Map && _cells.Count > 0 ? _cells : null;

	/// <summary>The selection's bounding box (cells).</summary>
	static PixelArea Bounds(IReadOnlyCollection<(int x, int y)> cells)
	{
		int x0 = cells.Min(c => c.x), y0 = cells.Min(c => c.y), x1 = cells.Max(c => c.x), y1 = cells.Max(c => c.y);
		return PixelArea.FromCorners(x0, y0, x1, y1);
	}

	public override string Hint(EditorContext ctx) => Selection(ctx) is null
		? PickMode switch
		{
			Mode.Wand => "Click to select the joined cells holding the same tile or terrain. Shift adds, Ctrl takes away.",
			Mode.Same => "Click to select every cell holding the same tile or terrain. Shift adds, Ctrl takes away.",
			_ => "Drag to select cells (double-click: the joined cells like it). Shift adds, Ctrl takes away. This tool never paints.",
		}
		: ctx.ActiveLayer is TileLayer
			? "Del clears, Ctrl+C copies as the stamp (Ctrl+X cuts), Ctrl+V pastes the stamp, Esc deselects. Shift adds, Ctrl takes away."
			: "Del clears the terrain, the fill button paints the selected terrain, Esc deselects.";

	public override IEnumerable<Setting> Options(EditorContext ctx)
	{
		var list = new List<Setting>
		{
			Setting.Toggle("I.Marquee", "Rectangle: drag to select", () => PickMode == Mode.Rectangle, v => PickMode = Mode.Rectangle, refreshes: true),
			Setting.Toggle("I.Wand", "Magic wand: the joined cells holding the same", () => PickMode == Mode.Wand, v => PickMode = Mode.Wand, refreshes: true),
			Setting.Toggle("I.Same", "Same: every cell of the map holding the same", () => PickMode == Mode.Same, v => PickMode = Mode.Same, refreshes: true),
		};
		if (Selection(ctx) is not { } cells)
		{
			list.Add(Setting.Text("No selection"));
			return list;
		}
		var b = Bounds(cells);
		list.Add(Setting.Text(cells.Count == b.Width * b.Height ? $"{b.Width} × {b.Height} cells" : $"{cells.Count} cells"));
		if (ctx.ActiveLayer is TileLayer)
			list.Add(Setting.Button("", () => Copy(ctx, cut: false), "I.Duplicate", "Copy as the stamp (Ctrl+C)"));
		list.Add(Setting.Button("", () => FillSelection(ctx), "I.Fill",
			ctx.ActiveLayer is TileLayer ? "Fill with the stamp (Ctrl+V)" : $"Fill with {ctx.Palette.SelectedTerrain?.Name ?? "the terrain"}"));
		list.Add(Setting.Button("", () => Clear(ctx, "Clear selection"), "I.Eraser", "Clear (Del)"));
		list.Add(Setting.Button("", () => Deselect(ctx), "I.Close", "Deselect (Esc)"));
		return list;
	}

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (ctx.Map is not { } d || ctx.ActiveLayer is not { } layer)
			return;
		var cell = ctx.Cell;
		long now = Environment.TickCount64;
		bool doubleClick = now - _lastClick < 400 && cell == _lastCell;
		_lastClick = now;
		_lastCell = cell;
		if (PickMode != Mode.Rectangle || doubleClick)
		{
			var mode = doubleClick && PickMode == Mode.Rectangle ? Mode.Wand : PickMode;
			var picked = mode == Mode.Wand ? CellSearch.Contiguous(d, layer, cell.x, cell.y) : CellSearch.Same(d, layer, cell.x, cell.y);
			Combine(ctx, picked, input.Modifiers);
			ctx.Status($"{_cells.Count} cell{(_cells.Count == 1 ? "" : "s")} selected");
			return;
		}
		_dragStart = _dragEnd = cell;
		_dragKeys = input.Modifiers;
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (_dragStart == null)
			return;
		_dragEnd = ctx.Cell;
		ctx.Redraw();
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_dragStart is not { } s || ctx.Map is not { } d)
			return;
		_dragStart = null;
		var a = PixelArea.FromCorners(s.x, s.y, _dragEnd.x, _dragEnd.y);
		var rect = new List<(int, int)>();
		for (int y = a.Y; y < a.Bottom; y++)
			for (int x = a.X; x < a.Right; x++)
				if (d.TryCellIndex(x, y, out int i))
					rect.Add((i % d.Width, i / d.Width));
		Combine(ctx, rect, _dragKeys);
	}

	/// <summary>Replaces the selection, or adds to it (Shift), or takes away from it (Ctrl).</summary>
	void Combine(EditorContext ctx, IEnumerable<(int x, int y)> cells, KeyModifiers keys)
	{
		if (_map != ctx.Map)
			_cells.Clear();
		_map = ctx.Map;
		if (keys.HasFlag(KeyModifiers.Control) || keys.HasFlag(KeyModifiers.Meta))
			_cells.ExceptWith(cells);
		else if (keys.HasFlag(KeyModifiers.Shift))
			_cells.UnionWith(cells);
		else
			_cells = cells.ToHashSet();
		Changed(ctx);
	}

	/// <summary>Only an unfinished drag is dropped: the selection survives tool changes.</summary>
	public override void Cancel(ToolContext ctx) => _dragStart = null;

	public override bool KeyDown(ToolContext ctx, Key key, KeyModifiers modifiers)
	{
		if (Selection(ctx) is null)
			return false;
		bool ctrl = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta);
		switch (key)
		{
			case Key.Delete or Key.Back:
				Clear(ctx, "Clear selection");
				return true;
			case Key.Escape:
				Deselect(ctx);
				return true;
			case Key.C when ctrl:
				Copy(ctx, cut: false);
				return true;
			case Key.X when ctrl:
				Copy(ctx, cut: true);
				return true;
			case Key.V when ctrl:
				FillSelection(ctx);
				return true;
			default:
				return false;
		}
	}

	// refreshes the options bar and hint, and redraws
	static void Changed(EditorContext ctx) => ctx.Main.OnPaletteChanged();

	void Deselect(EditorContext ctx)
	{
		_map = null;
		_cells = new();
		Changed(ctx);
	}

	/// <summary>The corners of the selected cells (terrain lives on corners).</summary>
	static IEnumerable<(int x, int y)> Corners(IEnumerable<(int x, int y)> cells) =>
		cells.SelectMany(c => new[] { c, (c.x + 1, c.y), (c.x, c.y + 1), (c.x + 1, c.y + 1) }).Distinct();

	void Clear(EditorContext ctx, string name)
	{
		if (Selection(ctx) is not { } cells || ctx.Map is not { } d || !ctx.CanEdit(ctx.ActiveLayer))
			return;
		switch (ctx.ActiveLayer)
		{
			case TileLayer tl:
			{
				var stroke = new TileStroke(d, tl, name);
				foreach (var (x, y) in cells)
					stroke.Set(x, y, 0);
				if (stroke.Count > 0)
					ctx.Execute(stroke);
				break;
			}
			case TerrainLayer t:
			{
				var stroke = new TerrainStroke(d, t, name);
				foreach (var (x, y) in ctx.TerrainSetOf(t) is { IsCellBased: true } ? cells : Corners(cells))
					stroke.Set(x, y, 0);
				if (stroke.Count > 0)
					ctx.Execute(stroke);
				break;
			}
		}
	}

	/// <summary>Fills the selection: the stamp as a pattern from the selection's top-left (tiles), or the palette's terrain.</summary>
	void FillSelection(EditorContext ctx)
	{
		if (Selection(ctx) is not { } cells || ctx.Map is not { } d || !ctx.CanEdit(ctx.ActiveLayer))
			return;
		var b = Bounds(cells);
		switch (ctx.ActiveLayer)
		{
			case TileLayer tl when ctx.Palette.StampFor(tl) is { } stamp:
			{
				var stroke = new TileStroke(d, tl, "Paste into selection");
				TileEditing.PaintCells(stroke, stamp, cells, b.X, b.Y, DrawSettings.Random ? new Random() : null, DrawSettings.DensityFraction);
				if (stroke.Count > 0)
					ctx.Execute(stroke);
				break;
			}
			case TileLayer:
				ctx.Status("Nothing to paste: copy a selection (Ctrl+C) or pick tiles in the Tiles palette.");
				break;
			case TerrainLayer t:
			{
				var stroke = new TerrainStroke(d, t, $"Fill selection with {ctx.Palette.SelectedTerrain?.Name}");
				foreach (var (x, y) in ctx.TerrainSetOf(t) is { IsCellBased: true } ? cells : Corners(cells))
					stroke.Set(x, y, ctx.Palette.PaintTerrain);
				if (stroke.Count > 0)
					ctx.Execute(stroke);
				break;
			}
		}
	}

	/// <summary>Makes the selected tiles the stamp (cells outside the selection stay empty), so the brush or Ctrl+V places copies.</summary>
	void Copy(EditorContext ctx, bool cut)
	{
		if (Selection(ctx) is not { } sel || ctx.Map is not { } d)
			return;
		if (ctx.ActiveLayer is not TileLayer tl)
		{
			ctx.Status("Copying works on tile layers. On terrain, pick a terrain and fill the selection.");
			return;
		}
		var a = Bounds(sel);
		var cells = new uint[a.Width * a.Height];
		foreach (var (x, y) in sel)
			cells[(y - a.Y) * a.Width + (x - a.X)] = d.GetTile(tl, x, y);
		if (cells.All(c => c == 0))
		{
			ctx.Status("The selection is empty.");
			return;
		}
		ctx.Palette.SetPickedStamp(new TileStamp(a.Width, a.Height, cells), tl.Tilesets);
		if (cut)
			Clear(ctx, "Cut selection");
		ctx.Status($"{(cut ? "Cut" : "Copied")} {sel.Count} tiles: they're the stamp now. Ctrl+V pastes into a selection, or use the Brush.");
		Changed(ctx);
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (ctx.Map is not { } d)
			return;
		int ts = d.TileSize;
		if (_dragStart is { } s)
		{
			var a = PixelArea.FromCorners(s.x, s.y, _dragEnd.x, _dragEnd.y);
			var r = new Rect(ctx.WorldToScreen(new Point(a.X * ts, a.Y * ts)), ctx.WorldToScreen(new Point(a.Right * ts, a.Bottom * ts)));
			dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(30, 53, 116, 240)), ToolPens.Shadow, r);
			dc.DrawRectangle(null, new Pen(Brushes.White, 1.25, new DashStyle([4, 3], 0)), r);
			ToolDraw.Label(dc, $"{a.Width} × {a.Height}", ctx.WorldToScreen(ctx.MouseWorld));
		}
		if (Selection(ctx) is { } cells)
		{
			// a faint fill on every cell, and an outline along the selection's edges
			var fill = new SolidColorBrush(Color.FromArgb(34, 53, 116, 240));
			var edge = new Pen(Brushes.White, 1.25, new DashStyle([4, 3], 0));
			var geometry = new StreamGeometry();
			using (var g = geometry.Open())
				foreach (var (x, y) in cells)
				{
					var tl = ctx.WorldToScreen(new Point(x * ts, y * ts));
					var br = ctx.WorldToScreen(new Point((x + 1) * ts, (y + 1) * ts));
					dc.FillRectangle(fill, new Rect(tl, br));
					void Line(Point a, Point b)
					{
						g.BeginFigure(a, false);
						g.LineTo(b);
						g.EndFigure(false);
					}
					if (!cells.Contains((x, y - 1)))
						Line(tl, new Point(br.X, tl.Y));
					if (!cells.Contains((x, y + 1)))
						Line(new Point(tl.X, br.Y), br);
					if (!cells.Contains((x - 1, y)))
						Line(tl, new Point(tl.X, br.Y));
					if (!cells.Contains((x + 1, y)))
						Line(new Point(br.X, tl.Y), br);
				}
			dc.DrawGeometry(null, ToolPens.Shadow, geometry);
			dc.DrawGeometry(null, edge, geometry);
		}
		else if (_dragStart == null && ctx.MouseInside)
		{
			var (cx, cy) = ctx.Cell;
			ctx.OutlineCells(dc, cx, cy);
		}
	}
}
