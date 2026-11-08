using Avalonia;
using Avalonia.Media;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Plugins;

/// <summary>The editor's own tools and modes, written against the same API as plugin tools.</summary>
internal static class BuiltInTools
{
	public static void Register()
	{
		const string owner = Registry.BuiltIn;
		EditorRegistry.AddToolGroup(owner, new ToolGroup
		{
			Id = ToolGroups.Draw, Title = "Draw", Icon = "I.Brush", Order = 0,
			Description = "Paint terrain and tiles: brush, lines, rectangles, ellipses, fill",
		});
		EditorRegistry.AddToolGroup(owner, new ToolGroup
		{
			Id = ToolGroups.Sprites, Title = "Sprites", Icon = "I.Sprite", Order = 10,
			Description = "Place sprites one by one, scatter them, or line them up",
		});
		EditorRegistry.AddToolGroup(owner, new ToolGroup
		{
			Id = ToolGroups.Shapes, Title = "Shapes", Icon = "I.Objects", Order = 20,
			Description = "Points, rectangles, circles, polygons and paths for your game: spawns, triggers, collision, routes",
		});
		EditorRegistry.AddToolGroup(owner, new ToolGroup
		{
			Id = ToolGroups.Structures, Title = "Structures", Icon = Core.Structures.StructureLayerType.IconData, Order = 30,
			Description = "Place reusable structures, or capture one from the map",
		});

		// draw: Select first, so a map opens on a tool that doesn't paint
		EditorRegistry.AddTool(owner, new SelectCellsTool());
		EditorRegistry.AddTool(owner, new PaintTool(erase: false));
		EditorRegistry.AddTool(owner, new PaintTool(erase: true));
		EditorRegistry.AddTool(owner, new ShapePaintTool(PaintShape.Line));
		EditorRegistry.AddTool(owner, new ShapePaintTool(PaintShape.Rect));
		EditorRegistry.AddTool(owner, new ShapePaintTool(PaintShape.Ellipse));
		EditorRegistry.AddTool(owner, new FillTool());
		EditorRegistry.AddTool(owner, PickTool.Instance);
		// sprites
		EditorRegistry.AddTool(owner, new SelectTool(shapes: false));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Sprite));
		EditorRegistry.AddTool(owner, new ScatterTool());
		EditorRegistry.AddTool(owner, new ScatterAreaTool());
		EditorRegistry.AddTool(owner, new SpriteLineTool());
		EditorRegistry.AddTool(owner, new SpriteEraserTool());
		// shapes
		EditorRegistry.AddTool(owner, new SelectTool(shapes: true));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Point));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Rect));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Circle));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Ellipse));
		EditorRegistry.AddTool(owner, new CreateObjectTool(ObjectKind.Text));
		EditorRegistry.AddTool(owner, new PlaceTemplateTool());
		EditorRegistry.AddTool(owner, new PolyTool(closed: true));
		EditorRegistry.AddTool(owner, new PolyTool(closed: false));
		// structures
		Structures.StructureCommands.RegisterBuiltIns();
	}

	internal static bool IsPaintable(Layer? layer) => layer is TerrainLayer or TileLayer;

	internal static Setting SizeOption(EditorContext ctx, string tooltip = "Brush size ([ and ])") =>
		Setting.Slider("Size", 0, 12, () => ctx.BrushSize, v => ctx.BrushSize = v, tooltip);

	internal static IEnumerable<Setting> StampOptions(EditorContext ctx) =>
	[
		Setting.Text($"Stamp {ctx.Palette.StampText}"),
		Setting.Button("", () => ctx.Palette.FlipStampCommand.Execute("x"), "I.Flip", "Flip horizontally (X)"),
		Setting.Button("", () => ctx.Palette.FlipStampCommand.Execute("y"), "M1.5,8 H14.5 M4,6 L12,2 V6 Z M4,10 L12,14 V10 Z", "Flip vertically (Y)"),
		Setting.Button("", () => ctx.Palette.TurnStampCommand.Execute("cw"), "I.Rotate", "Turn a quarter clockwise (Z; Shift+Z: anticlockwise)"),
	];

	/// <summary>The random-tiles toggle, and its density while it's on.</summary>
	internal static IEnumerable<Setting> RandomOptions()
	{
		yield return Setting.Toggle("I.Dice", "Random: every cell gets a random tile from the stamp (select several variations in the tileset)",
			() => DrawSettings.Random, v => DrawSettings.Random = v, refreshes: true);
		if (DrawSettings.Random)
			yield return Setting.Slider("Density %", 5, 100, () => DrawSettings.Density, v => DrawSettings.Density = v,
				"How many of the cells get a tile; lower scatters them");
	}
}

/// <summary>Options shared by the draw tools (they last for the session).</summary>
internal static class DrawSettings
{
	public static bool Random;
	public static int Density = 100;
	public static bool Filled = true;
	public static bool Erase;

	public static double DensityFraction => Math.Clamp(Density / 100.0, 0, 1);
}

/// <summary>Options shared by the sprite tools.</summary>
internal static class SpriteSettings
{
	public static int Radius = 48;
	public static int Amount = 3;
	public static int Spacing = 20;
	public static int Density = 60;
	public static int LineSpacing;
	public static bool RandomFlip = true;
	public static bool OnlySelected;
}

/// <summary>Small drawing helpers for tool previews (screen space).</summary>
internal static class ToolDraw
{
	static readonly Typeface Face = new("Inter");
	static readonly IBrush Back = new SolidColorBrush(Color.FromArgb(210, 30, 31, 34));

	/// <summary>A small label (e.g. "12 × 4") next to the pointer.</summary>
	public static void Label(DrawingContext dc, string text, Point at)
	{
		var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, Brushes.White);
		var r = new Rect(at.X + 14, at.Y + 14, ft.Width + 10, ft.Height + 4);
		dc.FillRectangle(Back, r, 4);
		dc.DrawText(ft, new Point(r.X + 5, r.Y + 2));
	}

	/// <summary>A circle outline (brush footprint).</summary>
	public static void Circle(DrawingContext dc, Point center, double radius)
	{
		dc.DrawEllipse(null, ToolPens.Shadow, center, radius, radius);
		dc.DrawEllipse(null, ToolPens.Cursor, center, radius, radius);
	}

	/// <summary>A rectangle outline with a faint accent fill (area being dragged).</summary>
	public static void Area(DrawingContext dc, Rect r)
	{
		dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(36, 53, 116, 240)), ToolPens.Shadow, r);
		dc.DrawRectangle(null, ToolPens.Cursor, r);
	}

	/// <summary>Shift held: lines snap to 0/45/90 degrees, boxes become squares.</summary>
	public static (int dx, int dy) Constrain(int dx, int dy, bool line)
	{
		if (line)
		{
			if (Math.Abs(dx) > 2 * Math.Abs(dy))
				return (dx, 0);
			if (Math.Abs(dy) > 2 * Math.Abs(dx))
				return (0, dy);
		}
		int m = Math.Max(Math.Abs(dx), Math.Abs(dy));
		return (Math.Sign(dx == 0 ? 1 : dx) * m, Math.Sign(dy == 0 ? 1 : dy) * m);
	}
}
