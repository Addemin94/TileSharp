using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.Controls;
using TileSharp.Core.Model;
using TileSharp.Core.Plugins;
using TileSharp.Plugins;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>Loads the sample Collision plugin from its build output, like the editor does, and uses every extension point.</summary>
/// <remarks>Changes the config folder, so never alongside <see cref="LayoutTests"/>.</remarks>
[Collection("config folder")]
public class PluginTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	/// <summary>samples/CollisionPlugin/bin/&lt;config&gt;/net10.0, next to this test assembly's configuration.</summary>
	static string SamplePluginFolder()
	{
		var testBin = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
		var config = testBin.Parent!.Name; // .../bin/<config>/net10.0
		var repo = testBin.Parent!.Parent!.Parent!.Parent!.FullName;
		return Path.Combine(repo, "samples", "CollisionPlugin", "bin", config, "net10.0");
	}

	static PluginInfo LoadSample()
	{
		var folder = SamplePluginFolder();
		Assert.True(File.Exists(Path.Combine(folder, "plugin.json")), $"build the sample plugin first ({folder})");
		var info = PluginManager.LoadPlugin(folder, PluginSource.User);
		Assert.Null(info.Error);
		Assert.True(info.Loaded);
		return info;
	}

	static void Shot(Avalonia.Controls.Window w, string name)
	{
		Directory.CreateDirectory(Shots);
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		w.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
	}

	static async Task Settle()
	{
		for (int i = 0; i < 5; i++)
		{
			await Task.Delay(20);
			Dispatcher.UIThread.RunJobs();
		}
	}

	[AvaloniaFact]
	public async Task Sample_plugin_adds_a_layer_type_tool_exporter_importer_template_commands_and_a_window()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		Environment.SetEnvironmentVariable("TILESHARP_CONFIG", Path.Combine(Path.GetTempPath(), "tilesharp-config-" + Guid.NewGuid().ToString("N")[..8]));
		var info = LoadSample();
		Assert.Equal("Collision (sample)", info.Name);
		// the plugin's types are its own load context, but share TileSharp's types
		var layerType = Registry.LayerType("sample.collision")!;
		Assert.NotNull(layerType);
		Assert.NotNull(Registry.Exporter("sample.collision-csv"));
		Assert.Contains(Registry.Importers, i => i.Id == "sample.collision-csv");
		Assert.NotNull(Registry.Template("sample.arena"));
		Assert.NotNull(EditorRegistry.Tool("sample.collision-brush"));
		Assert.Equal(2, EditorRegistry.Commands.Count(c => c.Id.StartsWith("sample.")));
		Assert.Single(EditorRegistry.ToolWindows, w => w.Id == "sample.stats");
		// loading it again is a no-op
		Assert.Same(info, PluginManager.LoadPlugin(SamplePluginFolder(), PluginSource.User));

		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-plugin-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
		window.Show();

		// ---- a project from the plugin's template
		vm.NewProjectCommand.Execute(null);
		var dialog = (NewProjectDialogViewModel)vm.Dialogs[^1];
		Assert.Contains(dialog.Templates, t => t.Template.Id == "sample.arena");
		dialog.Select("sample.arena");
		dialog.Name = "Arena Test";
		dialog.ParentPath = parent;
		Shot(window, "60_plugin_template");
		await dialog.CreateCommand.ExecuteAsync(null);
		await Settle();
		var tab = vm.ActiveTab!;
		var collision = tab.Map.Layers.Single(l => l.TypeName == "sample.collision");
		var solid = (bool[])collision.GetType().GetProperty("Solid")!.GetValue(collision)!;
		Assert.Equal(2 * 24 + 2 * 14, solid.Count(b => b)); // the arena's walls
		// the layer row uses the plugin's icon and description
		Assert.Equal("76 solid cells", tab.Layers.Single(l => l.Layer == collision).TypeLabel);
		Assert.Contains(vm.LayerTypeItems, t => t.Id == "sample.collision");

		// ---- the plugin's tool: selecting the collision layer switches to it
		tab.SelectLayer(collision);
		Assert.Equal("sample.collision-brush", vm.Tool?.Id);
		Assert.Contains(vm.ToolItems, t => t.Tool.Id == "sample.collision-brush");
		// ...in the plugin's own mode, after the built-in ones
		Assert.Equal("Collision", vm.ToolGroups.Single(g => g.IsActive).Title);
		Assert.Equal("collision", vm.ToolGroups[^1].Id);
		Assert.Contains(vm.ToolOptions, o => o.Label == "Size");
		var canvas = window.GetVisualDescendants().OfType<MapCanvas>().First();
		canvas.SetView(new Point(192, 128), 3);
		await Settle();
		Point Screen(double wx, double wy) => canvas.TranslatePoint(canvas.WorldToScreen(new Point(wx, wy)), window)!.Value;
		vm.BrushSize = 0;
		window.MouseMove(Screen(8 * 16 + 8, 6 * 16 + 8));
		window.MouseDown(Screen(8 * 16 + 8, 6 * 16 + 8), MouseButton.Left);
		for (int x = 8; x <= 14; x++)
			window.MouseMove(Screen(x * 16 + 8, 6 * 16 + 8));
		window.MouseUp(Screen(14 * 16 + 8, 6 * 16 + 8), MouseButton.Left);
		Assert.Equal(76 + 7, solid.Count(b => b));
		// right button erases (the tool asked for it, so it doesn't pan)
		window.MouseDown(Screen(10 * 16 + 8, 6 * 16 + 8), MouseButton.Right);
		window.MouseUp(Screen(10 * 16 + 8, 6 * 16 + 8), MouseButton.Right);
		Assert.Equal(76 + 6, solid.Count(b => b));
		window.MouseMove(Screen(12 * 16 + 8, 9 * 16 + 8));
		vm.OpenPluginWindow("sample.stats");
		await Settle();
		Shot(window, "61_plugin_tool_and_window");
		vm.UndoCommand.Execute(null);
		vm.UndoCommand.Execute(null);
		Assert.Equal(76, solid.Count(b => b));

		// ---- the plugin's settings in the layer inspector are undoable
		var tint = tab.LayerInspector!.Settings.First(s => s.Label == "Tint");
		tint.Text = "#00ff0080";
		Assert.Equal("#00ff0080", tint.Text);
		vm.UndoCommand.Execute(null);
		Assert.Equal("#db5c5c99", tint.Text);

		// ---- a menu command (ctrl+shift+k clears, undoably)
		var clear = vm.CommandItems.Single(c => c.Command.Id == "sample.clear-collision");
		await clear.RunCommand.ExecuteAsync(null);
		Assert.Equal(0, solid.Count(b => b));
		vm.UndoCommand.Execute(null);
		Assert.Equal(76, solid.Count(b => b));

		// ---- a command that asks a question
		tab.SelectLayer(tab.Map.Layers.Single(l => l.Name == "Objects"));
		vm.Palette.SelectedSprite = new SpriteItem("anything.png", vm.Session!);
		var scatter = vm.CommandItems.Single(c => c.Command.Id == "sample.scatter").RunCommand.ExecuteAsync(null);
		await Settle();
		var ask = (InputDialogViewModel)vm.Dialogs[^1];
		ask.Text = "5";
		await ask.OkCommand.ExecuteAsync(null);
		await scatter;
		Assert.Equal(5, tab.Map.AllObjects.Count());

		// ---- save, export with the plugin exporter (the template added it), import the CSV back
		await vm.SaveAllCommand.ExecuteAsync(null);
		await vm.ExportCommand.ExecuteAsync(null);
		var root = Path.Combine(parent, "Arena Test");
		var csv = File.ReadAllText(Path.Combine(root, "export/arena_collision.csv"));
		Assert.StartsWith("1,1,1", csv);
		using (var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "export/arena.json"))))
			Assert.Equal(24 * 16, json.RootElement.GetProperty("layers")[1].GetProperty("solid").GetArrayLength());
		var imported = await vm.ImportMapAsync("walls.csv", System.Text.Encoding.UTF8.GetBytes("1,1,1\n1,0,1\n1,1,1\n"));
		Assert.Equal("maps/walls.tsmap", imported);
		Assert.Equal((3, 3), (vm.ActiveTab!.Map.Width, vm.ActiveTab.Map.Height));

		// ---- the plugin list knows about it
		vm.ShowSettingsCommand.Execute("Plugins");
		await Settle();
		var settings = (SettingsViewModel)vm.Dialogs[^1];
		Assert.Contains(settings.Plugins, p => p.Name == "Collision (sample)" && p.State == "loaded");
		Shot(window, "62_plugins_page");
		await settings.DoneCommand.ExecuteAsync(null);

		window.Close();
		Directory.Delete(parent, true);
	}
}
