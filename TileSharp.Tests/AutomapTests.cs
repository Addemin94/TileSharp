using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Automapping: rules that fill layers from what's painted.</summary>
public class AutomapTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	const int Wall = 5, Shadow = 9, Flower = 12;

	static AutoRule ShadowRule() => new()
	{
		Name = "Shadows under walls",
		When =
		[
			new AutoCondition { Layer = "Walls", Match = AutoMatch.Tiles, Tileset = "t", Tiles = [Wall] },
			new AutoCondition { Layer = "Walls", DY = 1, Match = AutoMatch.Empty },
		],
		Output = "Shadows",
		OutY = 1,
		Stamp = new SavedStamp { Width = 1, Height = 1, Tilesets = ["t"], Cells = [TileLayer.Make(0, Shadow)] },
	};

	[Fact]
	public void A_rule_fills_its_layer_afresh_and_undoes()
	{
		var project = new Project();
		project.Tilesets.Add(new Tileset { Id = "t", Image = "t.png" });
		var map = new MapDocument(6, 4);
		var walls = map.NewTileLayer("Walls");
		walls.LocalIndex("t");
		map.Layers.Add(walls);
		// a wall two high at x 2 (its top has wall below it: no shadow there), one high at x 3
		walls.Cells[0 * 6 + 2] = walls.Cells[1 * 6 + 2] = TileLayer.Make(0, Wall);
		walls.Cells[1 * 6 + 3] = TileLayer.Make(0, Wall);

		var run = Automap.Run(map, project, [ShadowRule()])!;
		var shadows = Assert.IsType<TileLayer>(map.Layers.Single(l => l.Name == "Shadows"));
		Assert.Same(shadows, run.Created.Single());
		Assert.Equal(2, shadows.Cells.Count(c => c != 0));
		Assert.Equal(Shadow, TileLayer.TileOf(shadows.Cells[2 * 6 + 2]));
		Assert.Equal(Shadow, TileLayer.TileOf(shadows.Cells[2 * 6 + 3]));
		Assert.Equal(2, run.ChangedCells);
		// the same again changes nothing
		Assert.Null(Automap.Run(map, project, [ShadowRule()]));

		// a wall taken away: its shadow goes too
		walls.Cells[1 * 6 + 3] = 0;
		var again = Automap.Run(map, project, [ShadowRule()])!;
		Assert.Equal(0u, shadows.Cells[2 * 6 + 3]);
		again.Undo();
		Assert.NotEqual(0u, shadows.Cells[2 * 6 + 3]);
		run.Undo();
		Assert.DoesNotContain(map.Layers, l => l.Name == "Shadows");
		run.Do();
		Assert.Contains(shadows, map.Layers);

		// rules are kept in the project
		project.AutoRules.Add(ShadowRule());
		var back = ProjectFile.Read(ProjectFile.Write(project)).AutoRules.Single();
		Assert.Equal(("Shadows under walls", "Shadows", 1, 2), (back.Name, back.Output, back.OutY, back.When.Count));
		Assert.Equal(AutoMatch.Empty, back.When[1].Match);
		Assert.Equal([Wall], back.When[0].Tiles);
		Assert.Equal(TileLayer.Make(0, Shadow), back.Stamp.Cells.Single());
	}

	[Fact]
	public void Chance_scatters_on_a_terrain_the_same_way_every_run()
	{
		var project = new Project();
		project.Tilesets.Add(new Tileset { Id = "t", Image = "t.png" });
		var set = new TerrainSet { Id = "s" };
		set.Terrains.Add(new TerrainDef { Name = "Grass" });
		set.Terrains.Add(new TerrainDef { Name = "Water" });
		project.TerrainSets.Add(set);
		var map = new MapDocument(40, 40);
		var ground = map.NewTerrainLayer("Ground", "s");
		Array.Fill(ground.Corners, (byte)1);
		// a pond in the middle: no flowers there, nor on the cells touching it
		for (int y = 10; y <= 30; y++)
			for (int x = 10; x <= 30; x++)
				ground.Corners[y * map.CornersW + x] = 2;
		map.Layers.Add(ground);
		var rule = new AutoRule
		{
			When = [new AutoCondition { Layer = "Ground", Match = AutoMatch.Terrain, Terrain = 1 }],
			Output = "Flowers",
			Chance = 0.25f,
			Stamp = new SavedStamp { Width = 1, Height = 1, Tilesets = ["t"], Cells = [TileLayer.Make(0, Flower)] },
		};
		Automap.Run(map, project, [rule]);
		var flowers = map.Layers.OfType<TileLayer>().Single(l => l.Name == "Flowers");
		int count = flowers.Cells.Count(c => c != 0);
		int grassCells = 40 * 40 - 22 * 22;
		Assert.InRange(count, grassCells * 0.18, grassCells * 0.32);
		for (int y = 9; y <= 30; y++)
			for (int x = 9; x <= 30; x++)
				Assert.Equal(0u, flowers.Cells[y * 40 + x]);
		var first = (uint[])flowers.Cells.Clone();
		Assert.Null(Automap.Run(map, project, [rule]));
		Assert.Equal(first, flowers.Cells);
	}

	[AvaloniaFact]
	public async Task Rules_are_made_from_the_palette_and_run_on_the_map()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-automap-" + Guid.NewGuid().ToString("N")[..8]);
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
		var map = vm.ActiveTab!;
		var buildings = map.Map.Layers.OfType<TileLayer>().Single();
		map.SelectLayer(buildings);
		await Settle();

		vm.OpenAutomapCommand.Execute(null);
		var tab = Assert.IsType<AutomapTabViewModel>(vm.ActiveDocument);
		await Settle();
		Assert.Contains("Buildings", tab.LayerNames);
		tab.AddRuleCommand.Execute(null);
		var rule = tab.SelectedRule!;
		rule.Name = "Grass under buildings";
		// "the cell on Buildings has any tile" → a grass tile (tile 0 of the palette's tileset) on "Under"
		var condition = rule.Conditions.Single();
		condition.Layer = "Buildings";
		condition.Match = condition.Matches.Single(m => m.Match == AutoMatch.NotEmpty);
		vm.Palette.SelectedTileset = vm.Palette.Tilesets.First(t => !t.IsCollection);
		vm.Palette.TileSelection = new PixelRect(3, 0, 1, 1);
		await Settle();
		rule.UseStampCommand.Execute(null);
		rule.Output = "Under";
		Assert.NotNull(rule.StampPicture);
		Assert.Single(vm.Session!.Project.AutoRules);
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "240_automapping.png"));

		tab.RunCommand.Execute(null);
		var under = map.Map.Layers.OfType<TileLayer>().Single(l => l.Name == "Under");
		Assert.Equal(buildings.Cells.Count(c => c != 0), under.Cells.Count(c => c != 0));
		Assert.Contains("Automapped", vm.Status);
		vm.ActiveDocument = map;
		vm.UndoCommand.Execute(null);
		Assert.DoesNotContain(map.Map.Layers, l => l.Name == "Under");
		vm.RedoCommand.Execute(null);
		Assert.Contains(map.Map.Layers, l => l.Name == "Under");

		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = ProjectFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", Project.FileName)));
		Assert.Equal("Grass under buildings", saved.AutoRules.Single().Name);
	}
}
