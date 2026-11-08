using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Layers: groups, offset, parallax and tint, highlighting the current layer.</summary>
public class LayerGroupTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";
	static readonly Rgba Red = new(200, 20, 20);

	/// <summary>A 4 x 1 map of 4-pixel cells with a red tile in the first cell, in a group.</summary>
	static (MapDocument map, Project project, AssetCache assets, TileLayer tiles, GroupLayer group) RedTileInGroup()
	{
		var project = new Project();
		project.Tilesets.Add(new Tileset { Id = "t", Image = "t.png", TileWidth = 4, TileHeight = 4 });
		var img = new Image32(4, 4);
		img.Fill(Red);
		var assets = new AssetCache();
		assets.Set("t.png", img);
		var map = new MapDocument(4, 1) { TileSize = 4 };
		var group = new GroupLayer { Name = "G" };
		var tiles = map.NewTileLayer("T");
		tiles.Parent = group;
		tiles.LocalIndex("t");
		tiles.Cells[0] = TileLayer.Make(0, 0);
		map.Layers.Add(tiles);
		map.Layers.Add(group);
		return (map, project, assets, tiles, group);
	}

	[Fact]
	public void Moving_goes_in_and_out_of_groups_like_the_panel_shows()
	{
		// bottom first: A, then group G holding C1 and C2 (the panel: G, C2, C1, A)
		var map = new MapDocument(2, 2);
		var a = map.NewTileLayer("A");
		var g = new GroupLayer { Name = "G" };
		var c1 = map.NewTileLayer("C1");
		var c2 = map.NewTileLayer("C2");
		c1.Parent = c2.Parent = g;
		map.Layers.AddRange([a, c1, c2, g]);
		string Order() => string.Join(" ", map.Layers.Select(l => l.Parent != null ? $"{l.Parent.Name}/{l.Name}" : l.Name));

		Assert.True(LayerTree.MoveUp(map, a)); // into the open group, at its bottom
		Assert.Equal("G/A G/C1 G/C2 G", Order());
		Assert.True(LayerTree.MoveDown(map, a)); // and out again below it
		Assert.Equal("A G/C1 G/C2 G", Order());
		Assert.True(LayerTree.MoveUp(map, c2)); // the group's top layer leaves it upwards
		Assert.Equal("A G/C1 G C2", Order());
		Assert.True(LayerTree.MoveDown(map, c2)); // and goes back in at the top
		Assert.Equal("A G/C1 G/C2 G", Order());
		Assert.False(LayerTree.MoveUp(map, g));
		g.Collapsed = true; // a folded group is passed by in one step
		Assert.True(LayerTree.MoveUp(map, a));
		Assert.Equal("G/C1 G/C2 G A", Order());
		Assert.True(LayerTree.MoveDown(map, a));
		Assert.Equal("A G/C1 G/C2 G", Order());
		g.Collapsed = false;

		// a group moves with what's in it, and undo puts order and groups back exactly
		var top = map.NewTileLayer("Top");
		map.Layers.Add(top);
		var move = new LayerTreeCommand(map, "Move", m => LayerTree.MoveUp(m, g));
		move.Do();
		Assert.Equal("A Top G/C1 G/C2 G", Order());
		move.Undo();
		Assert.Equal("A G/C1 G/C2 G Top", Order());
		move.Do();
		Assert.True(move.Changed);

		var wrap = new LayerTreeCommand(map, "Group", m => LayerTree.Wrap(m, a, new GroupLayer { Name = "W" }));
		wrap.Do();
		Assert.Equal("W/A W Top G/C1 G/C2 G", Order());
		Assert.Equal(1, a.Depth);
		var ungroup = new LayerTreeCommand(map, "Ungroup", m => LayerTree.Ungroup(m, (GroupLayer)a.Parent!));
		ungroup.Do();
		Assert.Null(a.Parent);
		Assert.DoesNotContain(map.Layers, l => l.Name == "W");
		var remove = new LayerTreeCommand(map, "Delete", m => LayerTree.Remove(m, g));
		remove.Do();
		Assert.Equal(["A", "Top"], map.Layers.Select(l => l.Name));
		remove.Undo();
		Assert.Equal(5, map.Layers.Count);
		Assert.Equal(g, c1.Parent);
	}

	[Fact]
	public void Groups_pass_on_visibility_opacity_offset_and_tint()
	{
		var (map, project, assets, tiles, group) = RedTileInGroup();
		Image32 Render() => new MapRenderer(map, project, assets).RenderMap();
		Assert.Equal(Red, Render().Get(1, 1));

		group.OffsetX = 4; // the group's offset moves its layers
		tiles.OffsetX = 4;
		Assert.Equal((8, 0), tiles.TotalOffset);
		var moved = Render();
		Assert.Equal(0, moved.Get(1, 1).A);
		Assert.Equal(Red, moved.Get(9, 1));
		group.OffsetX = tiles.OffsetX = 0;

		group.Tint = new Rgba(128, 255, 255);
		tiles.Tint = new Rgba(255, 255, 255, 128);
		Assert.Equal(new Rgba(128, 255, 255, 128), tiles.TotalTint);
		var tinted = Render().Get(1, 1);
		Assert.InRange(tinted.R, 95, 105); // 200 halved
		Assert.InRange(tinted.A, 120, 135);
		group.Tint = tiles.Tint = null;

		group.Opacity = 0.5f;
		Assert.InRange(Render().Get(1, 1).A, 120, 135);
		group.Visible = false;
		Assert.False(tiles.IsShown);
		Assert.Equal(0, Render().Get(1, 1).A);
		// exports that keep these apart draw the layer as it is
		Assert.Equal(Red, new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Plain = true }).Get(1, 1));
		group.Locked = true;
		Assert.True(tiles.IsLocked);

		// highlighting fades the others
		group.Visible = true;
		group.Opacity = 1;
		var faded = new MapRenderer(map, project, assets).RenderMap(new RenderOptions { Fade = l => 0.25f });
		Assert.InRange(faded.Get(1, 1).A, 60, 68);
	}

	[Fact]
	public void Groups_offset_parallax_and_tint_are_saved_and_exported()
	{
		var (map, project, assets, tiles, group) = RedTileInGroup();
		group.Collapsed = true;
		group.ParallaxX = 0.5f;
		group.ParallaxY = 0.25f;
		group.Tint = new Rgba(255, 128, 255);
		tiles.OffsetX = 3;
		tiles.OffsetY = -2;
		var top = map.NewTileLayer("Top");
		map.Layers.Add(top);

		var back = MapFile.Read(MapFile.Write(map));
		Assert.Equal(["T", "G", "Top"], back.Layers.Select(l => l.Name));
		var g2 = Assert.IsType<GroupLayer>(back.Layers[1]);
		Assert.Same(g2, back.Layers[0].Parent);
		Assert.Null(back.Layers[2].Parent);
		Assert.True(g2.Collapsed);
		Assert.Equal((0.5f, 0.25f), (g2.ParallaxX, g2.ParallaxY));
		Assert.Equal(new Rgba(255, 128, 255), g2.Tint);
		Assert.Equal((3, -2), (back.Layers[0].OffsetX, back.Layers[0].OffsetY));
		Assert.Equal((0.5f, 0.25f), back.Layers[0].TotalParallax);

		var json = Encoding.UTF8.GetString(Exporter.WriteJson(map, project, assets));
		Assert.Contains("\"type\": \"group\"", json);
		Assert.Contains("\"parallaxOrigin\"", json);
		Assert.Contains("\"offsetX\": 3", json);
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("e/m.tmj", map, project, assets, new MapRenderer(map, project, assets)).First().Data);
		Assert.Contains("\"type\": \"group\"", tiled);
		Assert.Contains("\"parallaxx\": 0.5", tiled);
		Assert.Contains("\"tintcolor\": \"#ffff80ff\"", tiled);
		Assert.Contains("\"offsetx\": 3", tiled);
		Assert.Contains("\"parallaxoriginx\": 8", tiled);
	}

	[AvaloniaFact]
	public async Task Group_fold_hide_offset_parallax_and_highlight_in_the_editor()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-groups-" + Guid.NewGuid().ToString("N")[..8]);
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
		var map = tab.Map;
		var canvas = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TileSharp.Controls.MapCanvas>().First();
		var buildings = map.Layers.OfType<TileLayer>().Single();
		var props = map.Layers.Single(l => l.Name == "Props");
		var ground = map.Layers.OfType<TerrainLayer>().Single();

		// Buildings into a new group; Props moved down goes into it, at the top
		tab.SelectLayer(buildings);
		vm.GroupLayerCommand.Execute(null);
		var group = Assert.IsType<GroupLayer>(tab.ActiveLayer);
		Assert.Same(group, buildings.Parent);
		tab.SelectLayer(props);
		vm.MoveLayerCommand.Execute("down");
		Assert.Same(group, props.Parent);
		Assert.Equal(["Markers", "Group", "Props", "Buildings", "Ground"], tab.Layers.Select(r => r.Name));
		Assert.Equal([0, 0, 1, 1, 0], tab.Layers.Select(r => r.Depth));
		vm.UndoCommand.Execute(null);
		Assert.Null(props.Parent);
		Assert.Equal(["Markers", "Props", "Group", "Buildings", "Ground"], tab.Layers.Select(r => r.Name));
		vm.RedoCommand.Execute(null);
		Assert.Same(group, props.Parent);

		// folding hides its rows; hiding it hides (and protects) what's in it
		tab.Layers.Single(r => r.Layer == group).ToggleCollapsedCommand.Execute(null);
		Assert.Equal(["Markers", "Group", "Ground"], tab.Layers.Select(r => r.Name));
		tab.SelectLayer(buildings); // selecting a layer inside unfolds it
		Assert.False(group.Collapsed);
		tab.Layers.Single(r => r.Layer == group).ToggleVisibleCommand.Execute(null);
		Assert.False(buildings.IsShown);
		Assert.Equal(0.5, tab.Layers.Single(r => r.Layer == buildings).RowOpacity);
		vm.UndoCommand.Execute(null);
		Assert.True(buildings.IsShown);

		// an offset layer is edited where it's drawn
		tab.LayerInspector!.OffsetX = 8;
		Assert.Equal(8, buildings.OffsetX);
		Assert.Equal(new Vector(8, 0), canvas.ToolShift);
		Assert.Contains("offset 8, 0", tab.Layers.Single(r => r.Layer == buildings).LookHint);

		// parallax: the ground scrolls at half speed in its own band
		tab.SelectLayer(ground);
		tab.LayerInspector!.ParallaxX = 0.5;
		tab.LayerInspector!.ParallaxY = 0.5;
		Assert.True(tab.HasParallax);
		Assert.True(tab.Editor.Bands.Count > 1);
		Assert.Contains(tab.Editor.Bands, b => b.Moves && b.Layers!.Contains(ground));
		canvas.SetView(new Point(map.PixelWidth / 2.0 + 64, map.PixelHeight / 2.0), 1);
		Assert.Equal(new Vector(32, 0), canvas.ToolShift); // 64 px right of the centre: half of it
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "200_parallax.png"));
		vm.PreviewParallax = false;
		Assert.Single(tab.Editor.Bands);
		Assert.Equal(new Vector(0, 0), canvas.ToolShift);

		// highlight: the current layer at full strength, the others faded
		tab.SelectLayer(buildings);
		vm.HighlightLayer = true;
		Assert.Same(buildings, tab.Editor.Highlight);
		tab.SelectLayer(group);
		Assert.Same(group, tab.Editor.Highlight);
		canvas.SetView(new Point(20 * 16, 15 * 16), 1);
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "201_groups_and_highlight.png"));
		vm.HighlightLayer = false;
		Assert.Null(tab.Editor.Highlight);

		// saved nested
		await vm.SaveAllCommand.ExecuteAsync(null);
		var saved = MapFile.Read(await File.ReadAllBytesAsync(Path.Combine(parent, "Village", tab.Editor.Path)));
		var savedGroup = saved.Layers.OfType<GroupLayer>().Single();
		Assert.Equal(["Buildings", "Props"], saved.ChildrenOf(savedGroup).Select(l => l.Name));
		Assert.Equal(0.5f, saved.Layers.OfType<TerrainLayer>().Single().ParallaxX);
	}
}
