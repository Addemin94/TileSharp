using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Plugins;

namespace TileSharp.Samples.Collision;

/// <summary>Entry point: TileSharp creates this class and calls Register once.</summary>
public sealed class CollisionPlugin : IPlugin
{
	public void Register(PluginRegistry registry)
	{
		registry.AddLayerType(new CollisionLayerType());
		// the brush gets a mode of its own in the tool palette
		registry.AddToolGroup(new ToolGroup
		{
			Id = "collision", Title = "Collision", Icon = CollisionBrush.IconData,
			Description = "Paint which cells are solid",
		});
		registry.AddTool(new CollisionBrush());
		registry.AddExporter(new CollisionCsvExporter());
		registry.AddImporter(new CollisionCsvImporter());
		registry.AddTemplate(new ArenaTemplate());
		registry.AddCommand(new PluginCommand
		{
			Id = "sample.clear-collision",
			Title = "Clear Collision Layer",
			Gesture = "Ctrl+Shift+K",
			CanRun = ctx => ctx.ActiveLayer is CollisionLayer,
			Run = ctx =>
			{
				var layer = (CollisionLayer)ctx.ActiveLayer!;
				var before = (bool[])layer.Solid.Clone();
				ctx.Execute(new ActionCommand("Clear collision", () => Array.Clear(layer.Solid), () => before.CopyTo(layer.Solid, 0)));
				return Task.CompletedTask;
			},
		});
		registry.AddCommand(new PluginCommand
		{
			Id = "sample.scatter",
			Title = "Scatter Selected Sprite…",
			CanRun = ctx => ctx.ActiveLayer is ObjectLayer && ctx.Palette.SelectedSprite != null,
			Run = async ctx =>
			{
				if (await ctx.AskText("Scatter sprites", "How many?", "20") is not { } text || !int.TryParse(text, out int count) || count <= 0)
					return;
				var map = ctx.Map!;
				var layer = (ObjectLayer)ctx.ActiveLayer!;
				var rng = new Random();
				var commands = new List<IEditCommand>();
				for (int i = 0; i < Math.Min(count, 1000); i++)
				{
					var o = map.NewObject(ObjectKind.Sprite, rng.Next(map.PixelWidth), rng.Next(map.PixelHeight));
					o.Sprite = ctx.Palette.SelectedSprite!.Path;
					o.Flip = rng.Next(2) == 0;
					commands.Add(new AddObjectCommand(layer, o));
				}
				ctx.Execute(new CompositeCommand($"Scatter {commands.Count} sprites", commands));
				ctx.Status($"Scattered {commands.Count} sprites");
			},
		});
		registry.AddToolWindow(new ToolWindow
		{
			Id = "sample.stats",
			Title = "Map Stats",
			Icon = "M2.5,13.5 V8.5 M6.5,13.5 V3.5 M10.5,13.5 V6.5 M14,13.5 H1.5",
			CreateContent = ctx => new MapStatsView(ctx),
		});
	}
}

// ------------------------------------------------------------------------------ the layer

/// <summary>Which cells are solid. A plugin layer is any subclass of Layer with a unique TypeName.</summary>
public sealed class CollisionLayer : Layer
{
	public const string Type = "sample.collision";
	public override string TypeName => Type;
	public bool[] Solid { get; set; } = [];
	public Rgba Color { get; set; } = Rgba.Parse("#db5c5c99");
}

public sealed class CollisionLayerType : LayerType
{
	public override string Id => CollisionLayer.Type;
	public override string DisplayName => "Collision layer";
	// a little block with a slash: path data works as well as built-in icon names
	public override string Icon => "M2.5,2.5 H13.5 V13.5 H2.5 Z M2.5,13.5 L13.5,2.5";
	public override Type LayerClass => typeof(CollisionLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return new CollisionLayer { Name = "Collision", Solid = new bool[map.Width * map.Height] };
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		var c = (CollisionLayer)layer;
		w.WriteString("tint", c.Color.ToHex());
		w.WriteString("solid", Convert.ToBase64String(c.Solid.Select(b => b ? (byte)1 : (byte)0).ToArray()));
	}

	public override Layer Read(JsonElement e, MapDocument map)
	{
		var bytes = e.TryGetProperty("solid", out var s) ? Convert.FromBase64String(s.GetString() ?? "") : [];
		var solid = new bool[map.Width * map.Height];
		for (int i = 0; i < Math.Min(bytes.Length, solid.Length); i++)
			solid[i] = bytes[i] != 0;
		return new CollisionLayer
		{
			Solid = solid,
			Color = e.TryGetProperty("tint", out var t) ? Rgba.Parse(t.GetString() ?? "#db5c5c99") : Rgba.Parse("#db5c5c99"),
		};
	}

	/// <summary>Solid cells get the tint with diagonal hatching, so the ground stays readable underneath.</summary>
	public override void Render(Layer layer, LayerRenderContext ctx)
	{
		var c = (CollisionLayer)layer;
		var map = ctx.Map;
		int ts = map.TileSize;
		int cx0 = (int)Math.Floor(ctx.WorldX / (double)ts), cy0 = (int)Math.Floor(ctx.WorldY / (double)ts);
		int cx1 = (int)Math.Floor((ctx.WorldX + ctx.Target.Width - 1) / (double)ts), cy1 = (int)Math.Floor((ctx.WorldY + ctx.Target.Height - 1) / (double)ts);
		var faint = c.Color with { A = (byte)(c.Color.A / 3) };
		for (int cy = cy0; cy <= cy1; cy++)
			for (int cx = cx0; cx <= cx1; cx++)
			{
				if (!map.TryCellIndex(cx, cy, out int i) || !c.Solid[i])
					continue;
				for (int y = 0; y < ts; y++)
					for (int x = 0; x < ts; x++)
					{
						int px = cx * ts + x - ctx.WorldX, py = cy * ts + y - ctx.WorldY;
						if (px < 0 || py < 0 || px >= ctx.Target.Width || py >= ctx.Target.Height)
							continue;
						bool line = (x + y) % 6 < 2 || x == 0 || y == 0 || x == ts - 1 || y == ts - 1;
						ctx.Target.Blend(px, py, line ? c.Color : faint);
					}
			}
	}

	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		w.WriteNumber("width", ctx.Map.Width);
		w.WriteNumber("height", ctx.Map.Height);
		w.WriteStartArray("solid");
		foreach (var b in ((CollisionLayer)layer).Solid)
			w.WriteNumberValue(b ? 1 : 0);
		w.WriteEndArray();
	}

	public override void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
		var c = (CollisionLayer)layer;
		var solid = new bool[map.Width * map.Height];
		for (int y = 0; y < oldHeight; y++)
			for (int x = 0; x < oldWidth; x++)
			{
				int nx = x + offsetX, ny = y + offsetY;
				if (nx >= 0 && ny >= 0 && nx < map.Width && ny < map.Height)
					solid[ny * map.Width + nx] = c.Solid[y * oldWidth + x];
			}
		c.Solid = solid;
	}

	public override object? SaveState(Layer layer) => ((CollisionLayer)layer).Solid;
	public override void RestoreState(Layer layer, object state) => ((CollisionLayer)layer).Solid = (bool[])state;

	public override IEnumerable<Setting> Settings(Layer layer, Project project)
	{
		var c = (CollisionLayer)layer;
		yield return new Setting("Tint", SettingKind.Color, () => c.Color.ToHex(), v => c.Color = Rgba.Parse((string)v!));
		yield return Setting.Text($"{c.Solid.Count(b => b)} solid cells. Paint with the collision brush (K); right button erases.");
	}

	public override string Describe(Layer layer, Project project) => $"{((CollisionLayer)layer).Solid.Count(b => b)} solid cells";
}

/// <summary>Cells changed by one brush stroke: one undo step that redraws only those cells.</summary>
sealed class CollisionStroke(CollisionLayer layer, string name) : IEditCommand, IDirtyCells
{
	readonly Dictionary<int, (bool before, bool after)> _changes = new();
	int _width;

	public string Name => name;
	public int Count => _changes.Count;

	public bool Set(MapDocument map, int cx, int cy, bool solid)
	{
		if (!map.TryCellIndex(cx, cy, out int i) || layer.Solid[i] == solid)
			return false;
		_width = map.Width;
		_changes[i] = _changes.TryGetValue(i, out var c) ? (c.before, solid) : (layer.Solid[i], solid);
		layer.Solid[i] = solid;
		return true;
	}

	public void Do()
	{
		foreach (var (i, c) in _changes)
			layer.Solid[i] = c.after;
	}

	public void Undo()
	{
		foreach (var (i, c) in _changes)
			layer.Solid[i] = c.before;
	}

	public IEnumerable<(int x, int y, int w, int h)> DirtyCells => _changes.Keys.Select(i => (i % _width, i / _width, 1, 1));
}

// ------------------------------------------------------------------------------ the tool

public sealed class CollisionBrush : MapTool
{
	CollisionStroke? _stroke;
	bool _erase;

	public override string Id => "sample.collision-brush";
	public override string DisplayName => "Collision brush";
	public const string IconData = "M2.5,2.5 H13.5 V13.5 H2.5 Z M5,8 H11 M8,5 V11";
	public override string Icon => IconData;
	public override string Group => "collision";
	public override Key? Shortcut => Key.K;
	public override bool UsesRightButton => true;
	public override bool WorksOn(Layer? layer) => layer is CollisionLayer;
	public override string Hint(EditorContext ctx) => "Paint solid cells; the right button (or Shift) erases. [ ] change the size.";

	public override IEnumerable<Setting> Options(EditorContext ctx) =>
		[new Setting("Size", SettingKind.Int, () => ctx.BrushSize, v => ctx.BrushSize = Convert.ToInt32(v)) { Min = 0, Max = 8 }];

	public override void Press(ToolContext ctx, ToolInput input)
	{
		if (ctx.ActiveLayer is not CollisionLayer layer || !ctx.CanEdit(layer))
			return;
		_erase = input.Right || input.Shift;
		_stroke = new CollisionStroke(layer, _erase ? "Erase collision" : "Paint collision");
		Dab(ctx);
	}

	public override void Move(ToolContext ctx, ToolInput input) => Dab(ctx);

	public override void Release(ToolContext ctx, ToolInput input)
	{
		if (_stroke is { Count: > 0 })
			ctx.Record(_stroke);
		_stroke = null;
	}

	public override void Cancel(ToolContext ctx) => _stroke = null;

	void Dab(ToolContext ctx)
	{
		if (_stroke == null || ctx.Map is not { } map || ctx.Editor is not { } editor)
			return;
		var (cx, cy) = ctx.Cell;
		bool changed = false;
		foreach (var (x, y) in TerrainEditing.Brush(cx, cy, ctx.BrushSize))
			changed |= _stroke.Set(map, x, y, !_erase);
		if (changed)
			editor.InvalidateRect((cx - ctx.BrushSize - 1) * map.TileSize, (cy - ctx.BrushSize - 1) * map.TileSize,
				(2 * ctx.BrushSize + 3) * map.TileSize, (2 * ctx.BrushSize + 3) * map.TileSize);
	}

	public override void RenderOverlay(ToolContext ctx, DrawingContext dc)
	{
		if (!ctx.MouseInside)
			return;
		var (cx, cy) = ctx.Cell;
		foreach (var (x, y) in TerrainEditing.Brush(cx, cy, ctx.BrushSize))
			ctx.OutlineCells(dc, x, y);
	}
}

// ------------------------------------------------------------------------------ export / import

/// <summary>Collision as CSV: one row per map row, 1 for solid.</summary>
public sealed class CollisionCsvExporter : IExporter
{
	public string Id => "sample.collision-csv";
	public string DisplayName => "Collision (CSV)";
	public string Description => "solid cells of the first collision layer as CSV";
	public string DefaultPath => "export/{map}_collision.csv";
	public IEnumerable<ExporterOption> Options => [new ExporterOption("solid", "Solid", SettingKind.Text, "1")];

	public IEnumerable<ExportFile> Export(ExportContext ctx)
	{
		var layer = ctx.Map.Layers.OfType<CollisionLayer>().FirstOrDefault();
		var solid = ctx.Option("solid", "1");
		var sb = new StringBuilder();
		for (int y = 0; y < ctx.Map.Height; y++)
		{
			for (int x = 0; x < ctx.Map.Width; x++)
			{
				if (x > 0)
					sb.Append(',');
				sb.Append(layer?.Solid[y * ctx.Map.Width + x] == true ? solid : "0");
			}
			sb.Append('\n');
		}
		return [new ExportFile(ctx.Path, Encoding.UTF8.GetBytes(sb.ToString()))];
	}
}

/// <summary>Imports a CSV of 0s and non-0s as a map with a collision layer.</summary>
public sealed class CollisionCsvImporter : IMapImporter
{
	public string Id => "sample.collision-csv";
	public string DisplayName => "Collision grid (CSV)";
	public IReadOnlyList<string> Extensions => ["csv"];

	public MapDocument Import(byte[] data, string fileName, ImportContext ctx)
	{
		var rows = Encoding.UTF8.GetString(data).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(r => r.Split(',').Select(c => c.Trim()).ToArray()).ToList();
		if (rows.Count == 0)
			throw new InvalidDataException("The CSV is empty");
		int w = rows.Max(r => r.Length), h = rows.Count;
		var map = new MapDocument(w, h) { Name = Path.GetFileNameWithoutExtension(fileName), TileSize = 16 };
		var layer = new CollisionLayer { Name = "Collision", Solid = new bool[w * h] };
		for (int y = 0; y < h; y++)
			for (int x = 0; x < rows[y].Length; x++)
				layer.Solid[y * w + x] = rows[y][x] is not ("0" or "");
		if (ctx.Project.TerrainSets.FirstOrDefault() is { } set)
		{
			var ground = map.NewTerrainLayer("Ground", set.Id);
			Array.Fill(ground.Corners, (byte)1);
			map.Layers.Add(ground);
		}
		map.Layers.Add(layer);
		return map;
	}
}

// ------------------------------------------------------------------------------ template

public sealed class ArenaTemplate : IProjectTemplate
{
	public string Id => "sample.arena";
	public string DisplayName => "Arena (sample plugin)";
	public string Description => "A walled arena with a collision layer, from the Collision sample plugin.";
	public string Icon => "M2.5,2.5 H13.5 V13.5 H2.5 Z M2.5,13.5 L13.5,2.5";
	public int Order => 50;

	public (Project project, List<ExportFile> files) Create(string projectName)
	{
		var project = Project.CreateDefault(projectName);
		project.ExportProfiles[0].Steps.Add(new ExportStep { Kind = "sample.collision-csv", Path = "export/{map}_collision.csv" });
		var map = new MapDocument(24, 16) { Id = "arena", Name = "Arena", TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", project.TerrainSets[0].Id);
		Array.Fill(ground.Corners, (byte)1);
		map.Layers.Add(ground);
		var walls = new CollisionLayer { Name = "Collision", Solid = new bool[map.Width * map.Height] };
		for (int y = 0; y < map.Height; y++)
			for (int x = 0; x < map.Width; x++)
				walls.Solid[y * map.Width + x] = x == 0 || y == 0 || x == map.Width - 1 || y == map.Height - 1;
		map.Layers.Add(walls);
		map.Layers.Add(new ObjectLayer { Name = "Objects" });
		return (project, [new ExportFile(Project.FileName, ProjectFile.Write(project)), new ExportFile("maps/arena.tsmap", MapFile.Write(map))]);
	}
}

// ------------------------------------------------------------------------------ tool window

/// <summary>A tool window is any Avalonia control; this one follows the open map.</summary>
sealed class MapStatsView : StackPanel
{
	readonly EditorContext _ctx;
	readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 22 };

	public MapStatsView(EditorContext ctx)
	{
		_ctx = ctx;
		Margin = new Thickness(14, 10);
		Spacing = 8;
		Children.Add(_text);
		ctx.Main.Redraw += Update;
		ctx.Main.PropertyChanged += (_, _) => Update();
		Update();
	}

	void Update()
	{
		if (_ctx.Map is not { } map)
		{
			_text.Text = "Open a map.";
			return;
		}
		int sprites = map.AllObjects.Count(o => o.Kind == ObjectKind.Sprite);
		int solid = map.Layers.OfType<CollisionLayer>().Sum(l => l.Solid.Count(b => b));
		int tiles = map.LayersOf<TileLayer>().Sum(l => l.Cells.Count(c => c != 0));
		_text.Text = string.Join("\n",
			$"{map.Name}: {map.Width} × {map.Height} cells",
			$"{map.Layers.Count} layers",
			$"{map.AllObjects.Count()} objects ({sprites} sprites)",
			$"{tiles} tiles placed",
			$"{solid} solid cells");
	}
}
