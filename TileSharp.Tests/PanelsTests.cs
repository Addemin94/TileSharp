using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Model;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Minimap, history, Search Everywhere, grid options, snapping, and files changed by other programs.</summary>
public class PanelsTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	[Fact]
	public void Search_matches_letters_in_order_and_ranks_word_starts()
	{
		Assert.True(SearchViewModel.Score("New World…", "nwo") > 0);
		Assert.True(SearchViewModel.Score("New Map…", "nm") > 0);
		Assert.Equal(-1, SearchViewModel.Score("Minimap", "xyz"));
		Assert.True(SearchViewModel.Score("Group Layer", "gl") > SearchViewModel.Score("Toggle", "gl"));
		Assert.True(SearchViewModel.Score("Minimap", "mini") > SearchViewModel.Score("Run Automapping", "mini"));
	}

	[AvaloniaFact]
	public async Task Minimap_history_search_snapping_and_outside_changes()
	{
		// view preferences are remembered: keep them out of the real settings
		var previous = Environment.GetEnvironmentVariable("TILESHARP_CONFIG");
		Environment.SetEnvironmentVariable("TILESHARP_CONFIG", Path.Combine(Path.GetTempPath(), "tilesharp-config-" + Guid.NewGuid().ToString("N")[..8]));
		PanelSizes.Reload();
		try
		{
			await Run();
		}
		finally
		{
			Environment.SetEnvironmentVariable("TILESHARP_CONFIG", previous);
			PanelSizes.Reload();
		}
	}

	async Task Run()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-panels-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		var root = Path.Combine(parent, "Village");
		async Task Settle(int rounds = 8)
		{
			for (int i = 0; i < rounds; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		await Settle();
		var tab = vm.ActiveTab!;
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();

		// snapping: a quarter cell, and Ctrl would give pixels
		int keep = SnapSettings.Division;
		try
		{
			SnapSettings.Choice = "¼ cell";
			var ctx = new ToolContext(vm, canvas);
			Assert.Equal((12f, 4f), ctx.Snap(new Point(13.2, 2.4)));
			SnapSettings.Choice = "Pixels";
			Assert.Equal((13f, 2f), ctx.Snap(new Point(13.2, 2.4)));
			Assert.Equal((16f, 0f), ctx.Snap(new Point(13.2, 2.4), grid: true));
		}
		finally
		{
			SnapSettings.Division = keep;
		}

		// grid every 2 cells with a strong line every 10, and the minimap: a click in it goes there
		tab.ShowGrid = true;
		vm.GridEvery = 2;
		vm.GridMajor = 10;
		vm.ShowMinimap = true;
		canvas.SetView(new Point(100, 100), 2);
		await Settle();
		Directory.CreateDirectory(Shots);
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "260_minimap_and_grid.png"));
		// the minimap sits top right; its middle is the map's middle
		var d = tab.Map;
		double k = Math.Min(180.0 / d.Width, 180.0 / d.Height);
		var mid = new Point(canvas.Bounds.Width - Math.Max(24, d.Width * k) - 20 + 4 + d.Width * k / 2, 64 + 4 + d.Height * k / 2);
		var spot = canvas.TranslatePoint(mid, window)!.Value;
		window.MouseDown(spot, MouseButton.Left);
		window.MouseUp(spot, MouseButton.Left);
		Assert.InRange(canvas.Center.X, d.PixelWidth / 2.0 - 8, d.PixelWidth / 2.0 + 8);
		Assert.InRange(canvas.Center.Y, d.PixelHeight / 2.0 - 8, d.PixelHeight / 2.0 + 8);
		vm.ShowMinimap = false;
		vm.GridEvery = 1;
		vm.GridMajor = 0;

		// history: two renames, back to the start, forward to the first
		var layer = tab.ActiveLayer!;
		string original = layer.Name;
		tab.LayerInspector!.Name = "First";
		tab.LayerInspector!.Name = "Second";
		var history = vm.History;
		Assert.Equal(("Rename layer", "Rename layer", "Opened"), (history[0].Name, history[1].Name, history[^1].Name));
		Assert.True(history[0].IsCurrent);
		history[^1].GoCommand.Execute(null);
		Assert.Equal(original, layer.Name);
		// undone steps stay listed (greyed) on top, the furthest first
		history = vm.History;
		Assert.Equal(2, history.Count(h => !h.IsDone));
		history[1].GoCommand.Execute(null);
		Assert.Equal("First", layer.Name);

		// Search Everywhere: Shift twice opens it, "minim" finds the minimap, Enter turns it on
		window.KeyPress(Key.LeftShift, RawInputModifiers.Shift, PhysicalKey.ShiftLeft, null);
		window.KeyRelease(Key.LeftShift, RawInputModifiers.None, PhysicalKey.ShiftLeft, null);
		window.KeyPress(Key.LeftShift, RawInputModifiers.Shift, PhysicalKey.ShiftLeft, null);
		window.KeyRelease(Key.LeftShift, RawInputModifiers.None, PhysicalKey.ShiftLeft, null);
		await Settle();
		var search = Assert.IsType<SearchViewModel>(vm.Dialogs.Single());
		search.Query = "minim";
		Assert.Equal("Minimap", search.Selected!.Name);
		search.Query = "ground";
		Assert.Contains(search.Results, r => r.Kind.StartsWith("Layer"));
		search.Query = "minim";
		await Settle();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "261_search_everywhere.png"));
		window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
		await Settle();
		Assert.Empty(vm.Dialogs);
		Assert.True(vm.ShowMinimap);
		vm.ShowMinimap = false;

		// another program changes the map file: the open map (saved, nothing unsaved) is read again
		await vm.SaveAllCommand.ExecuteAsync(null);
		await Task.Delay(3200); // past the window in which our own saves are ignored
		var file = Path.Combine(root, tab.Path);
		var changed = MapFile.Read(await File.ReadAllBytesAsync(file));
		changed.Name = "Village (edited elsewhere)";
		await File.WriteAllBytesAsync(file, MapFile.Write(changed));
		for (int i = 0; i < 60 && vm.ActiveTab?.Map.Name != changed.Name; i++)
			await Settle(2);
		Assert.Equal("Village (edited elsewhere)", vm.ActiveTab!.Map.Name);
		Assert.Contains("reloaded", vm.Status);
	}
}
