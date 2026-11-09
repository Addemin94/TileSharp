using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Model;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Worlds: maps laid out together.</summary>
public class WorldTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	[Fact]
	public void Worlds_are_saved_and_written_for_Tiled()
	{
		var world = new World { Name = "Overworld" };
		world.Maps.Add(new WorldMap { Path = "maps/village.tsmap" });
		world.Maps.Add(new WorldMap { Path = "maps/forest.tsmap", X = 640, Y = -160 });
		var back = WorldFile.Read(WorldFile.Write(world));
		Assert.Equal("Overworld", back.Name);
		Assert.Equal([("maps/village.tsmap", 0, 0), ("maps/forest.tsmap", 640, -160)], back.Maps.Select(m => (m.Path, m.X, m.Y)));

		var tiled = Encoding.UTF8.GetString(WorldFile.WriteTiled(world, "export/tiled/overworld.world",
			m => m.Path.Contains("forest") ? null : ("export/tiled/village.tmj", 640, 480)));
		Assert.Contains("\"type\": \"world\"", tiled);
		Assert.Contains("\"fileName\": \"village.tmj\"", tiled);
		Assert.Contains("\"width\": 640", tiled);
		Assert.DoesNotContain("forest", tiled); // not exported: left out
	}

	[AvaloniaFact]
	public async Task Maps_are_laid_out_dragged_and_saved_in_a_world()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-world-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		var root = Path.Combine(parent, "Village");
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
		// a second map to lay out beside the village
		await vm.DuplicateItemCommand.ExecuteAsync(vm.Maps.Single());
		await Settle();
		Assert.Equal(2, vm.Maps.Count);
		vm.ActiveDocument = vm.Documents.OfType<MapTabViewModel>().First(t => t.Path == "maps/village.tsmap");

		// a new world starts with the current map
		var making = vm.NewWorldCommand.ExecuteAsync(null);
		await Settle();
		var ask = vm.Dialogs.OfType<InputDialogViewModel>().Single();
		ask.Text = "Overworld";
		await ask.OkCommand.ExecuteAsync(null);
		await making;
		await Settle();
		var world = Assert.IsType<WorldTabViewModel>(vm.ActiveDocument);
		Assert.Equal("maps/village.tsmap", world.Maps.Single().Path);
		Assert.Single(vm.WorldEntries);
		Assert.NotNull(world.Maps[0].Picture);

		// the copy goes to the right of it
		await world.Candidates.Single().AddCommand.ExecuteAsync(null);
		var copy = world.Maps.Single(m => m.Path != "maps/village.tsmap");
		Assert.Equal((640, 0), (copy.X, copy.Y));

		// dragged down by about 100 px: it lands on a whole cell
		var canvas = window.GetVisualDescendants().OfType<WorldCanvas>().Single();
		canvas.Fit();
		await Settle();
		Point Screen(double x, double y) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(x, y)), window)!.Value;
		window.MouseMove(Screen(900, 200));
		window.MouseDown(Screen(900, 200), MouseButton.Left);
		window.MouseMove(Screen(900, 250));
		window.MouseMove(Screen(900, 301));
		window.MouseUp(Screen(900, 301), MouseButton.Left);
		await Settle();
		Assert.Same(copy, world.Selected);
		Assert.Equal(640, copy.X);
		Assert.InRange(copy.Y, 96, 112);
		Assert.Equal(0, copy.Y % 16);
		Assert.True(world.IsDirty);
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "250_world.png"));
		vm.UndoCommand.Execute(null);
		Assert.Equal(0, copy.Y);
		vm.RedoCommand.Execute(null);
		int y = copy.Y;

		await vm.SaveCommand.ExecuteAsync(null);
		Assert.False(world.IsDirty);
		var saved = WorldFile.Read(await File.ReadAllBytesAsync(Path.Combine(root, world.Path)));
		Assert.Equal([(0, 0), (640, y)], saved.Maps.Select(m => (m.X, m.Y)));

		// a Tiled world next to the Tiled exports
		vm.SelectedProfile = vm.Session!.Project.ExportProfiles.First(p => p.Steps.Any(s => s.Kind == ExportKind.Tiled));
		await world.ExportTiledCommand.ExecuteAsync(null);
		var tiledWorld = await File.ReadAllTextAsync(Path.Combine(root, "export", "tiled", "overworld.world"));
		Assert.Contains("\"fileName\": \"village.tmj\"", tiledWorld);
		Assert.Contains($"\"y\": {y}", tiledWorld);

		// a place typed in moves the selected map, one undo step
		world.Selected = copy;
		world.SelectedX = 1000;
		world.SelectedY = -48;
		Assert.Equal((1000, -48), (copy.X, copy.Y));
		vm.UndoCommand.Execute(null);
		Assert.Equal((1000, y), (copy.X, copy.Y));
		Assert.Equal(1000, world.SelectedX);

		// a map made while the world is open is offered at once
		await vm.DuplicateItemCommand.ExecuteAsync(vm.Maps.First());
		await Settle();
		Assert.Equal(3, vm.Maps.Count);
		Assert.Contains(world.Candidates, c => vm.Maps.Any(m => m.Path == c.Path));

		// props are drawn, and can be hidden
		vm.ActiveDocument = world;
		var village = world.Maps.Single(m => m.Path == "maps/village.tsmap");
		var withProps = Pixels(village.Picture!);
		world.ShowProps = false;
		await Settle();
		Assert.NotEqual(withProps, Pixels(world.Maps.Single(m => m.Path == "maps/village.tsmap").Picture!));
	}

	static byte[] Pixels(Avalonia.Media.Imaging.Bitmap bmp)
	{
		var size = bmp.PixelSize;
		var bytes = new byte[size.Width * size.Height * 4];
		var handle = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
		try
		{
			bmp.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, size.Width * 4);
		}
		finally
		{
			handle.Free();
		}
		return bytes;
	}
}
