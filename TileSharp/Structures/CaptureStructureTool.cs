using Avalonia;
using Avalonia.Media;
using TileSharp.Core.Model;
using TileSharp.Core.Structures;
using TileSharp.Plugins;

namespace TileSharp.Structures;

/// <summary>
/// Drag a rectangle over the map: its terrain (from the topmost visible terrain layer) and tiles
/// (topmost visible tile per cell) become a new structure, e.g. a lake you painted, ready to place again.
/// The terrain along the selection's edge counts as the surroundings and is left out.
/// </summary>
public sealed class CaptureStructureTool : MapTool
{
	public const string ToolId = "tilesharp.structures.capture";

	(int x, int y)? _start;

	public override string Id => ToolId;
	public override string DisplayName => "Capture structure";
	public override string Icon => "M2.5,5 V2.5 H5 M11,2.5 H13.5 V5 M13.5,11 V13.5 H11 M5,13.5 H2.5 V11 M5,11 V7.5 L8,5 L11,7.5 V11 Z";
	public override string Group => "structures";
	public override bool WorksOn(Layer? layer) => layer is TerrainLayer or TileLayer or StructureLayer;
	public override string Hint(EditorContext ctx) => "Drag over the map to turn that area's terrain and tiles into a structure.";

	(int x, int y, int w, int h) Rect(ToolContext ctx)
	{
		var (cx, cy) = ctx.Cell;
		var (sx, sy) = _start ?? (cx, cy);
		return (Math.Min(cx, sx), Math.Min(cy, sy), Math.Abs(cx - sx) + 1, Math.Abs(cy - sy) + 1);
	}

	public override void Press(ToolContext ctx, ToolInput input) => _start = ctx.Cell;

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_start == null || ctx.Map is not { } map || ctx.Project is not { } project)
			return;
		var (x0, y0, w, h) = Rect(ctx);
		_start = null;
		var library = StructureLibrary.For(project);
		var s = new Structure { Id = library.NewId("captured"), Name = $"Captured {library.Structures.Count + 1}" };
		string? left = null;
		s.Resize(w, h);

		// terrain: the topmost visible terrain layer
		if (map.Layers.AsEnumerable().Reverse().OfType<TerrainLayer>().FirstOrDefault(l => l.IsShown) is { } terrain)
		{
			s.TerrainSetId = terrain.TerrainSetId;
			for (int y = 0; y <= h; y++)
				for (int x = 0; x <= w; x++)
					if (map.TryVertexIndex(x0 + x, y0 + y, out int vi))
						s.SetCorner(x, y, terrain.Corners[vi]);
			// the terrain that runs along the edge of the selection is the surroundings (the grass around a lake):
			// leave it out, so the structure blends into wherever it's placed
			var border = new List<byte>();
			for (int x = 0; x <= w; x++)
			{
				border.Add(s.Corner(x, 0));
				border.Add(s.Corner(x, h));
			}
			for (int y = 1; y < h; y++)
			{
				border.Add(s.Corner(0, y));
				border.Add(s.Corner(w, y));
			}
			var surrounding = border.Where(c => c != 0).GroupBy(c => c).OrderByDescending(g => g.Count()).FirstOrDefault();
			if (surrounding != null && surrounding.Count() * 2 >= border.Count)
			{
				for (int i = 0; i < s.Corners.Length; i++)
					if (s.Corners[i] == surrounding.Key)
						s.Corners[i] = 0;
				left = project.TerrainSet(s.TerrainSetId)?.Terrains.ElementAtOrDefault(surrounding.Key - 1)?.Name;
			}
			if (!s.HasTerrain)
				s.TerrainSetId = null;
		}
		// tiles: per cell, the topmost visible tile layer that has one
		var tileLayers = map.Layers.AsEnumerable().Reverse().OfType<TileLayer>().Where(l => l.IsShown).ToList();
		for (int y = 0; y < h; y++)
			for (int x = 0; x < w; x++)
				foreach (var tl in tileLayers)
				{
					uint c = map.GetTile(tl, x0 + x, y0 + y);
					int set = TileLayer.SetOf(c);
					if (c == 0 || set < 0 || set >= tl.Tilesets.Count)
						continue;
					s[x, y] = s.MakeCell(tl.Tilesets[set], TileLayer.TileOf(c), (c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
					break;
				}

		if (!s.HasTerrain && s.TileCount == 0)
		{
			ctx.Status("That area has no terrain or tiles to capture.");
			return;
		}
		StructureCommands.Add(ctx, library, s);
		ctx.Main.OpenPluginWindow(StructureCommands.WindowId);
		if (left != null)
			ctx.Status($"Captured \"{s.Name}\" ({w} × {h}). The surrounding {left} was left out, so it blends in wherever you place it.");
	}

	public override void Cancel(ToolContext ctx) => _start = null;

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside || ctx.Map is not { } map)
			return;
		var (x, y, w, h) = Rect(ctx);
		var tl = ctx.WorldToScreen(new Point(x * map.TileSize, y * map.TileSize));
		var r = new Rect(tl, new Size(w * map.TileSize * ctx.Zoom, h * map.TileSize * ctx.Zoom));
		dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 53, 116, 240)), ToolPens.Shadow, r);
		dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#3574F0")), 1.5, new DashStyle([4, 3], 0)), r);
		if (_start != null)
		{
			var text = new FormattedText($"{w} × {h}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 12, Brushes.White);
			dc.FillRectangle(new SolidColorBrush(Color.FromArgb(200, 30, 31, 34)), new Rect(r.X, r.Y - text.Height - 6, text.Width + 10, text.Height + 4), 4);
			dc.DrawText(text, new Point(r.X + 5, r.Y - text.Height - 4));
		}
	}
}
