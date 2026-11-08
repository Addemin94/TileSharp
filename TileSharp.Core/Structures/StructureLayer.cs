using System.Text.Json;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;

namespace TileSharp.Core.Structures;

/// <summary>Where a structure stands: its top-left cell.</summary>
public sealed class Placement
{
	public string StructureId { get; set; } = "";
	public int X { get; set; }
	public int Y { get; set; }
}

/// <summary>Placements of library structures. They stay linked: editing a structure changes every placement.</summary>
public sealed class StructureLayer : Layer
{
	public const string Type = "tilesharp.structures";
	public override string TypeName => Type;
	public List<Placement> Placements { get; } = new();
}

public sealed class StructureLayerType : LayerType
{
	public const string IconData = "M1.5,14.5 V7 L8,2 L14.5,7 V14.5 Z M6,14.5 V10 H10 V14.5";

	public override string Id => StructureLayer.Type;
	public override string DisplayName => "Structure layer";
	public override string Icon => IconData;
	public override Type LayerClass => typeof(StructureLayer);

	public override Layer? Create(MapDocument map, Project project, out string? error)
	{
		error = null;
		return new StructureLayer { Name = "Structures" };
	}

	public override void Write(Utf8JsonWriter w, Layer layer)
	{
		w.WriteStartArray("placements");
		foreach (var p in ((StructureLayer)layer).Placements)
		{
			w.WriteStartArray();
			w.WriteStringValue(p.StructureId);
			w.WriteNumberValue(p.X);
			w.WriteNumberValue(p.Y);
			w.WriteEndArray();
		}
		w.WriteEndArray();
	}

	public override Layer Read(JsonElement e, MapDocument map)
	{
		var layer = new StructureLayer();
		if (e.TryGetProperty("placements", out var list))
			foreach (var p in list.EnumerateArray())
				layer.Placements.Add(new Placement { StructureId = p[0].GetString() ?? "", X = p[1].GetInt32(), Y = p[2].GetInt32() });
		return layer;
	}

	/// <summary>Each placement's cells in its tiles' (or its terrain's) average colours.</summary>
	public override void RenderOverview(Layer layer, OverviewContext ctx)
	{
		var library = StructureLibrary.For(ctx.Project);
		foreach (var p in ((StructureLayer)layer).Placements)
		{
			if (library.Find(p.StructureId) is not { } s)
				continue;
			var set = s.TerrainSetId != null ? ctx.Project.TerrainSet(s.TerrainSetId) : null;
			for (int y = 0; y < s.Height; y++)
				for (int x = 0; x < s.Width; x++)
				{
					if (set != null && s.Corner(x, y) is var t and > 0 && t <= set.Terrains.Count)
					{
						var def = set.Terrains[t - 1];
						ctx.Plot(p.X + x, p.Y + y, def.SurfaceLook?.Color ?? (def.Style == TerrainStyle.Animated ? def.Deep : def.Color));
					}
					uint cell = s[x, y];
					if (s.TilesetOf(cell) is not { } tsId || ctx.Project.Tileset(tsId) is not { } ts || ts.Source(TileLayer.TileOf(cell), ctx.Assets) is not { } src)
						continue;
					ctx.Plot(p.X + x, p.Y + y, ctx.Average(src.Image, src.X, src.Y, src.Width, src.Height));
				}
		}
	}

	public override void Render(Layer layer, LayerRenderContext ctx)
	{
		var map = ctx.Map;
		var library = StructureLibrary.For(ctx.Project);
		int ts = map.TileSize;
		foreach (var p in ((StructureLayer)layer).Placements)
		{
			if (library.Find(p.StructureId) is not { } s)
				continue;
			// on wrapping axes, draw every copy that reaches the area being rendered
			foreach (int kx in Copies(map.WrapX, p.X * ts, (s.Width + 2) * ts, ctx.WorldX, ctx.Target.Width, map.PixelWidth))
				foreach (int ky in Copies(map.WrapY, p.Y * ts, (s.Height + 2) * ts, ctx.WorldY, ctx.Target.Height, map.PixelHeight))
					StructureDrawing.Draw(ctx.Target, s, ctx.Project, ctx.Assets, ts,
						p.X * ts + kx * map.PixelWidth - ctx.WorldX, p.Y * ts + ky * map.PixelHeight - ctx.WorldY,
						ctx.Options.Time, ctx.Animated, ctx.WorldX, ctx.WorldY,
						map.WrapX ? map.PixelWidth : 0, map.WrapY ? map.PixelHeight : 0);
		}
	}

	static IEnumerable<int> Copies(bool wraps, int start, int size, int viewStart, int viewSize, int period)
	{
		if (!wraps)
		{
			yield return 0;
			yield break;
		}
		int from = (int)Math.Floor((viewStart - start - size) / (double)period) + 1;
		int to = (int)Math.Floor((viewStart + viewSize + size - 1 - start) / (double)period);
		for (int k = from; k <= to; k++)
			yield return k;
	}

	/// <summary>
	/// Placements plus the definitions they use, with each tile as [tilesetId, tileId, flipX, flipY]
	/// (or null) and the terrain as a corner grid, so games can rebuild the structures without TileSharp.
	/// </summary>
	public override void WriteExport(Utf8JsonWriter w, Layer layer, LayerExportContext ctx)
	{
		var placements = ((StructureLayer)layer).Placements;
		var library = StructureLibrary.For(ctx.Project);
		w.WriteStartArray("structures");
		foreach (var s in placements.Select(p => p.StructureId).Distinct().Select(library.Find).OfType<Structure>())
		{
			w.WriteStartObject();
			w.WriteString("id", s.Id);
			w.WriteString("name", s.Name);
			w.WriteNumber("width", s.Width);
			w.WriteNumber("height", s.Height);
			w.WriteStartArray("tiles");
			foreach (var cell in s.Cells)
			{
				if (s.TilesetOf(cell) is not { } tileset)
				{
					w.WriteNullValue();
					continue;
				}
				w.WriteStartArray();
				w.WriteStringValue(tileset);
				w.WriteNumberValue(TileLayer.TileOf(cell));
				w.WriteBooleanValue((cell & TileLayer.FlipX) != 0);
				w.WriteBooleanValue((cell & TileLayer.FlipY) != 0);
				if ((cell & TileLayer.FlipD) != 0)
					w.WriteBooleanValue(true);
				w.WriteEndArray();
			}
			w.WriteEndArray();
			if (s.TerrainSetId != null)
			{
				w.WriteString("terrainSet", s.TerrainSetId);
				w.WriteStartArray("terrains");
				foreach (var def in ctx.Project.TerrainSet(s.TerrainSetId)?.Terrains ?? [])
					w.WriteStringValue(def.Name);
				w.WriteEndArray();
				w.WriteStartArray("corners");
				foreach (var c in s.Corners)
					w.WriteNumberValue(c);
				w.WriteEndArray();
			}
			w.WriteEndObject();
		}
		w.WriteEndArray();
		w.WriteStartArray("placements");
		foreach (var p in placements)
		{
			w.WriteStartObject();
			w.WriteString("structure", p.StructureId);
			w.WriteNumber("x", p.X);
			w.WriteNumber("y", p.Y);
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	public override void AfterResize(Layer layer, MapDocument map, int oldWidth, int oldHeight, int offsetX, int offsetY)
	{
		foreach (var p in ((StructureLayer)layer).Placements)
		{
			p.X += offsetX;
			p.Y += offsetY;
		}
	}

	public override object? SaveState(Layer layer) => ((StructureLayer)layer).Placements.Select(p => (p, p.X, p.Y)).ToList();

	public override void RestoreState(Layer layer, object state)
	{
		foreach (var (p, x, y) in (List<(Placement, int, int)>)state)
		{
			p.X = x;
			p.Y = y;
		}
	}

	public override Layer Clone(Layer layer, MapDocument map)
	{
		var copy = new StructureLayer();
		copy.Placements.AddRange(((StructureLayer)layer).Placements.Select(p => new Placement { StructureId = p.StructureId, X = p.X, Y = p.Y }));
		copy.Name = layer.Name;
		copy.Visible = layer.Visible;
		copy.Opacity = layer.Opacity;
		copy.Properties = layer.Properties.Clone();
		return copy;
	}

	public override IEnumerable<string> AssetPaths(Layer layer, Project project)
	{
		var library = StructureLibrary.For(project);
		var used = ((StructureLayer)layer).Placements.Select(p => library.Find(p.StructureId)).OfType<Structure>().Distinct().ToList();
		return used.SelectMany(s => s.Tilesets).Distinct().Select(project.Tileset).OfType<Tileset>().Select(t => t.Image)
			.Concat(used.Select(s => project.TerrainSet(s.TerrainSetId)).OfType<TerrainSet>().SelectMany(t => t.Terrains).Select(d => d.Texture).OfType<string>());
	}

	public override IEnumerable<Setting> Settings(Layer layer, Project project)
	{
		var placements = ((StructureLayer)layer).Placements;
		var library = StructureLibrary.For(project);
		var missing = placements.Count(p => library.Find(p.StructureId) == null);
		yield return Setting.Text(
			$"{placements.Count} placement{(placements.Count == 1 ? "" : "s")} of {placements.Select(p => p.StructureId).Distinct().Count()} structure(s)"
			+ (missing > 0 ? $"; {missing} refer to deleted structures" : "")
			+ ". Place with the Place structure tool (U); build structures in the Structures window or capture them from the map.");
	}

	public override string Describe(Layer layer, Project project)
	{
		int n = ((StructureLayer)layer).Placements.Count;
		return $"{n} placement{(n == 1 ? "" : "s")}";
	}
}

// ------------------------------------------------------------------------------ undoable placement edits

/// <summary>Adds or removes a placement; only the cells it covers are redrawn.</summary>
public sealed class PlacementCommand(StructureLayer layer, Placement placement, bool add, Structure? structure, string name) : IEditCommand, IDirtyCells
{
	int _index = -1;

	public string Name => name;

	public void Do()
	{
		if (add)
			layer.Placements.Add(placement);
		else
		{
			_index = layer.Placements.IndexOf(placement);
			layer.Placements.Remove(placement);
		}
	}

	public void Undo()
	{
		if (add)
			layer.Placements.Remove(placement);
		else
			layer.Placements.Insert(Math.Clamp(_index, 0, layer.Placements.Count), placement);
	}

	public IEnumerable<(int x, int y, int w, int h)> DirtyCells => [(placement.X, placement.Y, structure?.Width ?? 1, structure?.Height ?? 1)];
}

/// <summary>Moves a placement (recorded after the drag).</summary>
public sealed class MovePlacementCommand(Placement placement, int fromX, int fromY, int toX, int toY, Structure? structure) : IEditCommand, IDirtyCells
{
	public string Name => "Move structure";
	public void Do() => (placement.X, placement.Y) = (toX, toY);
	public void Undo() => (placement.X, placement.Y) = (fromX, fromY);

	public IEnumerable<(int x, int y, int w, int h)> DirtyCells =>
		[(fromX, fromY, structure?.Width ?? 1, structure?.Height ?? 1), (toX, toY, structure?.Width ?? 1, structure?.Height ?? 1)];
}
