using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Getting around: the current map follows you to other tabs; back, forward and tab cycling.</summary>
public class NavigationTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	static async Task Settle()
	{
		for (int i = 0; i < 6; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	[AvaloniaFact]
	public async Task The_layers_follow_the_current_map_and_tabs_have_a_history()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-nav-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var village = vm.ActiveTab!;
		Assert.Same(village, vm.CurrentMap);
		Assert.False(vm.IsAwayFromMap);
		var layers = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "LayerList");
		Assert.Equal(4, layers.ItemCount);

		// in the pixel editor the Layers panel still shows the village's layers, and the map switcher names it
		var image = (await vm.OpenImageAsync("art/tiles/village.png"))!;
		await Settle();
		Assert.Same(image, vm.ActiveDocument);
		Assert.Same(village, vm.CurrentMap);
		Assert.True(vm.IsAwayFromMap);
		Assert.Equal(4, layers.ItemCount);
		Assert.Equal(village.Title, vm.MapWidgetText);
		Assert.False(vm.ShowMapPalette); // the pixel editor's colours instead
		Directory.CreateDirectory(Shots);
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "120_layers_from_pixel_editor.png"));

		// export works from here: it exports the current map
		await vm.ExportCommand.ExecuteAsync(null);
		Assert.True(File.Exists(Path.Combine(parent, "Village", "export", "village.png")));

		// clicking a layer goes back to the map, with that layer selected
		var row = layers.GetVisualDescendants().OfType<ListBoxItem>().ElementAt(2); // Buildings
		var at = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value;
		window.MouseDown(at, MouseButton.Left);
		window.MouseUp(at, MouseButton.Left);
		await Settle();
		Assert.Same(village, vm.ActiveDocument);
		Assert.Equal("Buildings", village.ActiveLayer?.Name);

		// back and forward through the tabs visited
		await vm.OpenGeneratorCommand.ExecuteAsync(null);
		var generator = vm.ActiveDocument;
		Assert.True(vm.IsAwayFromMap);
		window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
		Assert.Same(village, vm.ActiveDocument);
		window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
		Assert.Same(image, vm.ActiveDocument);
		window.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
		Assert.Same(village, vm.ActiveDocument);
		Assert.True(vm.CanGoForward);
		// the toolbar's arrows beside the main menu do the same (and grey out at the ends)
		var back = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "BackButton");
		var forward = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ForwardButton");
		await Settle();
		Assert.True(back.IsEffectivelyEnabled);
		Assert.True(forward.IsEffectivelyEnabled);
		void Click(Button b)
		{
			var p = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
			window.MouseDown(p, MouseButton.Left);
			window.MouseUp(p, MouseButton.Left);
		}
		Click(forward);
		await Settle();
		Assert.Same(generator, vm.ActiveDocument);
		Assert.False(forward.IsEffectivelyEnabled);
		Click(back);
		await Settle();
		Assert.Same(village, vm.ActiveDocument);
		Directory.CreateDirectory(Shots);
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "121_back_forward.png"));
		// Alt+M from anywhere: back to the map
		vm.ActiveDocument = generator;
		window.KeyPress(Key.M, RawInputModifiers.Alt, PhysicalKey.M, null);
		Assert.Same(village, vm.ActiveDocument);

		// Ctrl+Tab cycles through the tabs (village, image, generator), wrapping round
		window.KeyPress(Key.Tab, RawInputModifiers.Control, PhysicalKey.Tab, null);
		Assert.Same(image, vm.ActiveDocument);
		window.KeyPress(Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.Tab, null);
		Assert.Same(village, vm.ActiveDocument);
		window.KeyPress(Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.Tab, null);
		Assert.Same(generator, vm.ActiveDocument);

		// closing a tab goes back to where you came from, not just the neighbour
		vm.ActiveDocument = image;
		vm.ActiveDocument = generator;
		await vm.CloseTabCommand.ExecuteAsync(generator);
		Assert.Same(image, vm.ActiveDocument);

		// with the map closed there's no current map, and the Layers panel says how to get one
		await vm.CloseTabCommand.ExecuteAsync(village);
		await Settle();
		Assert.Null(vm.CurrentMap);
		Assert.Equal(0, layers.ItemCount);
		Assert.Equal("No map open", vm.MapWidgetText);
		Assert.False(vm.IsAwayFromMap);
	}
}
