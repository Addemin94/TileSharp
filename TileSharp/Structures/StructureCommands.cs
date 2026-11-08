using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Plugins;

using TileSharp.Core.Structures;

namespace TileSharp.Structures;

/// <summary>Library and map operations shared by the window, the commands and the tools.</summary>
public static class StructureCommands
{
	public const string WindowId = "tilesharp.structures.window";

	/// <summary>Registers the built-in Structures feature: tools, the Structures window and the menu commands.</summary>
	internal static void RegisterBuiltIns()
	{
		const string owner = Core.Plugins.Registry.BuiltIn;
		EditorRegistry.AddTool(owner, new PlaceStructureTool());
		EditorRegistry.AddTool(owner, new CaptureStructureTool());
		EditorRegistry.AddToolWindow(owner, new ToolWindow
		{
			Id = WindowId,
			Title = "Structures",
			Icon = StructureLayerType.IconData,
			CreateContent = ctx => new StructureWindow(ctx),
		});
		EditorRegistry.AddCommand(owner, new PluginCommand
		{
			Id = "tilesharp.structures.from-stamp",
			Title = "New Structure from Stamp",
			Gesture = "Ctrl+Shift+U",
			CanRun = ctx => ctx.Palette.Stamp != null && ctx.Project != null,
			Run = ctx =>
			{
				NewFromStamp(ctx);
				return Task.CompletedTask;
			},
		});
		EditorRegistry.AddCommand(owner, new PluginCommand
		{
			Id = "tilesharp.structures.bake",
			Title = "Bake Structures into Layers",
			CanRun = ctx => ctx.ActiveLayer is StructureLayer,
			Run = ctx =>
			{
				Bake(ctx);
				return Task.CompletedTask;
			},
		});
	}

	/// <summary>Adds a structure (undoable through the open map) and selects it.</summary>
	public static void Add(EditorContext ctx, StructureLibrary library, Structure s)
	{
		void Insert()
		{
			if (!library.Structures.Contains(s))
				library.Structures.Add(s);
			Save(ctx, library);
		}

		void Remove()
		{
			library.Structures.Remove(s);
			Save(ctx, library);
		}

		Insert();
		ctx.Tab?.Editor.Record(new ActionCommand($"New structure {s.Name}", Insert, Remove));
		StructureSelection.Id = s.Id;
		ctx.Status($"Created structure \"{s.Name}\" ({s.Width} × {s.Height})");
	}

	/// <summary>Deletes a structure (undoable); its placements stay but draw nothing until it's back.</summary>
	public static void Delete(EditorContext ctx, StructureLibrary library, Structure s)
	{
		int index = library.Structures.IndexOf(s);
		void Remove()
		{
			library.Structures.Remove(s);
			Save(ctx, library);
		}

		void Insert()
		{
			library.Structures.Insert(Math.Clamp(index, 0, library.Structures.Count), s);
			Save(ctx, library);
		}

		Remove();
		ctx.Tab?.Editor.Record(new ActionCommand($"Delete structure {s.Name}", Remove, Insert));
		StructureSelection.Id = library.Structures.FirstOrDefault()?.Id;
		ctx.Status($"Deleted structure \"{s.Name}\"");
	}

	/// <summary>The current tile stamp (picked from a tileset palette or off the map) becomes a structure.</summary>
	public static Structure? NewFromStamp(EditorContext ctx)
	{
		if (ctx.Project is not { } project || ctx.Palette.Stamp is not { } stamp)
		{
			ctx.Status("Pick tiles first: drag in the Tiles palette, or Alt+drag on a tile layer.");
			return null;
		}
		var library = StructureLibrary.For(project);
		var s = new Structure { Id = library.NewId("structure"), Name = $"Structure {library.Structures.Count + 1}" };
		s.Resize(stamp.Width, stamp.Height);
		for (int y = 0; y < stamp.Height; y++)
			for (int x = 0; x < stamp.Width; x++)
			{
				uint c = stamp[x, y];
				int set = TileLayer.SetOf(c);
				if (c != 0 && set >= 0 && set < ctx.Palette.StampTilesets.Count)
					s[x, y] = s.MakeCell(ctx.Palette.StampTilesets[set], TileLayer.TileOf(c), (c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
			}
		Add(ctx, library, s);
		ctx.Main.OpenPluginWindow(WindowId);
		return s;
	}

	/// <summary>Switches the open map to a structure layer (adding one above the current layer when there is none) and the Place tool.</summary>
	public static void StartPlacing(EditorContext ctx)
	{
		if (ctx.Tab is not { } tab)
		{
			ctx.Status("Open a map to place structures on.");
			return;
		}
		var layer = tab.Map.Layers.OfType<StructureLayer>().FirstOrDefault();
		if (layer == null)
		{
			layer = new StructureLayer { Name = "Structures" };
			int index = tab.ActiveLayer != null ? tab.Map.Layers.IndexOf(tab.ActiveLayer) + 1 : tab.Map.Layers.Count;
			tab.Execute(new AddLayerCommand(tab.Map, layer, index));
		}
		tab.SelectLayer(layer);
		ctx.SetTool(PlaceStructureTool.ToolId);
	}

	/// <summary>
	/// Writes the active structure layer's placements into plain layers above it (a terrain layer per terrain set,
	/// then a tile layer) and hides the structure layer: one undo step, for games that don't know structures.
	/// </summary>
	public static void Bake(EditorContext ctx)
	{
		if (ctx.Tab is not { } tab || ctx.ActiveLayer is not StructureLayer layer || ctx.Project is not { } project)
			return;
		var map = tab.Map;
		var library = StructureLibrary.For(project);
		var tiles = map.NewTileLayer(layer.Name + " tiles");
		var terrains = new Dictionary<string, TerrainLayer>();
		int tileCount = 0;
		foreach (var p in layer.Placements)
		{
			if (library.Find(p.StructureId) is not { } s)
				continue;
			if (s.HasTerrain)
			{
				if (!terrains.TryGetValue(s.TerrainSetId!, out var terrain))
					terrains[s.TerrainSetId!] = terrain = map.NewTerrainLayer($"{layer.Name} terrain", s.TerrainSetId!);
				for (int y = 0; y <= s.Height; y++)
					for (int x = 0; x <= s.Width; x++)
						if (s.Corner(x, y) is var c and > 0 && map.TryVertexIndex(p.X + x, p.Y + y, out int vi))
							terrain.Corners[vi] = c;
			}
			for (int y = 0; y < s.Height; y++)
				for (int x = 0; x < s.Width; x++)
				{
					uint c = s[x, y];
					if (s.TilesetOf(c) is not { } tileset || !map.TryCellIndex(p.X + x, p.Y + y, out int i))
						continue;
					tiles.Cells[i] = TileLayer.Make(tiles.LocalIndex(tileset), TileLayer.TileOf(c), (c & TileLayer.FlipX) != 0, (c & TileLayer.FlipY) != 0, (c & TileLayer.FlipD) != 0);
					tileCount++;
				}
		}
		var added = terrains.Values.Cast<Layer>().ToList();
		if (tileCount > 0)
			added.Add(tiles);
		if (added.Count == 0)
		{
			ctx.Status("Nothing to bake: the placements' structures are empty or missing.");
			return;
		}
		int at = map.Layers.IndexOf(layer) + 1;
		var commands = added.Select((l, i) => (IEditCommand)new AddLayerCommand(map, l, at + i)).ToList();
		commands.Add(new SetValueCommand<bool>("Hide structures", () => layer.Visible, v => layer.Visible = v, false));
		tab.Execute(new CompositeCommand("Bake structures", commands));
		tab.SelectLayer(added[^1]);
		ctx.Status($"Baked {layer.Placements.Count} placements into {added.Count} layer{(added.Count == 1 ? "" : "s")}; the structure layer is hidden.");
	}

	static void Save(EditorContext ctx, StructureLibrary library)
	{
		library.Save();
		ctx.Session?.MarkChanged();
	}
}
