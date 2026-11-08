using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Plugins;

using TileSharp.Core.Structures;

namespace TileSharp.Structures;

/// <summary>Which structure is being placed or edited (shared by the tool, the window and the commands).</summary>
public static class StructureSelection
{
	static string? _id;

	public static string? Id
	{
		get => _id;
		set
		{
			if (_id == value)
				return;
			_id = value;
			Changed?.Invoke();
		}
	}

	public static event Action? Changed;

	public static Structure? Current(Project? project) => project == null ? null : StructureLibrary.For(project).Find(Id);
}

/// <summary>
/// Places the selected structure on a structure layer: click to place (the preview shows where), drag a
/// placement to move it, right-click a placement to remove it.
/// </summary>
public sealed class PlaceStructureTool : MapTool
{
	public const string ToolId = "tilesharp.structures.place";

	Placement? _dragging;
	int _fromX, _fromY, _grabX, _grabY;

	public override string Id => ToolId;
	public override string DisplayName => "Place structure";
	public override string Icon => StructureLayerType.IconData;
	public override string Group => "structures";
	public override Key? Shortcut => Key.U;
	public override bool UsesRightButton => true;
	public override bool WorksOn(Layer? layer) => layer is StructureLayer;

	public override string Hint(EditorContext ctx) => StructureSelection.Current(ctx.Project) is { } s
		? $"Click to place \"{s.Name}\". Drag a placement to move it, right-click to remove it."
		: "Pick or build a structure in the Structures window first.";

	public override IEnumerable<Setting> Options(EditorContext ctx)
	{
		if (ctx.Project is not { } project)
			yield break;
		var library = StructureLibrary.For(project);
		if (library.Structures.Count == 0)
			yield break;
		yield return new Setting("Structure", SettingKind.Choice,
			() => StructureSelection.Current(project)?.Name,
			v => StructureSelection.Id = library.Structures.FirstOrDefault(s => s.Name == (string?)v)?.Id)
		{
			Choices = library.Structures.Select(s => s.Name).ToList(),
		};
	}

	/// <summary>Top-left cell for placing <paramref name="s"/> with the pointer at its centre.</summary>
	static (int x, int y) Origin(ToolContext ctx, Structure s)
	{
		var (cx, cy) = ctx.Cell;
		return (cx - (s.Width - 1) / 2, cy - (s.Height - 1) / 2);
	}

	/// <summary>The topmost placement covering a cell (wraps on wrapping axes).</summary>
	static Placement? HitTest(ToolContext ctx, StructureLayer layer, int cx, int cy)
	{
		var map = ctx.Map!;
		var library = StructureLibrary.For(ctx.Project!);
		for (int i = layer.Placements.Count - 1; i >= 0; i--)
		{
			var p = layer.Placements[i];
			if (library.Find(p.StructureId) is not { } s)
				continue;
			int dx = map.WrapX ? Image32.Mod(cx - p.X, map.Width) : cx - p.X;
			int dy = map.WrapY ? Image32.Mod(cy - p.Y, map.Height) : cy - p.Y;
			if (dx >= 0 && dy >= 0 && dx < s.Width && dy < s.Height)
				return p;
		}
		return null;
	}

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (ctx.ActiveLayer is not StructureLayer layer || !ctx.CanEdit(layer) || ctx.Project is not { } project)
			return;
		var (cx, cy) = ctx.Cell;
		var library = StructureLibrary.For(project);
		var hit = HitTest(ctx, layer, cx, cy);
		if (input.Right)
		{
			if (hit != null)
				ctx.Execute(new PlacementCommand(layer, hit, add: false, library.Find(hit.StructureId), "Remove structure"));
			return;
		}
		if (hit != null)
		{
			// drag an existing placement
			_dragging = hit;
			(_fromX, _fromY) = (hit.X, hit.Y);
			(_grabX, _grabY) = (cx - hit.X, cy - hit.Y);
			StructureSelection.Id = hit.StructureId;
			return;
		}
		if (StructureSelection.Current(project) is not { } s)
		{
			ctx.Status("Pick or build a structure in the Structures window first.");
			return;
		}
		var (x, y) = Origin(ctx, s);
		var map = ctx.Map!;
		if (map.WrapX)
			x = Image32.Mod(x, map.Width);
		if (map.WrapY)
			y = Image32.Mod(y, map.Height);
		ctx.Execute(new PlacementCommand(layer, new Placement { StructureId = s.Id, X = x, Y = y }, add: true, s, $"Place {s.Name}"));
	}

	public override void Move(ToolContext ctx, ToolInput input)
	{
		if (_dragging is not { } p || ctx.Editor is not { } editor || ctx.Project is not { } project)
			return;
		var (cx, cy) = ctx.Cell;
		int nx = cx - _grabX, ny = cy - _grabY;
		if (nx == p.X && ny == p.Y)
			return;
		var s = StructureLibrary.For(project).Find(p.StructureId);
		int w = s?.Width ?? 1, h = s?.Height ?? 1, ts = ctx.Map!.TileSize;
		editor.InvalidateRect((p.X - 1) * ts, (p.Y - 1) * ts, (w + 2) * ts, (h + 2) * ts);
		(p.X, p.Y) = (nx, ny);
		editor.InvalidateRect((p.X - 1) * ts, (p.Y - 1) * ts, (w + 2) * ts, (h + 2) * ts);
	}

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_dragging is not { } p || ctx.Map is not { } map || ctx.Project is not { } project)
			return;
		_dragging = null;
		// keep placements inside the map along wrapping axes
		int x = map.WrapX ? Image32.Mod(p.X, map.Width) : p.X, y = map.WrapY ? Image32.Mod(p.Y, map.Height) : p.Y;
		(p.X, p.Y) = (_fromX, _fromY);
		if ((x, y) != (_fromX, _fromY))
			ctx.Execute(new MovePlacementCommand(p, _fromX, _fromY, x, y, StructureLibrary.For(project).Find(p.StructureId)));
		else
			ctx.Editor?.InvalidateAll();
	}

	public override void Cancel(ToolContext ctx)
	{
		if (_dragging is { } p)
		{
			(p.X, p.Y) = (_fromX, _fromY);
			ctx.Editor?.InvalidateAll();
		}
		_dragging = null;
	}

	/// <summary>A see-through preview of the structure under the pointer.</summary>
	public override void RenderWorld(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside || _dragging != null || ctx.ActiveLayer is not StructureLayer layer || ctx.Project is not { } project
		    || ctx.Session is not { } session || StructureSelection.Current(project) is not { } s)
			return;
		var (cx, cy) = ctx.Cell;
		if (HitTest(ctx, layer, cx, cy) != null)
			return; // over a placement: clicking drags it, so don't suggest placing
		var (x, y) = Origin(ctx, s);
		int ts = ctx.Map!.TileSize;
		var bmp = StructureWindow.Thumbnail(s, project, session);
		if (bmp != null)
			using (dc.PushOpacity(0.6))
				dc.DrawImage(bmp, new Rect(x * ts, y * ts, s.Width * ts, s.Height * ts));
		dc.DrawRectangle(null, new Pen(ToolPens.Cursor.Brush, 1 / ctx.Zoom), new Rect(x * ts, y * ts, s.Width * ts, s.Height * ts));
	}

	/// <summary>Outlines the placement under the pointer (what a click or right-click acts on).</summary>
	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside || ctx.ActiveLayer is not StructureLayer layer || ctx.Project is not { } project)
			return;
		var (cx, cy) = ctx.Cell;
		var p = _dragging ?? HitTest(ctx, layer, cx, cy);
		if (p == null || StructureLibrary.For(project).Find(p.StructureId) is not { } s)
			return;
		// the copy nearest the pointer on wrapping maps
		var map = ctx.Map!;
		int px = p.X + (map.WrapX ? (int)Math.Round((cx - p.X - s.Width / 2.0) / map.Width) * map.Width : 0);
		int py = p.Y + (map.WrapY ? (int)Math.Round((cy - p.Y - s.Height / 2.0) / map.Height) * map.Height : 0);
		var tl = ctx.WorldToScreen(new Point(px * map.TileSize, py * map.TileSize));
		var r = new Rect(tl, new Size(s.Width * map.TileSize * ctx.Zoom, s.Height * map.TileSize * ctx.Zoom));
		dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 2), r);
	}
}
