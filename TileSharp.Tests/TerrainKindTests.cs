using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using TileSharp.Core.Collisions;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Edge and blob terrain sets: painted per cell, each cell's tile picked by its neighbours.</summary>
public class TerrainKindTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	/// <summary>A sheet of 4 x 4 px tiles, one per pattern of the layout, each its own colour (red = slot, blue = 200).</summary>
	static Image32 Sheet(TerrainSetKind kind)
	{
		int cols = CellSheet.Columns(kind), rows = CellSheet.Rows(kind);
		var img = new Image32(cols * 4, rows * 4);
		for (int slot = 0; slot < CellSheet.Layout(kind).Length; slot++)
			for (int y = 0; y < 4; y++)
				for (int x = 0; x < 4; x++)
					img.Set(slot % cols * 4 + x, slot / cols * 4 + y, new Rgba((byte)(slot * 5), 0, 200));
		return img;
	}

	static TerrainSet SetWithSheet(TerrainSetKind kind)
	{
		var set = new TerrainSet { Id = "s", Name = "S", Kind = kind, TileSize = 4 };
		set.Terrains.Add(new TerrainDef { Name = "Path", Color = new Rgba(10, 200, 10), Solid = true });
		set.Terrains.Add(new TerrainDef { Name = "Sand", Color = new Rgba(220, 200, 120) });
		var layout = CellSheet.Layout(kind);
		for (int slot = 0; slot < layout.Length; slot++)
			set.CellTiles[new CellPattern(1, (byte)layout[slot])] = [new TileRef("sheet.png", slot % CellSheet.Columns(kind) * 4, slot / CellSheet.Columns(kind) * 4)];
		return set;
	}

	[Fact]
	public void Patterns_reduce_to_16_edges_or_47_blobs()
	{
		Assert.Equal(16, CellSheet.EdgeLayout.Distinct().Count());
		Assert.Equal(47, CellSheet.BlobLayout.Length);
		Assert.Equal(0, CellSheet.BlobLayout[0]);
		Assert.Equal(CellPattern.All, CellSheet.BlobLayout[^1]);
		// a corner counts only with both its sides
		Assert.Equal(CellPattern.N, CellPattern.Normalize(TerrainSetKind.Blob, CellPattern.N | CellPattern.NE));
		Assert.Equal(CellPattern.N | CellPattern.E | CellPattern.NE, CellPattern.Normalize(TerrainSetKind.Blob, CellPattern.N | CellPattern.E | CellPattern.NE));
		Assert.Equal(CellPattern.Sides, CellPattern.Normalize(TerrainSetKind.Edges, CellPattern.All));

		var set = SetWithSheet(TerrainSetKind.Blob);
		var back = TerrainSetFile.Read(TerrainSetFile.Write(set));
		Assert.Equal(TerrainSetKind.Blob, back.Kind);
		Assert.Equal(47, back.CellTiles.Count);
		Assert.Equal(set.CellTilesFor(1, CellPattern.N | CellPattern.S), back.CellTilesFor(1, CellPattern.N | CellPattern.S));
	}

	[Theory]
	[InlineData(TerrainSetKind.Blob)]
	[InlineData(TerrainSetKind.Edges)]
	public void Cells_draw_the_tile_for_their_neighbours(TerrainSetKind kind)
	{
		var project = new Project();
		var set = SetWithSheet(kind);
		project.TerrainSets.Add(set);
		var assets = new AssetCache();
		assets.Set("sheet.png", Sheet(kind));
		// a path three cells long with a cell below its middle; sand on its own elsewhere
		var map = new MapDocument(5, 3) { TileSize = 4 };
		var layer = map.NewTerrainLayer("T", "s");
		void Paint(int x, int y, byte t) => layer.Corners[y * map.CornersW + x] = t;
		Paint(1, 0, 1);
		Paint(2, 0, 1);
		Paint(3, 0, 1);
		Paint(2, 1, 1);
		Paint(0, 2, 2);
		map.Layers.Add(layer);
		var img = new MapRenderer(map, project, assets).RenderMap();
		byte SlotAt(int cx, int cy) => (byte)(img.Get(cx * 4 + 1, cy * 4 + 1).R / 5);
		int Slot(int mask) => Array.IndexOf(CellSheet.Layout(kind), CellPattern.Normalize(kind, mask));
		// the map's top edge counts as joining
		const int Up = CellPattern.N | CellPattern.NE | CellPattern.NW;
		Assert.Equal(Slot(Up | CellPattern.E), SlotAt(1, 0));
		Assert.Equal(Slot(Up | CellPattern.E | CellPattern.W | CellPattern.S), SlotAt(2, 0));
		Assert.Equal(Slot(Up | CellPattern.W), SlotAt(3, 0));
		Assert.Equal(Slot(CellPattern.N), SlotAt(2, 1));
		// sand has no tiles: its look fills the cell
		Assert.Equal(new Rgba(220, 200, 120), img.Get(1, 9));
		Assert.Equal(0, img.Get(4 * 4 + 1, 2 * 4 + 1).A);

		// a solid terrain blocks exactly its cells
		var cm = CollisionMap.Build(map, project, assets, 2);
		Assert.True(cm[2 * 2, 0]);
		Assert.True(cm[2 * 2 + 1, 1 * 2 + 1]);
		Assert.False(cm[0, 0]);
		Assert.False(cm[1 * 2, 1 * 2]);
	}

	[AvaloniaFact]
	public async Task A_blob_set_takes_a_sheet_and_paints_cells()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-blob-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		var root = Path.Combine(parent, "Village");
		async Task Settle()
		{
			for (int i = 0; i < 10; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var map = vm.ActiveTab!;
		var set = vm.Session!.Project.TerrainSets[0];
		await vm.OpenItemCommand.ExecuteAsync(vm.TerrainSetEntries.Single());
		var tab = Assert.IsType<TerrainSetTabViewModel>(vm.ActiveDocument);
		await Settle();

		// blob: 47 patterns of the selected terrain
		tab.Kind = TerrainSetKind.Blob;
		Assert.Equal(47, tab.Slots.Count);
		Assert.Equal(8, tab.OverviewColumns);
		tab.SelectedTerrain = tab.Terrains.Single(t => t.Name == "Dirt");
		Assert.Equal("no tiles yet", tab.StaticCount);
		// a sheet drawn in the overview's order fills them all
		var small = Sheet(TerrainSetKind.Blob);
		int k = set.TileSize / 4;
		var sheet = new Image32(small.Width * k, small.Height * k);
		for (int y = 0; y < sheet.Height; y++)
			for (int x = 0; x < sheet.Width; x++)
				sheet.Set(x, y, small.Get(x / k, y / k));
		var path = "terrains/dirt_blob.png";
		await File.WriteAllBytesAsync(Path.Combine(root, path), Png.Encode(sheet));
		await vm.Session.Assets.EnsureAsync([path]);
		tab.Source = path;
		await Settle();
		Assert.Equal(path, tab.Source);
		Assert.NotNull(tab.SourceTileset);
		Assert.True(tab.IsCellSet);
		Assert.NotNull(tab.SelectedTerrain);
		tab.PickTiles(new PixelRect(0, 0, 8, 6), addVariant: false);
		Assert.Equal(47, tab.Slots.Count(s => s.IsStatic));
		Assert.Equal(47, set.CellTiles.Count(kv => kv.Key.Terrain == tab.SelectedTerrain!.Value));
		// one by one: a pick moves on to the next pattern without a tile
		tab.SelectedSlot = tab.Slots[3];
		tab.MakeAutomaticCommand.Execute(null);
		tab.SelectedSlot = tab.Slots[1];
		tab.PickTiles(new PixelRect(5, 5, 1, 1), addVariant: false);
		Assert.Same(tab.Slots[3], tab.SelectedSlot);
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "230_blob_terrain_set.png"));

		// on the map the brush paints whole cells
		vm.ActiveDocument = map;
		await Settle();
		var ground = map.Map.Layers.OfType<TerrainLayer>().Single();
		map.SelectLayer(ground);
		vm.Palette.SelectTerrain(tab.SelectedTerrain!.Value);
		vm.SetToolCommand.Execute("Brush");
		vm.BrushSize = 0;
		var canvas = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TileSharp.Controls.MapCanvas>().First();
		canvas.SetView(new Point(20 * 16, 15 * 16), 2);
		await Settle();
		// a point in the lower right of cell (21, 16): its cell, not the nearest corner (22, 17)
		var spot = canvas.TranslatePoint(canvas.WorldToScreen(new Point(21 * 16 + 13, 16 * 16 + 13)), window)!.Value;
		window.MouseMove(spot);
		window.MouseDown(spot, MouseButton.Left);
		window.MouseUp(spot, MouseButton.Left);
		Assert.Equal(tab.SelectedTerrain.Value, map.Map.GetCorner(ground, 21, 16));
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "231_blob_on_the_map.png"));

		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = TerrainSetFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, set.Path!)));
		Assert.Equal(TerrainSetKind.Blob, saved.Kind);
		Assert.Equal(46, saved.CellTiles.Count); // one pattern was cleared above
	}
}
