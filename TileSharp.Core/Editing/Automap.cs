using System.Text.Json;
using TileSharp.Core.Model;

namespace TileSharp.Core.Editing;

/// <summary>What a rule looks for in a cell.</summary>
public enum AutoMatch
{
	/// <summary>One of the rule's tiles.</summary>
	Tiles,
	/// <summary>Anything but the rule's tiles (empty counts).</summary>
	NotTiles,
	Empty,
	/// <summary>Any tile, or any terrain.</summary>
	NotEmpty,
	/// <summary>The cell is all one terrain (corner sets: its 4 corners).</summary>
	Terrain,
	NotTerrain,
}

/// <summary>One thing a rule checks: a layer's cell (at an offset from the cell being decided) and what's in it.</summary>
public sealed class AutoCondition
{
	public int DX { get; set; }
	public int DY { get; set; }
	/// <summary>The layer, by name (rules are shared by every map of the project).</summary>
	public string Layer { get; set; } = "";
	public AutoMatch Match { get; set; } = AutoMatch.Tiles;
	/// <summary>Tile matches: the tileset and its tiles.</summary>
	public string? Tileset { get; set; }
	public List<int> Tiles { get; set; } = new();
	/// <summary>Terrain matches: the terrain (1 = the set's first).</summary>
	public byte Terrain { get; set; } = 1;

	public AutoCondition Clone() => new() { DX = DX, DY = DY, Layer = Layer, Match = Match, Tileset = Tileset, Tiles = [..Tiles], Terrain = Terrain };
}

/// <summary>
/// "Where these are, put that": wherever every condition holds, the rule's tiles go on its output layer, at an offset
/// (a shadow below walls, a top on them, flowers on grass now and then).
/// </summary>
public sealed class AutoRule
{
	public string Name { get; set; } = "Rule";
	public bool Enabled { get; set; } = true;
	public List<AutoCondition> When { get; set; } = new();
	/// <summary>The tile layer it writes to, by name (made when a map lacks it).</summary>
	public string Output { get; set; } = "Auto";
	public int OutX { get; set; }
	public int OutY { get; set; }
	/// <summary>What it places: a block of tiles, as in saved stamps (0: leave the cell).</summary>
	public SavedStamp Stamp { get; set; } = new();
	/// <summary>How often it fires where it matches (1: always); the same cells every run.</summary>
	public float Chance { get; set; } = 1;

	public AutoRule Clone() => new()
	{
		Name = Name, Enabled = Enabled, When = When.Select(c => c.Clone()).ToList(), Output = Output, OutX = OutX, OutY = OutY, Chance = Chance,
		Stamp = new SavedStamp { Name = Stamp.Name, Width = Stamp.Width, Height = Stamp.Height, Tilesets = [..Stamp.Tilesets], Cells = Stamp.Cells.ToArray() },
	};

	internal void Write(Utf8JsonWriter w)
	{
		w.WriteStartObject();
		w.WriteString("name", Name);
		if (!Enabled)
			w.WriteBoolean("enabled", false);
		w.WriteStartArray("when");
		foreach (var c in When)
		{
			w.WriteStartObject();
			w.WriteNumber("dx", c.DX);
			w.WriteNumber("dy", c.DY);
			w.WriteString("layer", c.Layer);
			w.WriteString("match", c.Match.ToString().ToLowerInvariant());
			if (c.Match is AutoMatch.Tiles or AutoMatch.NotTiles)
			{
				w.WriteString("tileset", c.Tileset ?? "");
				w.WriteStartArray("tiles");
				foreach (var t in c.Tiles)
					w.WriteNumberValue(t);
				w.WriteEndArray();
			}
			if (c.Match is AutoMatch.Terrain or AutoMatch.NotTerrain)
				w.WriteNumber("terrain", c.Terrain);
			w.WriteEndObject();
		}
		w.WriteEndArray();
		w.WriteString("output", Output);
		w.WriteNumber("outX", OutX);
		w.WriteNumber("outY", OutY);
		if (Chance < 1)
			w.WriteNumber("chance", MathF.Round(Chance, 4));
		w.WriteNumber("width", Stamp.Width);
		w.WriteNumber("height", Stamp.Height);
		w.WriteStartArray("tilesets");
		foreach (var t in Stamp.Tilesets)
			w.WriteStringValue(t);
		w.WriteEndArray();
		w.WriteStartArray("cells");
		foreach (var c in Stamp.Cells)
			w.WriteNumberValue(c);
		w.WriteEndArray();
		w.WriteEndObject();
	}

	internal static AutoRule Read(JsonElement e) => new()
	{
		Name = Json.Str(e, "name") ?? "Rule",
		Enabled = Json.Bool(e, "enabled", true),
		When = Json.Array(e, "when").Select(c => new AutoCondition
		{
			DX = Json.Int(c, "dx", 0),
			DY = Json.Int(c, "dy", 0),
			Layer = Json.Str(c, "layer") ?? "",
			Match = Enum.TryParse<AutoMatch>(Json.Str(c, "match"), true, out var m) ? m : AutoMatch.Tiles,
			Tileset = Json.Str(c, "tileset"),
			Tiles = Json.Array(c, "tiles").Select(t => t.GetInt32()).ToList(),
			Terrain = (byte)Json.Int(c, "terrain", 1),
		}).ToList(),
		Output = Json.Str(e, "output") ?? "Auto",
		OutX = Json.Int(e, "outX", 0),
		OutY = Json.Int(e, "outY", 0),
		Chance = Math.Clamp(Json.Float(e, "chance", 1), 0, 1),
		Stamp = new SavedStamp
		{
			Width = Math.Max(1, Json.Int(e, "width", 1)),
			Height = Math.Max(1, Json.Int(e, "height", 1)),
			Tilesets = Json.Array(e, "tilesets").Select(t => t.GetString() ?? "").ToList(),
			Cells = Json.Array(e, "cells").Select(c => c.GetUInt32()).ToArray(),
		},
	};
}

/// <summary>
/// Runs a project's rules on a map. The layers the rules write to are filled afresh each run, so running again after
/// painting more gives the same result as if the rules had been there all along.
/// </summary>
public static class Automap
{
	/// <summary>
	/// Applies the rules; returns the change (already applied) for undo, or null when nothing changed. Output layers a
	/// map doesn't have are added on top.
	/// </summary>
	public static AutomapCommand? Run(MapDocument map, Project project, IReadOnlyList<AutoRule> rules)
	{
		var active = rules.Where(r => r.Enabled && r.When.Count > 0 && r.Stamp.Cells.Any(c => c != 0)).ToList();
		if (active.Count == 0)
			return null;
		var command = new AutomapCommand(map);
		// the output layers, made where missing, emptied first
		var outputs = new Dictionary<string, TileLayer>();
		foreach (var name in active.Select(r => r.Output).Distinct())
		{
			if (map.Layers.FirstOrDefault(l => l.Name == name) is { } existing)
			{
				if (existing is TileLayer tl)
					outputs[name] = tl;
				continue; // a layer of another kind with the name: the rule has nowhere to write
			}
			var created = map.NewTileLayer(name);
			map.Layers.Add(created);
			command.Created.Add(created);
			outputs[name] = created;
		}
		foreach (var layer in outputs.Values)
		{
			command.Remember(layer);
			Array.Clear(layer.Cells);
		}
		var lookup = map.Layers.GroupBy(l => l.Name).ToDictionary(g => g.Key, g => g.First());
		for (int y = 0; y < map.Height; y++)
			for (int x = 0; x < map.Width; x++)
				for (int r = 0; r < active.Count; r++)
				{
					var rule = active[r];
					if (!outputs.TryGetValue(rule.Output, out var output) || !rule.When.All(c => Holds(map, project, lookup, c, x, y)))
						continue;
					if (rule.Chance < 1 && Chance(x, y, r) >= rule.Chance)
						continue;
					Place(map, output, rule.Stamp, x + rule.OutX, y + rule.OutY);
				}
		command.Finish();
		return command.Changed ? command : Undone(command);
	}

	/// <summary>Nothing changed: puts back the layers made for nothing.</summary>
	static AutomapCommand? Undone(AutomapCommand command)
	{
		command.Undo();
		return null;
	}

	/// <summary>Whether a condition holds for cell (x, y).</summary>
	public static bool Holds(MapDocument map, Project project, IReadOnlyDictionary<string, Layer> layers, AutoCondition c, int x, int y)
	{
		if (!layers.TryGetValue(c.Layer, out var layer))
			return c.Match is AutoMatch.Empty or AutoMatch.NotTiles or AutoMatch.NotTerrain;
		int cx = x + c.DX, cy = y + c.DY;
		switch (layer)
		{
			case TileLayer tl:
			{
				uint cell = map.HasCell(cx, cy) ? map.GetTile(tl, cx, cy) : 0;
				bool listed = cell != 0 && TileLayer.SetOf(cell) is var si && si >= 0 && si < tl.Tilesets.Count
				              && tl.Tilesets[si] == c.Tileset && c.Tiles.Contains(TileLayer.TileOf(cell));
				return c.Match switch
				{
					AutoMatch.Tiles => listed,
					AutoMatch.NotTiles => !listed,
					AutoMatch.Empty => cell == 0,
					AutoMatch.NotEmpty => cell != 0,
					_ => false,
				};
			}
			case TerrainLayer t:
			{
				byte value = TerrainAt(map, project, t, cx, cy);
				return c.Match switch
				{
					AutoMatch.Terrain => value == c.Terrain,
					AutoMatch.NotTerrain => value != c.Terrain,
					AutoMatch.Empty => value == 0,
					AutoMatch.NotEmpty => value != 0,
					_ => false,
				};
			}
			default:
				return false;
		}
	}

	/// <summary>A cell's terrain: an edge or blob set's cell, or the one terrain on all four corners (else 0).</summary>
	static byte TerrainAt(MapDocument map, Project project, TerrainLayer t, int x, int y)
	{
		if (!map.HasCell(x, y))
			return 0;
		byte tl = map.GetCorner(t, x, y);
		if (project.TerrainSet(t.TerrainSetId) is { IsCellBased: true })
			return tl;
		return tl == map.GetCorner(t, x + 1, y) && tl == map.GetCorner(t, x, y + 1) && tl == map.GetCorner(t, x + 1, y + 1) ? tl : (byte)0;
	}

	static void Place(MapDocument map, TileLayer layer, SavedStamp stamp, int x0, int y0)
	{
		var local = stamp.Tilesets.Select(layer.LocalIndex).ToArray();
		for (int sy = 0; sy < stamp.Height; sy++)
			for (int sx = 0; sx < stamp.Width; sx++)
			{
				uint c = stamp.Cells[sy * stamp.Width + sx];
				int si = TileLayer.SetOf(c);
				if (c == 0 || si < 0 || si >= local.Length || !map.TryCellIndex(x0 + sx, y0 + sy, out int i))
					continue;
				layer.Cells[i] = TileLayer.Make(local[si], TileLayer.TileOf(c)) | TileLayer.FlagsOf(c);
			}
	}

	/// <summary>A number in [0, 1) that's the same for a cell and rule every run.</summary>
	static float Chance(int x, int y, int rule)
	{
		uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)((rule + 1) * 83492791);
		h ^= h >> 13;
		h *= 0x5bd1e995;
		h ^= h >> 15;
		return (h & 0xFFFFFF) / (float)0x1000000;
	}
}

/// <summary>An automapping run: the output layers' cells and tilesets before and after, and the layers it made.</summary>
public sealed class AutomapCommand(MapDocument map) : IEditCommand
{
	readonly List<(TileLayer layer, uint[] cells, List<string> tilesets)> _before = new();
	List<(TileLayer layer, uint[] cells, List<string> tilesets)> _after = new();
	public List<TileLayer> Created { get; } = new();

	public string Name => "Automap";

	internal void Remember(TileLayer layer) => _before.Add((layer, (uint[])layer.Cells.Clone(), layer.Tilesets.ToList()));

	internal void Finish() => _after = _before.Select(b => (b.layer, (uint[])b.layer.Cells.Clone(), b.layer.Tilesets.ToList())).ToList();

	/// <summary>Cells placed or taken away (after <see cref="Finish"/>).</summary>
	public int ChangedCells => _before.Zip(_after).Sum(p => p.First.cells.Zip(p.Second.cells).Count(c => c.First != c.Second));

	public bool Changed => ChangedCells > 0;

	public void Do()
	{
		foreach (var layer in Created)
			if (!map.Layers.Contains(layer))
				map.Layers.Add(layer);
		Apply(_after);
	}

	public void Undo()
	{
		Apply(_before);
		foreach (var layer in Created)
			map.Layers.Remove(layer);
	}

	static void Apply(List<(TileLayer layer, uint[] cells, List<string> tilesets)> state)
	{
		foreach (var (layer, cells, tilesets) in state)
		{
			layer.Cells = (uint[])cells.Clone();
			layer.Tilesets.Clear();
			layer.Tilesets.AddRange(tilesets);
		}
	}
}
