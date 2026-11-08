using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using TileSharp.Controls;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>The window's layout: side panels resize by dragging their inner edge, and remember it.</summary>
[Collection("config folder")]
public class LayoutTests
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
	public async Task Side_panels_resize_by_dragging_and_remember_their_width()
	{
		// a config folder of its own, so the user's real settings stay untouched
		var config = Path.Combine(Path.GetTempPath(), "tilesharp-config-" + Guid.NewGuid().ToString("N")[..8]);
		var previous = Environment.GetEnvironmentVariable("TILESHARP_CONFIG");
		Environment.SetEnvironmentVariable("TILESHARP_CONFIG", config);
		try
		{
			await Resize(config);
		}
		finally
		{
			// the other tests get the default widths again
			Environment.SetEnvironmentVariable("TILESHARP_CONFIG", previous);
			PanelSizes.Reload();
		}
	}

	static async Task Resize(string config)
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		PanelSizes.Reload();
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-layout-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);

		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		Control Named(string name) => window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
		PanelResizer HandleOf(Control panel) => window.GetVisualDescendants().OfType<PanelResizer>().Single(r => r.Target == panel);
		Point Middle(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
		void Drag(Control handle, double dx)
		{
			var from = Middle(handle);
			window.MouseMove(from);
			window.MouseDown(from, MouseButton.Left);
			window.MouseMove(from + new Point(dx / 2, 0));
			window.MouseMove(from + new Point(dx, 0));
			window.MouseUp(from + new Point(dx, 0), MouseButton.Left);
		}

		// the left panel: dragging its right edge to the right widens it
		var left = Named("LeftPanel");
		Assert.Equal(280, left.Bounds.Width);
		var leftHandle = HandleOf(left);
		Assert.Equal(left.TranslatePoint(new Point(left.Bounds.Width, 0), window)!.Value.X, Middle(leftHandle).X, 0); // it sits on the edge
		Drag(leftHandle, 80);
		await Settle();
		Assert.Equal(360, left.Bounds.Width);

		// Properties sits on the right: dragging its left edge to the left widens it
		var props = Named("PropertiesPanel");
		Drag(HandleOf(props), -60);
		await Settle();
		Assert.Equal(370, props.Bounds.Width);

		// it can't get too narrow, or take over the window
		Drag(leftHandle, -400);
		await Settle();
		Assert.Equal(180, left.Bounds.Width);
		Drag(leftHandle, 2000);
		await Settle();
		Assert.True(left.Bounds.Width <= window.Bounds.Width * 0.5);
		Directory.CreateDirectory(Shots);
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, "100_wide_left_panel.png"));

		// double-click puts it back
		var at = Middle(leftHandle);
		window.MouseMove(at);
		window.MouseDown(at, MouseButton.Left);
		window.MouseUp(at, MouseButton.Left);
		window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
		window.MouseUp(at, MouseButton.Left);
		await Settle();
		Drag(leftHandle, 40);
		await Settle();
		Assert.Equal(320, left.Bounds.Width);

		// remembered: a new window opens with the same widths
		var saved = await File.ReadAllTextAsync(Path.Combine(config, "settings.json"));
		Assert.Contains("\"left\": 320", saved);
		Assert.Contains("\"properties\": 370", saved);
		var vm2 = new MainViewModel();
		var window2 = new MainWindow { DataContext = vm2, Width = 1500, Height = 900 };
		window2.Show();
		await Settle();
		var left2 = window2.GetVisualDescendants().OfType<Control>().First(c => c.Name == "LeftPanel");
		Assert.Equal(320, left2.Width);
		window2.Close();
	}

	[AvaloniaFact]
	public async Task The_tileset_palette_pans_with_the_middle_button_and_zooms_with_ctrl_wheel()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-palette-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();
		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Village"), "Village", "starter");
		await Settle();
		var tab = vm.ActiveTab!;
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Buildings"));
		await vm.Session!.Assets.EnsureAsync(["art/tiles/village.png"]);
		vm.Palette.Rebuild();
		await Settle();
		var palette = window.GetVisualDescendants().OfType<TilesetView>().First(v => v.Name == "TilesetPalette");
		var viewer = palette.FindAncestorOfType<ScrollViewer>()!;
		var selection = vm.Palette.TileSelection;
		Assert.True(viewer.Extent.Width > viewer.Viewport.Width, "the 16-column tileset is wider than the palette");

		// middle-drag: the tileset follows the pointer; the selection stays
		var at = viewer.TranslatePoint(new Point(viewer.Viewport.Width * 0.7, 60), window)!.Value;
		window.MouseMove(at);
		window.MouseDown(at, MouseButton.Middle);
		window.MouseMove(at + new Point(-50, -20));
		window.MouseMove(at + new Point(-100, -40));
		window.MouseUp(at + new Point(-100, -40), MouseButton.Middle);
		await Settle();
		Assert.Equal(100, viewer.Offset.X, 0);
		Assert.Equal(40, viewer.Offset.Y, 0);
		Assert.Equal(selection, vm.Palette.TileSelection);

		// Ctrl+wheel zooms, keeping the tile under the pointer under the pointer
		var pointer = viewer.TranslatePoint(new Point(80, 80), window)!.Value;
		var imageBefore = window.TranslatePoint(pointer, palette)!.Value / palette.Scale;
		window.MouseMove(pointer);
		window.MouseWheel(pointer, new Vector(0, 1), RawInputModifiers.Control);
		await Settle();
		Assert.Equal(3, palette.Scale);
		var imageAfter = window.TranslatePoint(pointer, palette)!.Value / palette.Scale;
		Assert.Equal(imageBefore.X, imageAfter.X, 0);
		Assert.Equal(imageBefore.Y, imageAfter.Y, 0);
		// the plain wheel still scrolls instead
		window.MouseWheel(pointer, new Vector(0, -1));
		await Settle();
		Assert.Equal(3, palette.Scale);
	}
}
