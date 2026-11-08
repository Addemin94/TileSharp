using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Terrain sets in their own files, static tiles for corner patterns, and the terrain set editor.</summary>
public class TerrainSetTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Magenta = new(255, 0, 255), Cyan = new(0, 255, 255);

	[Fact]
	public void Sets_have_their_own_files_with_static_tiles()
	{
		var project = Project.CreateDefault("T");
		var set = project.TerrainSets[0];
		set.TileSize = 32;
		set.Tiles[new TerrainCorners(2, 2, 1, 1)] = [new TileRef("terrains/sheet.png", 32, 0), new TileRef("terrains/sheet.png", 64, 0)];
		set.Tiles[TerrainCorners.Of(TerrainCorners.TopLeft, 4, 0)] = [new TileRef("terrains/water.png", 0, 96)];
		var back = TerrainSetFile.Read(TerrainSetFile.Write(set), "terrains/basic.tsterrain");
		Assert.Equal("terrains/basic.tsterrain", back.Path);
		Assert.Equal(32, back.TileSize);
		Assert.Equal(set.Tiles.Keys.OrderBy(k => k.GetHashCode()), back.Tiles.Keys.OrderBy(k => k.GetHashCode()));
		Assert.Equal(set.Tiles[new TerrainCorners(2, 2, 1, 1)], back.Tiles[new TerrainCorners(2, 2, 1, 1)]);
		Assert.Equal(TerrainSetFile.Write(set), TerrainSetFile.Write(back));

		// the project file only keeps sets that have no file of their own yet
		Assert.Contains("\"terrainSets\"", System.Text.Encoding.UTF8.GetString(ProjectFile.Write(project)));
		var files = ProjectFile.Files(project);
		Assert.Equal([Project.FileName, "terrains/basic.tsterrain"], files.Select(f => f.Path));
		Assert.DoesNotContain("\"terrainSets\"", System.Text.Encoding.UTF8.GetString(files[0].Data));
		Assert.Empty(ProjectFile.Read(files[0].Data).TerrainSets);
	}

	[Fact]
	public void The_sheet_layout_has_every_pattern_once_and_repeats_seamlessly()
	{
		Assert.Equal(Enumerable.Range(0, 16), TerrainSheet.Layout.Order());
		int Corner(int slot, int bit) => (TerrainSheet.Layout[slot] & bit) != 0 ? 1 : 0;
		for (int slot = 0; slot < 16; slot++)
		{
			int x = slot % 4, y = slot / 4;
			int right = y * 4 + (x + 1) % 4, below = (y + 1) % 4 * 4 + x;
			Assert.Equal(Corner(slot, TerrainCorners.TopRight), Corner(right, TerrainCorners.TopLeft));
			Assert.Equal(Corner(slot, TerrainCorners.BottomRight), Corner(right, TerrainCorners.BottomLeft));
			Assert.Equal(Corner(slot, TerrainCorners.BottomLeft), Corner(below, TerrainCorners.TopLeft));
			Assert.Equal(Corner(slot, TerrainCorners.BottomRight), Corner(below, TerrainCorners.TopRight));
		}
	}

	/// <summary>A 4 x 4 grass map with dirt on the top corner row; cell (1, 0) is dirt on top, grass below.</summary>
	static (MapDocument map, Project project, AssetCache assets) Field()
	{
		var project = Project.CreateDefault("T");
		var map = new MapDocument(4, 4) { TileSize = 16 };
		var ground = map.NewTerrainLayer("Ground", project.TerrainSets[0].Id);
		Array.Fill(ground.Corners, (byte)1);
		for (int x = 0; x <= 4; x++)
			ground.Corners[x] = 2;
		map.Layers.Add(ground);
		var assets = new AssetCache();
		var sheet = new Image32(32, 16);
		for (int y = 0; y < 16; y++)
			for (int x = 0; x < 16; x++)
			{
				sheet.Set(x, y, Magenta);
				if (y < 8)
					sheet.Set(16 + x, y, Cyan); // a piece: top half only
			}
		assets.Set("sheet.png", sheet);
		return (map, project, assets);
	}

	[Fact]
	public void Static_tiles_replace_automatic_ones()
	{
		var (map, project, assets) = Field();
		var set = project.TerrainSets[0];
		var auto = new MapRenderer(map, project, assets).RenderMap();
		Assert.NotEqual(Magenta, auto.Get(24, 8));

		// dirt on top, grass below: that exact cell is the static tile, everywhere along the edge
		set.Tiles[TerrainCorners.Of(TerrainCorners.TopLeft | TerrainCorners.TopRight, 2, 1)] = [new TileRef("sheet.png", 0, 0)];
		var whole = new MapRenderer(map, project, assets).RenderMap();
		for (int x = 0; x < 64; x++)
			for (int y = 0; y < 16; y++)
				Assert.Equal(Magenta, whole.Get(x, y));
		Assert.Equal(auto.Get(24, 40), whole.Get(24, 40)); // grass cells stay automatic

		// a piece of dirt instead: drawn over the automatic grass, with the grass showing through its transparency
		set.Tiles.Clear();
		set.Tiles[TerrainCorners.Of(TerrainCorners.TopLeft | TerrainCorners.TopRight, 2, 0)] = [new TileRef("sheet.png", 16, 0)];
		var piece = new MapRenderer(map, project, assets).RenderMap();
		Assert.Equal(Cyan, piece.Get(24, 2));
		Assert.NotEqual(Cyan, piece.Get(24, 12));
		Assert.NotEqual(Magenta, piece.Get(24, 12));

		// a missing image: automatic again
		set.Tiles[TerrainCorners.Of(TerrainCorners.TopLeft | TerrainCorners.TopRight, 2, 0)] = [new TileRef("gone.png", 0, 0)];
		Assert.Equal(auto.Pixels, new MapRenderer(map, project, assets).RenderMap().Pixels);

		// cells at another size scale the tile
		set.Tiles.Clear();
		set.Tiles[TerrainCorners.Of(TerrainCorners.TopLeft | TerrainCorners.TopRight, 2, 1)] = [new TileRef("sheet.png", 0, 0)];
		map.TileSize = 32;
		Assert.Equal(Magenta, new MapRenderer(map, project, assets).RenderMap().Get(60, 30));
	}

	[Fact]
	public async Task Opening_a_project_moves_its_sets_into_files()
	{
		var root = Path.Combine(Path.GetTempPath(), "tilesharp-sets-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(root);
		// an older project: the set lives in the project file
		await File.WriteAllBytesAsync(Path.Combine(root, Project.FileName), ProjectFile.Write(Project.CreateDefault("Old")));
		var session = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.True(session.IsDirty);
		await session.SaveAsync();
		var file = Path.Combine(root, "terrains", "basic.tsterrain");
		Assert.True(File.Exists(file));
		Assert.DoesNotContain("terrainSets", await File.ReadAllTextAsync(Path.Combine(root, Project.FileName)));

		// a copied set file gets an id of its own; a removed set's file goes with the next save
		File.Copy(file, Path.Combine(root, "terrains", "copy.tsterrain"));
		var again = await ProjectSession.OpenAsync(Workspace.FromPath(root));
		Assert.Equal(2, again.Project.TerrainSets.Count);
		Assert.Equal(2, again.Project.TerrainSets.Select(s => s.Id).Distinct().Count());
		Assert.NotNull(again.Project.TerrainSet("basic"));
		again.RemoveSet(again.Project.TerrainSets.Single(s => s.Path == "terrains/copy.tsterrain"));
		await again.SaveAsync();
		Assert.False(File.Exists(Path.Combine(root, "terrains", "copy.tsterrain")));
		Assert.True(File.Exists(file));

		// renaming moves the file; the id (which maps use) stays
		var basic = again.Project.TerrainSet("basic")!;
		await again.RenameSetAsync(basic, "Meadow");
		await again.SaveAsync();
		Assert.Equal("terrains/meadow.tsterrain", basic.Path);
		Assert.False(File.Exists(file));
		Assert.Equal("basic", TerrainSetFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, "terrains", "meadow.tsterrain"))).Id);
	}

	[AvaloniaFact]
	public async Task The_editor_shows_every_pattern_and_takes_static_tiles()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-editor-" + Guid.NewGuid().ToString("N")[..8]);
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
		// the terrains palette's shortcut opens the set at the selected terrain
		var map = vm.ActiveTab!;
		map.SelectLayer(map.Map.Layers.Single(l => l is TerrainLayer));
		await Settle();
		vm.Palette.SelectedTerrain = vm.Palette.Terrains.Single(t => t.Name == "Water");
		var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "EditTerrainSetButton");
		Assert.True(button.IsEffectivelyVisible);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "139_terrain_palette_shortcut.png"));
		button.Command!.Execute(null);
		await Settle();
		var fromPalette = Assert.IsType<TerrainSetTabViewModel>(vm.ActiveDocument);
		Assert.Equal("Water", fromPalette.SelectedTerrain?.Name);
		vm.ActiveDocument = map;
		await Settle();

		// the starter's set is a file, listed in the Project window
		var set = vm.Session!.Project.TerrainSets[0];
		Assert.True(File.Exists(Path.Combine(root, set.Path!)));
		var entry = vm.TerrainSetEntries.Single();
		await vm.OpenItemCommand.ExecuteAsync(entry);
		var tab = Assert.IsType<TerrainSetTabViewModel>(vm.ActiveDocument);
		Assert.Same(fromPalette, tab); // one tab per set
		await Settle();
		Assert.True(vm.HasTerrainSet);
		Assert.NotNull(window.GetVisualDescendants().OfType<TerrainSetInspector>().FirstOrDefault(i => i.IsEffectivelyVisible));

		// dirt over grass: 16 patterns, all automatic, each with a picture
		tab.SelectedTerrain = tab.Terrains.Single(t => t.Name == "Dirt");
		tab.Over = tab.OverChoices.Single(o => o.Name == "Grass");
		await Settle();
		Assert.All(tab.Slots, s => Assert.False(s.IsStatic));
		Assert.All(tab.Slots, s => Assert.NotNull(s.Picture));
		Assert.Equal("all automatic", tab.StaticCount);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "140_terrain_set_editor.png"));

		// over any terrain: the pieces of dirt, transparent around them
		tab.Over = tab.OverChoices[0];
		await Settle();
		Assert.True(tab.IsPieces);
		Assert.True(tab.Slots.Single(s => s.Mask == 0).IsEmpty);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "142_terrain_set_pieces.png"));
		tab.Over = tab.OverChoices.Single(o => o.Name == "Grass");
		await Settle();

		// bake: an image with the automatic tiles, and the 14 mixed patterns use it
		await tab.BakeCommand.ExecuteAsync(null);
		await Settle();
		Assert.Equal(14, tab.Slots.Count(s => s.IsStatic));
		var baked = tab.Source!;
		Assert.StartsWith("terrains/", baked);
		Assert.True(File.Exists(Path.Combine(root, baked)));
		var bakedImage = Png.Decode(await File.ReadAllBytesAsync(Path.Combine(root, baked)));
		Assert.Equal(set.TileSize * 4, bakedImage.Width);
		// baking changes nothing on screen: the static tiles are what was drawn automatically
		var slot = tab.Slots.First(s => s.Mask == (TerrainCorners.TopLeft | TerrainCorners.TopRight));
		var rendered = TerrainPainter.RenderCell(set, slot.Corners, set.TileSize, vm.Session.Assets);
		var automatic = TerrainPainter.RenderCell(set, slot.Corners, set.TileSize, vm.Session.Assets, staticTiles: false);
		Assert.Equal(automatic.Pixels, rendered.Pixels);

		// pick one tile for a pattern from the browser, then add a variant; undo goes back step by step
		tab.SelectedSlot = slot;
		tab.PickTiles(new PixelRect(0, 0, 1, 1), addVariant: false);
		Assert.Equal([new TileRef(baked, 0, 0)], set.TilesFor(slot.Corners));
		tab.PickTiles(new PixelRect(1, 0, 1, 1), addVariant: true);
		Assert.Equal(2, set.TilesFor(slot.Corners).Count);
		Assert.Equal(2, tab.SelectedTiles.Count);
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "141_terrain_set_static.png"));
		vm.UndoCommand.Execute(null);
		Assert.Single(set.TilesFor(slot.Corners));
		vm.UndoCommand.Execute(null);
		Assert.Equal(slot.Slot % 4 * set.TileSize, set.TilesFor(slot.Corners)[0].X); // as baked
		tab.MakeAutomaticCommand.Execute(null);
		Assert.Empty(set.TilesFor(slot.Corners));
		Assert.Equal(13, tab.Slots.Count(s => s.IsStatic));

		// save: the set's file has the static tiles; reopening the project reads them back
		await vm.SaveCommand.ExecuteAsync(null);
		Assert.False(tab.IsDirty);
		var saved = TerrainSetFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, set.Path!)));
		Assert.Equal(13, saved.Tiles.Count);

		// unsaved changes thrown away when the tab closes without saving
		tab.ClearStaticCommand.Execute(null);
		Assert.Empty(set.Tiles);
		Assert.True(tab.IsDirty);
		tab.Close();
		vm.Documents.Remove(tab);
		Assert.Equal(13, set.Tiles.Count);
		Assert.False(vm.Session.IsSetDirty(set));
	}
}
