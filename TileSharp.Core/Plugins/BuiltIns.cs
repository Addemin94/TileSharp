using System.Text.Json;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Templates;

namespace TileSharp.Core.Plugins;

/// <summary>The core's own layer types, exporters and templates, registered like any plugin's.</summary>
internal static class BuiltIns
{
	public static void Register()
	{
		Registry.AddLayerType(Registry.BuiltIn, new TerrainLayerType());
		Registry.AddLayerType(Registry.BuiltIn, new TileLayerType());
		Registry.AddLayerType(Registry.BuiltIn, new ObjectLayerType());
		Registry.AddLayerType(Registry.BuiltIn, new ImageLayerType());
		Registry.AddLayerType(Registry.BuiltIn, new GroupLayerType());
		Registry.AddLayerType(Registry.BuiltIn, new Structures.StructureLayerType());
		Registry.AddImporter(Registry.BuiltIn, new Export.TiledImporter());
		Registry.AddExporter(Registry.BuiltIn, new ImageExporter());
		Registry.AddExporter(Registry.BuiltIn, new ThumbnailExporter());
		Registry.AddExporter(Registry.BuiltIn, new JsonExporter());
		Registry.AddExporter(Registry.BuiltIn, new TiledExporter());
		Registry.AddExporter(Registry.BuiltIn, new CollisionExporter());
		Registry.AddExporter(Registry.BuiltIn, new Export.TmxExporter());
		Registry.AddExporter(Registry.BuiltIn, new Export.LuaExporter());
		Registry.AddExporter(Registry.BuiltIn, new Export.CsvExporter());
		Registry.AddExporter(Registry.BuiltIn, new Export.GodotExporter());
		Registry.AddTemplate(Registry.BuiltIn, new StarterTemplate());
		Registry.AddTemplate(Registry.BuiltIn, new ShowcaseTemplate());
		Registry.AddTemplate(Registry.BuiltIn, new EmptyTemplate());
	}
}

// ------------------------------------------------------------------------------ layer types

internal sealed class TerrainLayerType : LayerType
{
	public override string Id => "terrain";
	public override string DisplayName => "Terrain layer";
	public override string Icon => "I.Terrain";
	public override Type LayerClass => typeof(TerrainLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		if (project.TerrainSets.FirstOrDefault() is not { } set)
		{
			error = "Create a terrain set in Project Settings first.";
			return null;
		}
		return map.NewTerrainLayer("Terrain", set.Id);
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		var t = (TerrainLayer)layer;
		w.WriteString("terrainSet", t.TerrainSetId);
		w.WriteString("corners", Convert.ToBase64String(t.Corners));
	}

	public override Layer Read(JsonElement e, MapDocument map)
	{
		var corners = Json.Str(e, "corners") is { } c ? Convert.FromBase64String(c) : [];
		if (corners.Length != map.CornersW * map.CornersH)
			corners = new byte[map.CornersW * map.CornersH];
		return new TerrainLayer { TerrainSetId = Json.Str(e, "terrainSet") ?? "", Corners = corners };
	}

	public override void Render(Layer layer, LayerRenderContext ctx) =>
		ctx.Renderer.RenderTerrain((TerrainLayer)layer, ctx.Target, ctx.WorldX, ctx.WorldY, ctx.Options);

	/// <summary>Each cell is the average of its four corners' terrain colours (textures by their average).</summary>
	public override void RenderOverview(Layer layer, OverviewContext ctx)
	{
		var t = (TerrainLayer)layer;
		if (ctx.Project.TerrainSet(t.TerrainSetId) is not { Terrains.Count: > 0 } set)
			return;
		var colors = set.Terrains.Select(def => def.SurfaceLook is { } surface ? surface.Color
			: def.Style == TerrainStyle.Animated ? def.Deep
			: def.Texture != null && ctx.Average(def.Texture, 0, 0, 4096, 4096) is { A: > 0 } avg ? avg with { A = 255 } : def.Color).ToArray();
		var map = ctx.Map;
		var (x0, y0, x1, y1) = ctx.Cells;
		for (int cy = y0; cy <= y1; cy++)
			for (int cx = x0; cx <= x1; cx++)
			{
				if (!map.HasCell(cx, cy))
					continue;
				int r = 0, g = 0, b = 0, n = 0;
				for (int k = 0; k < 4; k++)
				{
					byte v = map.GetCorner(t, cx + (k & 1), cy + (k >> 1));
					if (v == 0 || v > colors.Length)
						continue;
					var c = colors[v - 1];
					r += c.R;
					g += c.G;
					b += c.B;
					n++;
				}
				if (n > 0)
					ctx.Plot(cx, cy, new Rgba((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(n * 255 / 4)));
			}
	}

	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		var t = (TerrainLayer)layer;
		w.WriteString("terrainSet", t.TerrainSetId);
		w.WriteStartArray("terrains");
		foreach (var def in ctx.Project.TerrainSet(t.TerrainSetId)?.Terrains ?? [])
			w.WriteStringValue(def.Name);
		w.WriteEndArray();
		w.WriteNumber("cornersWidth", ctx.Map.CornersW);
		w.WriteNumber("cornersHeight", ctx.Map.CornersH);
		w.WriteStartArray("corners");
		foreach (var c in t.Corners)
			w.WriteNumberValue(c);
		w.WriteEndArray();
	}

	public override Layer Clone(Layer layer, MapDocument map)
	{
		var t = (TerrainLayer)layer;
		return Common(t, new TerrainLayer { TerrainSetId = t.TerrainSetId, Corners = (byte[])t.Corners.Clone() });
	}

	public override void BeforeWrapChange(Layer layer, MapDocument map, bool wrapX, bool wrapY)
	{
		// resample so the map looks identical right after the switch
		var t = (TerrainLayer)layer;
		int newW = wrapX ? map.Width : map.Width + 1, newH = wrapY ? map.Height : map.Height + 1;
		var grid = new byte[newW * newH];
		for (int y = 0; y < newH; y++)
			for (int x = 0; x < newW; x++)
				grid[y * newW + x] = map.GetCorner(t, x, y); // still the old wrap rules
		t.Corners = grid;
	}

	public override void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
		var t = (TerrainLayer)layer;
		int oldCW = map.WrapX ? oldWidth : oldWidth + 1, oldCH = map.WrapY ? oldHeight : oldHeight + 1;
		var corners = new byte[map.CornersW * map.CornersH];
		for (int y = 0; y < oldCH; y++)
			for (int x = 0; x < oldCW; x++)
			{
				int nx = x + offsetX, ny = y + offsetY;
				if (nx >= 0 && ny >= 0 && nx < map.CornersW && ny < map.CornersH && y * oldCW + x < t.Corners.Length)
					corners[ny * map.CornersW + nx] = t.Corners[y * oldCW + x];
			}
		t.Corners = corners;
	}

	public override object? SaveState(Layer layer) => ((TerrainLayer)layer).Corners;
	public override void RestoreState(Layer layer, object state) => ((TerrainLayer)layer).Corners = (byte[])state;

	public override IEnumerable<string> AssetPaths(Layer layer, Project project) =>
		project.TerrainSet(((TerrainLayer)layer).TerrainSetId) is { } set
			? set.Terrains.Select(d => d.Texture).OfType<string>().Concat(set.TileImages)
			: [];

	public override string Describe(Layer layer, Project project) => project.TerrainSet(((TerrainLayer)layer).TerrainSetId)?.Name ?? "Terrain";

	internal static Layer Common(Layer from, Layer to)
	{
		to.Name = from.Name;
		to.Visible = from.Visible;
		to.Locked = from.Locked;
		to.Opacity = from.Opacity;
		to.Properties = from.Properties.Clone();
		return to;
	}
}

internal sealed class TileLayerType : LayerType
{
	public override string Id => "tiles";
	public override string DisplayName => "Tile layer";
	public override string Icon => "I.Tiles";
	public override Type LayerClass => typeof(TileLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return map.NewTileLayer("Tiles");
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		var tl = (TileLayer)layer;
		w.WriteStartArray("tilesets");
		foreach (var id in tl.Tilesets)
			w.WriteStringValue(id);
		w.WriteEndArray();
		w.WriteString("cells", Convert.ToBase64String(MapFile.PackCells(tl.Cells)));
	}

	public override Layer Read(JsonElement e, MapDocument map)
	{
		var tl = new TileLayer();
		foreach (var id in Json.Array(e, "tilesets"))
			tl.Tilesets.Add(id.GetString() ?? "");
		var cells = Json.Str(e, "cells") is { } cs ? MapFile.UnpackCells(Convert.FromBase64String(cs)) : [];
		tl.Cells = cells.Length == map.Width * map.Height ? cells : new uint[map.Width * map.Height];
		return tl;
	}

	public override void Render(Layer layer, LayerRenderContext ctx) =>
		ctx.Renderer.RenderTiles((TileLayer)layer, ctx.Target, ctx.WorldX, ctx.WorldY, ctx.Options);

	/// <summary>Each cell is its tile's average colour.</summary>
	public override void RenderOverview(Layer layer, OverviewContext ctx)
	{
		var tl = (TileLayer)layer;
		var sets = tl.Tilesets.Select(id => ctx.Project.Tileset(id)).ToArray();
		var map = ctx.Map;
		var (x0, y0, x1, y1) = ctx.Cells;
		for (int cy = y0; cy <= y1; cy++)
			for (int cx = x0; cx <= x1; cx++)
			{
				if (!map.TryCellIndex(cx, cy, out int i) || tl.Cells[i] is var cell && cell == 0)
					continue;
				int si = TileLayer.SetOf(cell), id = TileLayer.TileOf(cell);
				if (si < 0 || si >= sets.Length || sets[si] is not { } ts || ts.Source(id, ctx.Assets) is not { } src)
					continue;
				ctx.Plot(cx, cy, ctx.Average(src.Image, src.X, src.Y, src.Width, src.Height));
			}
	}

	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		var tl = (TileLayer)layer;
		w.WriteStartArray("data");
		foreach (var cell in tl.Cells)
			w.WriteNumberValue(ctx.Gids.Gid(tl, cell));
		w.WriteEndArray();
	}

	public override Layer Clone(Layer layer, MapDocument map)
	{
		var tl = (TileLayer)layer;
		var copy = new TileLayer { Cells = (uint[])tl.Cells.Clone() };
		copy.Tilesets.AddRange(tl.Tilesets);
		return TerrainLayerType.Common(tl, copy);
	}

	public override void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
		var tl = (TileLayer)layer;
		var cells = new uint[map.Width * map.Height];
		for (int y = 0; y < oldHeight; y++)
			for (int x = 0; x < oldWidth; x++)
			{
				int nx = x + offsetX, ny = y + offsetY;
				if (nx >= 0 && ny >= 0 && nx < map.Width && ny < map.Height && y * oldWidth + x < tl.Cells.Length)
					cells[ny * map.Width + nx] = tl.Cells[y * oldWidth + x];
			}
		tl.Cells = cells;
	}

	public override object? SaveState(Layer layer) => ((TileLayer)layer).Cells;
	public override void RestoreState(Layer layer, object state) => ((TileLayer)layer).Cells = (uint[])state;

	public override IEnumerable<string> AssetPaths(Layer layer, Project project) =>
		((TileLayer)layer).Tilesets.Select(project.Tileset).OfType<Tileset>().Select(t => t.Image);

	public override string Describe(Layer layer, Project project) => "Tiles";
}

internal sealed class ObjectLayerType : LayerType
{
	public override string Id => "objects";
	public override string DisplayName => "Object layer";
	public override string Icon => "I.Objects";
	public override Type LayerClass => typeof(ObjectLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return new ObjectLayer { Name = "Objects" };
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		if (((ObjectLayer)layer).DrawOrder != DrawOrder.YSort)
			w.WriteString("drawOrder", "manual");
		w.WriteStartArray("objects");
		foreach (var o in ((ObjectLayer)layer).Objects)
			MapFile.WriteObject(w, o);
		w.WriteEndArray();
	}

	public override Layer Read(JsonElement e, MapDocument map)
	{
		var ol = new ObjectLayer { DrawOrder = Json.Str(e, "drawOrder") == "manual" ? DrawOrder.Manual : DrawOrder.YSort };
		foreach (var o in Json.Array(e, "objects"))
			ol.Objects.Add(MapFile.ReadObject(o));
		return ol;
	}

	/// <summary>Sprites as blocks of their average colour, covering the cells they stand on.</summary>
	public override void RenderOverview(Layer layer, OverviewContext ctx)
	{
		var map = ctx.Map;
		int ts = map.TileSize;
		var (x0, y0, x1, y1) = ctx.Cells;
		foreach (var o in ((ObjectLayer)layer).Objects)
		{
			if (Rendering.MapRenderer.ImageSource(o, ctx.Project, ctx.Assets, 0) is not { } source)
				continue;
			var (path, src, size) = source;
			int cx0 = (int)Math.Floor((o.X - size.w / 2f) / ts), cx1 = (int)Math.Floor((o.X + size.w / 2f - 1) / ts);
			int cy0 = (int)Math.Floor((o.Y - size.h) / ts), cy1 = (int)Math.Floor((o.Y - 1) / ts);
			if (!map.WrapX && (cx1 < x0 || cx0 > x1) || !map.WrapY && (cy1 < y0 || cy0 > y1))
				continue;
			var c = ctx.Average(path, src.x, src.y, src.w, src.h);
			for (int cy = cy0; cy <= cy1; cy++)
				for (int cx = cx0; cx <= cx1; cx++)
					ctx.Plot(cx, cy, c);
		}
	}

	public override void Render(Layer layer, LayerRenderContext ctx)
	{
		if (ctx.Options.IncludeObjects)
			ctx.Renderer.RenderObjects((ObjectLayer)layer, ctx.Target, ctx.WorldX, ctx.WorldY, ctx.Options);
	}

	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		w.WriteStartArray("objects");
		foreach (var o in ((ObjectLayer)layer).Objects)
		{
			w.WriteStartObject();
			w.WriteNumber("id", o.Id);
			w.WriteString("name", o.Name);
			w.WriteString("kind", o.Kind.ToString().ToLowerInvariant());
			w.WriteNumber("x", MathF.Round(o.X, 2));
			w.WriteNumber("y", MathF.Round(o.Y, 2));
			if (o.Class.Length > 0)
				w.WriteString("class", o.Class);
			if (o.CanRotate)
				w.WriteNumber("rotation", MathF.Round(o.Rotation, 2));
			if (o.Kind == ObjectKind.Sprite)
			{
				w.WriteString("sprite", o.Sprite ?? "");
				w.WriteBoolean("flip", o.Flip);
			}
			if (o.Kind == ObjectKind.Tile)
			{
				// one tile: its gid; a block: the tileset, its top-left tile and its size in tiles
				var set = ctx.Project.Tileset(o.Tileset);
				if (o.TilesWide == 1 && o.TilesHigh == 1 && o.Tileset != null)
					w.WriteNumber("gid", ctx.Gids.GidOf(o.Tileset, o.Tile));
				w.WriteString("tileset", o.Tileset ?? "");
				w.WriteNumber("tile", o.Tile);
				w.WriteNumber("tilesWide", o.TilesWide);
				w.WriteNumber("tilesHigh", o.TilesHigh);
				w.WriteString("image", set?.IsCollection == true ? set.Library!.TileImage(o.Tile) ?? "" : set?.Image ?? "");
				w.WriteBoolean("flip", o.Flip);
			}
			if (o.Kind == ObjectKind.Circle)
				w.WriteNumber("radius", MathF.Round(o.Radius, 2));
			if (o.IsBox || o.Kind == ObjectKind.Tile)
			{
				w.WriteNumber("width", MathF.Round(o.Width, 2));
				w.WriteNumber("height", MathF.Round(o.Height, 2));
			}
			if (o.Kind == ObjectKind.Text)
			{
				w.WriteString("text", o.Text);
				w.WriteNumber("fontSize", o.FontSize);
				w.WriteString("color", o.TextColor.ToHex());
				w.WriteBoolean("bold", o.Bold);
				w.WriteString("align", o.Align.ToString().ToLowerInvariant());
			}
			if (o.HasPoints)
				MapFile.WritePoints(w, o);
			ctx.Project.Effective(o.Properties, o.Class).WriteValues(w, "properties");
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	/// <summary>Copies get fresh ids (ids are unique per map).</summary>
	public override Layer Clone(Layer layer, MapDocument map)
	{
		var copy = new ObjectLayer();
		foreach (var o in ((ObjectLayer)layer).Objects)
		{
			var c = o.Clone();
			c.Id = map.NextObjectId++;
			copy.Objects.Add(c);
		}
		return TerrainLayerType.Common(layer, copy);
	}

	public override void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
		foreach (var o in ((ObjectLayer)layer).Objects)
		{
			o.X += offsetX * map.TileSize;
			o.Y += offsetY * map.TileSize;
		}
	}

	public override object? SaveState(Layer layer) => ((ObjectLayer)layer).Objects.Select(o => (o, o.X, o.Y)).ToList();

	public override void RestoreState(Layer layer, object state)
	{
		foreach (var (o, x, y) in (List<(MapObject, float, float)>)state)
		{
			o.X = x;
			o.Y = y;
		}
	}

	public override IEnumerable<string> AssetPaths(Layer layer, Project project) =>
		((ObjectLayer)layer).Objects.Select(o => o.Kind == ObjectKind.Tile
			? project.Tileset(o.Tileset) is { } set ? set.IsCollection ? set.Library!.TileImage(o.Tile) : set.Image : null
			: o.Sprite).OfType<string>().Distinct();

	public override string Describe(Layer layer, Project project)
	{
		int n = ((ObjectLayer)layer).Objects.Count;
		return $"{n} object{(n == 1 ? "" : "s")}";
	}
}

internal sealed class ImageLayerType : LayerType
{
	public override string Id => "image";
	public override string DisplayName => "Image layer…";
	public override string Icon => "I.Image";
	public override Type LayerClass => typeof(ImageLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return new ImageLayer { Name = "Image" };
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		var il = (ImageLayer)layer;
		if (il.Image != null)
			w.WriteString("image", il.Image);
		w.WriteBoolean("repeatX", il.RepeatX);
		w.WriteBoolean("repeatY", il.RepeatY);
	}

	public override Layer Read(JsonElement e, MapDocument map) => new ImageLayer
	{
		Image = Json.Str(e, "image"),
		RepeatX = Json.Bool(e, "repeatX", false),
		RepeatY = Json.Bool(e, "repeatY", false),
	};

	/// <summary>The offset moves the picture inside the map, so a repeated one still fills it.</summary>
	public override bool DrawsOffset => true;

	public override void Render(Layer layer, LayerRenderContext ctx) =>
		ctx.Renderer.RenderImage((ImageLayer)layer, ctx.Target, ctx.WorldX, ctx.WorldY);

	/// <summary>Each cell shows the image pixel at its centre.</summary>
	public override void RenderOverview(Layer layer, OverviewContext ctx)
	{
		var il = (ImageLayer)layer;
		if (il.Image == null || ctx.Assets.Image(il.Image) is not { } img)
			return;
		int ts = ctx.Map.TileSize;
		var (x0, y0, x1, y1) = ctx.Cells;
		var (ox, oy) = il.TotalOffset;
		for (int cy = y0; cy <= y1; cy++)
			for (int cx = x0; cx <= x1; cx++)
			{
				int px = cx * ts + ts / 2 - ox, py = cy * ts + ts / 2 - oy;
				if (il.RepeatX)
					px = Image32.Mod(px, img.Width);
				if (il.RepeatY)
					py = Image32.Mod(py, img.Height);
				if (px >= 0 && py >= 0 && px < img.Width && py < img.Height)
					ctx.Plot(cx, cy, img.Get(px, py));
			}
	}

	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		var il = (ImageLayer)layer;
		w.WriteString("image", il.Image ?? "");
		w.WriteBoolean("repeatX", il.RepeatX);
		w.WriteBoolean("repeatY", il.RepeatY);
	}

	public override IEnumerable<string> AssetPaths(Layer layer, Project project) =>
		((ImageLayer)layer).Image is { } img ? [img] : [];

	public override string Describe(Layer layer, Project project) => "Image";
}

/// <summary>A folder of layers; the map file and the exports nest its layers inside it ("layers").</summary>
internal sealed class GroupLayerType : LayerType
{
	public override string Id => "group";
	public override string DisplayName => "Group";
	public override string Icon => "I.Folder";
	public override Type LayerClass => typeof(GroupLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return new GroupLayer { Name = "Group" };
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		if (((GroupLayer)layer).Collapsed)
			w.WriteBoolean("collapsed", true);
	}

	public override Layer Read(JsonElement e, MapDocument map) => new GroupLayer { Collapsed = Json.Bool(e, "collapsed", false) };

	public override string Describe(Layer layer, Project project) => "Group";
}

// ------------------------------------------------------------------------------ exporters

internal sealed class ImageExporter : IExporter
{
	public string Id => ExportKind.Image;
	public string DisplayName => "Image (PNG)";
	public string Description => "PNG of the map's layers";
	public string DefaultPath => "export/{map}.png";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => [new ExportFile(ctx.Path, Png.Encode(ctx.RenderMap(ctx.Step.IncludeObjects)))];
}

internal sealed class ThumbnailExporter : IExporter
{
	public string Id => ExportKind.Thumbnail;
	public string DisplayName => "Thumbnail (PNG)";
	public string Description => "small PNG preview";
	public string DefaultPath => "export/{map}_thumb.png";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => [new ExportFile(ctx.Path, Png.Encode(Exporter.Thumbnail(ctx.RenderMap(true), ctx.Step.Size)))];
}

internal sealed class JsonExporter : IExporter
{
	public string Id => ExportKind.Json;
	public string DisplayName => "Data (JSON)";
	public string Description => "TileSharp JSON: layers, objects, properties";
	public string DefaultPath => "export/{map}.json";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => [new ExportFile(ctx.Path, Exporter.WriteJson(ctx.Map, ctx.Project, ctx.Assets))];
}

internal sealed class TiledExporter : IExporter
{
	public string Id => ExportKind.Tiled;
	public string DisplayName => "Tiled map (.tmj)";
	public string Description => "Tiled map (.tmj) plus baked PNG layers";
	public string DefaultPath => "export/tiled/{map}.tmj";

	public IEnumerable<ExportFile> Export(ExportContext ctx) => TiledExport.Write(ctx.Path, ctx.Map, ctx.Project, ctx.Assets, ctx.Renderer);
}

/// <summary>
/// The collision map as JSON for a game's physics: merged rectangles (everything that blocks, in world pixels),
/// the exact sprite shapes, and optionally the grid itself.
/// </summary>
internal sealed class CollisionExporter : IExporter
{
	public string Id => ExportKind.Collision;
	public string DisplayName => "Collision (JSON)";
	public string Description => "what blocks movement: rectangles, sprite shapes and a grid";
	public string DefaultPath => "export/{map}_collision.json";

	public IEnumerable<ExporterOption> Options =>
	[
		new("resolution", "Grid cells per map cell", SettingKind.Choice, "2") { Choices = ["1", "2", "4", "8"] },
		new("grid", "Include the grid", SettingKind.Bool, "true"),
	];

	public IEnumerable<ExportFile> Export(ExportContext ctx)
	{
		int resolution = int.TryParse(ctx.Option("resolution", "2"), out int r) ? r : 2;
		bool grid = ctx.Option("grid", "true") != "false";
		var cm = Collisions.CollisionMap.Build(ctx.Map, ctx.Project, ctx.Assets, resolution);
		return [new ExportFile(ctx.Path, Collisions.CollisionExport.Write(ctx.Map, cm, grid))];
	}
}

// ------------------------------------------------------------------------------ templates

internal sealed class StarterTemplate : IProjectTemplate
{
	public string Id => ProjectTemplate.Starter;
	public string DisplayName => "Starter";
	public string Description => "A sample village with generated art: terrains, a tileset with animated water and torches, props (some animated) and markers. Everything is yours to edit.";
	public string Icon => "I.Map";
	public int Order => 0;
	public (Project project, List<ExportFile> files) Create(string projectName) => ProjectTemplates.Starter(projectName);
}

internal sealed class ShowcaseTemplate : IProjectTemplate
{
	public string Id => ProjectTemplate.Showcase;
	public string DisplayName => "Showcase";
	public string Description => "The starter village and two more maps in a world, using every feature: surfaces, animated and edge terrains, structures, automapping, templates, classes and every export.";
	public string Icon => "I.World";
	public int Order => 5;
	public (Project project, List<ExportFile> files) Create(string projectName) => ProjectTemplates.Showcase(projectName);
}

internal sealed class EmptyTemplate : IProjectTemplate
{
	public string Id => ProjectTemplate.Empty;
	public string DisplayName => "Empty";
	public string Description => "Just the project file and a terrain set of plain colours, with a PNG + JSON export. Bring your own art.";
	public string Icon => "I.File";
	public int Order => 10;

	public (Project project, List<ExportFile> files) Create(string projectName)
	{
		var empty = Project.CreateDefault(projectName);
		return (empty, ProjectFile.Files(empty));
	}
}
