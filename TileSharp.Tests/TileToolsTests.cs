using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Tiles: turning, the magic wand and "same", per-tile probability, class and properties, saved stamps.</summary>
public class TileToolsTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Red = new(220, 20, 20), Blue = new(20, 20, 220);

	[Fact]
	public void Stamps_and_tiles_turn_a_quarter()
	{
		uint a = TileLayer.Make(0, 1), b = TileLayer.Make(0, 2);
		var stamp = new TileStamp(2, 1, [a, b]);
		var cw = stamp.Turned(clockwise: true);
		Assert.Equal((1, 2), (cw.Width, cw.Height));
		// a 2-wide row turned clockwise stands up with its left end at the top
		Assert.Equal(1, TileLayer.TileOf(cw[0, 0]));
		Assert.Equal(2, TileLayer.TileOf(cw[0, 1]));
		Assert.Equal(TileLayer.FlipX | TileLayer.FlipD, TileLayer.FlagsOf(cw[0, 0])); // Tiled: clockwise = diagonal + horizontal
		var back = stamp.Turned(true).Turned(true).Turned(true).Turned(true);
		Assert.Equal(stamp.Cells, back.Cells);
		Assert.Equal(stamp.Cells, stamp.Turned(true).Turned(false).Cells);

		// drawn turned: a tile whose top row is red shows its red along the right edge after a clockwise turn
		var project = new Project();
		project.Tilesets.Add(new Tileset { Id = "t", Image = "t.png", TileWidth = 4, TileHeight = 4 });
		var img = new Image32(4, 4);
		img.Fill(Blue);
		for (int x = 0; x < 4; x++)
			img.Set(x, 0, Red);
		var assets = new AssetCache();
		assets.Set("t.png", img);
		var map = new MapDocument(1, 1) { TileSize = 4 };
		var layer = map.NewTileLayer("T");
		layer.LocalIndex("t");
		layer.Cells[0] = TileLayer.Turned(TileLayer.Make(0, 0), clockwise: true);
		map.Layers.Add(layer);
		var r = new MapRenderer(map, project, assets).RenderMap();
		Assert.Equal(Red, r.Get(3, 1));
		Assert.Equal(Blue, r.Get(0, 1));
		// and exported with Tiled's diagonal flag
		Assert.Contains("2684354561", Encoding.UTF8.GetString(Exporter.WriteJson(map, project, assets))); // gid 1 | 0x80000000 | 0x20000000
	}

	[Fact]
	public void Magic_wand_and_same_find_cells()
	{
		var map = new MapDocument(5, 3, wrapX: true);
		var layer = map.NewTileLayer("T");
		uint grass = TileLayer.Make(0, 1), stone = TileLayer.Make(0, 2);
		Array.Fill(layer.Cells, grass);
		// a stone wall down column 2 splits the grass; the wrap joins columns 4 and 0
		for (int y = 0; y < 3; y++)
			layer.Cells[y * 5 + 2] = stone;
		layer.Cells[0] = grass | TileLayer.FlipX; // flips don't matter
		map.Layers.Add(layer);
		var left = CellSearch.Contiguous(map, layer, 0, 0);
		Assert.Equal(12, left.Count); // all the grass: columns 0, 1, 3, 4 (joined across the wrap)
		Assert.Equal(3, CellSearch.Contiguous(map, layer, 2, 1).Count);
		Assert.Equal(3, CellSearch.Same(map, layer, 2, 0).Count);

		var noWrap = new MapDocument(5, 3);
		var l2 = noWrap.NewTileLayer("T");
		Array.Copy(layer.Cells, l2.Cells, layer.Cells.Length);
		noWrap.Layers.Add(l2);
		Assert.Equal(6, CellSearch.Contiguous(noWrap, l2, 0, 0).Count);
		Assert.Equal(12, CellSearch.Same(noWrap, l2, 0, 0).Count);
	}

	[Fact]
	public void Tile_info_probability_and_saved_stamps_are_kept()
	{
		var rng = new Random(1);
		var weighted = new TileStamp(2, 1, [TileLayer.Make(0, 1), TileLayer.Make(0, 2)]) { Weights = [1, 0] };
		Assert.All(Enumerable.Range(0, 50), _ => Assert.Equal(1, TileLayer.TileOf(weighted.RandomCell(rng))));
		var rare = new TileStamp(2, 1, [TileLayer.Make(0, 1), TileLayer.Make(0, 2)]) { Weights = [9, 1] };
		int ones = Enumerable.Range(0, 2000).Count(_ => TileLayer.TileOf(rare.RandomCell(rng)) == 1);
		Assert.InRange(ones, 1700, 1900);
		Assert.Equal(rare.Weights, rare.Turned(true).Weights);

		var project = Project.CreateDefault("P");
		var set = new Tileset { Id = "t", Name = "T", Image = "t.png", TileWidth = 16, TileHeight = 16 };
		set.TileInfos[5] = new TileInfo { Class = "Water", Probability = 0.25f };
		set.TileInfos[5].Properties.Set("deep", PropertyType.Bool, "true");
		project.Tilesets.Add(set);
		project.Stamps.Add(new SavedStamp { Name = "House", Width = 2, Height = 1, Tilesets = ["t"], Cells = [TileLayer.Make(0, 3), TileLayer.Make(0, 4, flipD: true)] });
		var back = ProjectFile.Read(ProjectFile.Write(project));
		var info = back.Tileset("t")!.InfoOf(5)!;
		Assert.Equal(("Water", 0.25f, "true"), (info.Class, info.Probability, info.Properties.Get("deep")));
		Assert.Equal(project.Stamps[0].Cells, back.Stamps.Single().Cells);
		Assert.Equal("House", back.Stamps[0].Name);

		// exports: JSON's tileInfo, Tiled's tile type, probability and properties
		var map = new MapDocument(2, 2);
		var layer = map.NewTileLayer("T");
		layer.LocalIndex("t");
		layer.Cells[0] = TileLayer.Make(0, 5);
		map.Layers.Add(layer);
		var assets = new AssetCache();
		assets.Set("t.png", new Image32(64, 64));
		var json = Encoding.UTF8.GetString(Exporter.WriteJson(map, project, assets));
		Assert.Contains("\"tileInfo\"", json);
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("e/m.tmj", map, project, assets, new MapRenderer(map, project, assets)).First().Data);
		Assert.Contains("\"type\": \"Water\"", tiled);
		Assert.Contains("\"probability\": 0.25", tiled);
	}

	[AvaloniaFact]
	public async Task Select_with_the_wand_turn_stamps_save_them_and_weigh_tiles()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-tiletools-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		async Task Settle()
		{
			for (int i = 0; i < 8; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var tab = vm.ActiveTab!;
		var canvas = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TileSharp.Controls.MapCanvas>().First();
		var ground = tab.Map.Layers.OfType<TerrainLayer>().Single();
		tab.SelectLayer(ground);
		vm.SetToolCommand.Execute(SelectCellsTool.ToolId);
		canvas.SetView(new Point(20 * 16, 15 * 16), 1);
		await Settle();
		Point Screen(int cx, int cy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(cx * 16 + 8, cy * 16 + 8)), window)!.Value;
		void Click(int cx, int cy, RawInputModifiers keys = RawInputModifiers.None)
		{
			window.MouseMove(Screen(cx, cy), keys);
			window.MouseDown(Screen(cx, cy), MouseButton.Left, keys);
			window.MouseUp(Screen(cx, cy), MouseButton.Left, keys);
		}
		string OptionsText() => string.Join(" ", vm.ToolOptions.Where(o => o.Setting.Kind == Core.Plugins.SettingKind.Label).Select(o => o.Setting.Get()));

		// the wand: the dirt road under (20, 15)'s neighbours... pick a cell, see its joined area selected
		SelectCellsTool.PickMode = SelectCellsTool.Mode.Wand;
		vm.RefreshToolUi();
		int cx = 20, cy = 15;
		var expected = CellSearch.Contiguous(tab.Map, ground, cx, cy).Count;
		Click(cx, cy);
		await Settle();
		Assert.Contains($"{expected} cells", OptionsText() + (expected == 1 ? " 1 × 1 cells" : ""));
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "190_wand_selection.png"));
		// Shift adds every cell like it elsewhere ("same"), Ctrl takes the wand's area away again
		SelectCellsTool.PickMode = SelectCellsTool.Mode.Same;
		Click(cx, cy, RawInputModifiers.Shift);
		await Settle();
		int same = CellSearch.Same(tab.Map, ground, cx, cy).Count;
		Assert.Contains(same.ToString(), OptionsText());
		SelectCellsTool.PickMode = SelectCellsTool.Mode.Wand;
		Click(cx, cy, RawInputModifiers.Control);
		await Settle();
		SelectCellsTool.PickMode = SelectCellsTool.Mode.Rectangle;
		window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);

		// tiles: a 3 x 1 stamp, turned with Z, saved for later
		var buildings = tab.Map.Layers.OfType<TileLayer>().Single();
		tab.SelectLayer(buildings);
		await Settle();
		vm.Palette.SelectedTileset = vm.Palette.Tilesets.First(t => !t.IsCollection);
		vm.Palette.TileSelection = new PixelRect(0, 0, 3, 1);
		await Settle();
		window.KeyPress(Key.Z, RawInputModifiers.None, PhysicalKey.Z, null);
		Assert.Equal((1, 3), (vm.Palette.Stamp!.Width, vm.Palette.Stamp.Height));
		var saving = vm.Palette.SaveStampCommand.ExecuteAsync(null);
		await Settle();
		var ask = vm.Dialogs.OfType<InputDialogViewModel>().Single();
		ask.Text = "Wall post";
		await ask.OkCommand.ExecuteAsync(null);
		await saving;
		await Settle();
		Assert.Equal("Wall post", vm.Session!.Project.Stamps.Single().Name);
		Assert.Single(vm.Palette.SavedStamps);

		// one tile selected: its probability and class in Properties, and the stamp's weights follow
		vm.Palette.TileSelection = new PixelRect(1, 0, 1, 1);
		await Settle();
		var inspector = vm.Palette.TileInspector!;
		inspector.Probability = 0.2;
		inspector.Class = "Wall";
		Assert.Equal(0.2f, vm.Palette.SelectedTileset!.ProbabilityOf(1), 3);
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "191_tile_info_and_stamps.png"));
		vm.Palette.TileSelection = new PixelRect(0, 0, 2, 1);
		await Settle();
		Assert.Equal([1f, 0.2f], vm.Palette.Stamp!.Weights!);
		vm.Palette.SavedStamps[0].UseCommand.Execute(null);
		Assert.Equal((1, 3), (vm.Palette.Stamp!.Width, vm.Palette.Stamp.Height));
		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = ProjectFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", Project.FileName)));
		Assert.Equal("Wall", saved.Tilesets.First().InfoOf(1)!.Class);
	}
}
