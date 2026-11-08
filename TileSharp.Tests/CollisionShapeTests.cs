using System.Numerics;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Collisions;
using TileSharp.Core.Export;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Collision made of several shapes: boxes, circles and polygons on one tile or sprite.</summary>
public class CollisionShapeTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	/// <summary>A wedge: the lower-left half of a 16 x 16 tile (a slope), plus a post in the top-right corner.</summary>
	static Collision Wedge() => Collision.Of(
	[
		TileShape.Polygon([new Vector2(0, 0), new Vector2(16, 16), new Vector2(0, 16)]),
		new TileShape(ShapeKind.Box, 12, 0, 4, 4),
	]);

	[Fact]
	public void Several_shapes_are_saved_and_one_stays_simple()
	{
		Assert.Equal(CollisionKind.Box, Collision.Of([new TileShape(ShapeKind.Box, 1, 2, 3, 4)]).Kind);
		Assert.Equal(CollisionKind.Circle, Collision.Of([new TileShape(ShapeKind.Circle, 0, 0, 8, 8)]).Kind);
		Assert.Equal(Collision.None, Collision.Of([]));
		var wedge = Wedge();
		Assert.Equal(CollisionKind.Shapes, wedge.Kind);
		Assert.True(wedge.Blocks);
		Assert.Equal("2 shapes", wedge.Describe);
		Assert.Equal((0f, 0f, 16f, 16f), wedge.Area(16, 16));

		var project = new Project();
		var set = new Tileset { Id = "t", Image = "t.png", TileWidth = 16, TileHeight = 16 };
		set.Collisions[3] = wedge;
		project.Tilesets.Add(set);
		project.SpriteCollisions["rock.png"] = Collision.Of([new TileShape(ShapeKind.Circle, 0, 0, 8, 8), new TileShape(ShapeKind.Box, 8, 4, 8, 4)]);
		var back = ProjectFile.Read(ProjectFile.Write(project));
		var parts = back.Tileset("t")!.CollisionOf(3).Parts(16, 16);
		Assert.Equal([ShapeKind.Polygon, ShapeKind.Box], parts.Select(p => p.Kind));
		Assert.Equal(wedge.Shapes![0].Points, parts[0].Points);
		Assert.Equal(2, back.SpriteCollision("rock.png").Parts(16, 8).Count);
	}

	[Fact]
	public void Polygons_block_and_turn_with_the_tile()
	{
		var project = new Project();
		var set = new Tileset { Id = "t", Image = "t.png", TileWidth = 16, TileHeight = 16 };
		set.Collisions[0] = Wedge();
		project.Tilesets.Add(set);
		var assets = new AssetCache();
		assets.Set("t.png", new Image32(16, 16));
		var map = new MapDocument(3, 1) { TileSize = 16 };
		var layer = map.NewTileLayer("T");
		layer.LocalIndex("t");
		layer.Cells[0] = TileLayer.Make(0, 0);
		layer.Cells[1] = TileLayer.Make(0, 0, flipX: true);
		layer.Cells[2] = TileLayer.Turned(TileLayer.Make(0, 0), clockwise: true);
		map.Layers.Add(layer);
		var cm = CollisionMap.Build(map, project, assets, 4); // 4 x 4 sub-cells of 4 px per cell
		bool At(double x, double y) => cm[(int)(x / cm.Step), (int)(y / cm.Step)];
		// the wedge: lower-left blocks, upper-right doesn't, except the post in the corner
		Assert.True(At(2, 14));
		Assert.False(At(10, 6));
		Assert.True(At(14, 2));
		// flipped: the slope goes the other way and the post is top-left
		Assert.True(At(16 + 14, 14));
		Assert.False(At(16 + 6, 6));
		Assert.True(At(16 + 2, 2));
		// turned a quarter clockwise: the solid half is top-left, the post bottom-right
		Assert.True(At(32 + 2, 2));
		Assert.False(At(32 + 10, 10));
		Assert.True(At(32 + 14, 14));

		// the Tiled export keeps the shapes in the tileset, like its collision editor does
		var tiled = Encoding.UTF8.GetString(TiledExport.Write("e/m.tmj", map, project, assets, new MapRenderer(map, project, assets)).First().Data);
		Assert.Contains("\"objectgroup\"", tiled);
		Assert.Contains("\"polygon\"", tiled);
	}

	[Fact]
	public void A_turned_sprite_exports_its_exact_polygons()
	{
		var project = new Project();
		project.SpriteCollisions["log.png"] = Collision.Of([new TileShape(ShapeKind.Box, 0, 12, 32, 4), new TileShape(ShapeKind.Circle, 12, 0, 8, 8)]);
		var assets = new AssetCache();
		assets.Set("log.png", new Image32(32, 16));
		var map = new MapDocument(8, 8) { TileSize = 16 };
		var layer = new ObjectLayer { Name = "O" };
		var log = map.NewObject(ObjectKind.Sprite, 64, 64);
		log.Sprite = "log.png";
		log.Rotation = 90;
		layer.Objects.Add(log);
		map.Layers.Add(layer);
		var cm = CollisionMap.Build(map, project, assets, 4);
		var shapes = cm.Shapes;
		Assert.Equal(2, shapes.Count);
		var bar = shapes.Single(s => s.IsPolygon);
		// the log's bottom bar, turned clockwise round its foot: now upright, just right of the anchor
		Assert.InRange(bar.X, 63.5f, 64.5f);
		Assert.InRange(bar.W, 3.5f, 4.5f);
		Assert.InRange(bar.H, 31.5f, 32.5f);
		Assert.True(shapes.Single(s => s.IsCircle).W is > 7.5f and < 8.5f);
		var json = Encoding.UTF8.GetString(CollisionExport.Write(map, cm, false));
		Assert.Contains("\"kind\":\"polygon\"", json);
		Assert.Contains("\"kind\":\"circle\"", json);
	}

	[AvaloniaFact]
	public async Task Polygons_and_added_shapes_are_drawn_in_the_collision_editor()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-colshapes-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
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
		var tileset = vm.Session!.Project.Tilesets[0];
		vm.ShowCollision = true;
		var tab = vm.ActiveTab!;
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Buildings"));
		await vm.Session.Assets.EnsureAsync(["art/tiles/village.png"]);
		vm.Palette.Rebuild();
		vm.Palette.SelectedTileset = tileset;
		vm.Palette.TileSelection = new PixelRect(1, 6, 1, 1); // a fence
		await Settle();
		int fence = 6 * 16 + 1;
		var editor = window.GetVisualDescendants().OfType<CollisionEditor>().Single();
		Point At(double px, double py)
		{
			double scale = Math.Max(1, Math.Floor(Math.Min((editor.Bounds.Width - 16) / 16, (editor.Bounds.Height - 16) / 16)));
			double ox = Math.Round((editor.Bounds.Width - 16 * scale) / 2), oy = Math.Round((editor.Bounds.Height - 16 * scale) / 2);
			return editor.TranslatePoint(new Point(ox + px * scale, oy + py * scale), window)!.Value;
		}
		void Click(double px, double py, MouseButton button = MouseButton.Left, RawInputModifiers keys = RawInputModifiers.None)
		{
			window.MouseMove(At(px, py), keys);
			window.MouseDown(At(px, py), button, keys);
			window.MouseUp(At(px, py), button, keys);
		}

		// a triangle, point by point, closed by clicking the first point again
		await vm.Palette.SetCollisionCommand.ExecuteAsync("polygon");
		Assert.Equal("polygon", editor.Mode);
		Click(0, 16);
		await Task.Delay(400); // not a double-click
		Click(8, 4);
		await Task.Delay(400);
		Click(16, 16);
		await Task.Delay(400);
		Click(0, 16);
		await Settle();
		var c = tileset.CollisionOf(fence);
		Assert.Equal(CollisionKind.Shapes, c.Kind);
		Assert.Equal([new Vector2(0, 16), new Vector2(8, 4), new Vector2(16, 16)], c.Shapes!.Single().Points!);

		// Shift+drag adds a box beside it
		await vm.Palette.SetCollisionCommand.ExecuteAsync("box");
		window.MouseMove(At(0.2, 0.2), RawInputModifiers.Shift);
		window.MouseDown(At(0.2, 0.2), MouseButton.Left, RawInputModifiers.Shift);
		window.MouseMove(At(3.8, 3.8), RawInputModifiers.Shift);
		window.MouseUp(At(3.8, 3.8), MouseButton.Left, RawInputModifiers.Shift);
		await Settle();
		Assert.Equal([ShapeKind.Polygon, ShapeKind.Box], tileset.CollisionOf(fence).Shapes!.Select(s => s.Kind));
		Assert.Contains("2 shapes", vm.Palette.CollisionText);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "220_collision_shapes.png"));

		// right-click takes the polygon away: the box is left, a plain box again
		Click(8, 12, MouseButton.Right);
		await Settle();
		Assert.Equal(new Collision(CollisionKind.Box, 0, 0, 4, 4), tileset.CollisionOf(fence));
		// a drag without Shift replaces
		window.MouseMove(At(4.2, 8.2));
		window.MouseDown(At(4.2, 8.2), MouseButton.Left);
		window.MouseMove(At(11.8, 15.8));
		window.MouseUp(At(11.8, 15.8), MouseButton.Left);
		await Settle();
		Assert.Equal(new Collision(CollisionKind.Box, 4, 8, 8, 8), tileset.CollisionOf(fence));
	}
}
