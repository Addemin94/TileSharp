using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TileSharp.Core.Model;
using TileSharp.Core.Structures;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp.Tests;

/// <summary>The showcase template opened in the editor: everything it holds loads, and each map and the world open.</summary>
public class ShowcaseTests
{
	static readonly string Shots = Environment.GetEnvironmentVariable("TILESHARP_SHOTS") ?? "/tmp/tilesharp-shots";

	[AvaloniaFact]
	public async Task The_showcase_opens_with_its_maps_world_and_project_data()
	{
		Environment.SetEnvironmentVariable("TILESHARP_NO_RECENT", "1");
		var parent = Path.Combine(Path.GetTempPath(), "tilesharp-showcase-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(parent);
		var vm = new MainViewModel();
		var window = new MainWindow { DataContext = vm, Width = 1600, Height = 960 };
		window.Show();
		async Task Settle(int rounds = 10)
		{
			for (int i = 0; i < rounds; i++)
			{
				await Task.Delay(20);
				Dispatcher.UIThread.RunJobs();
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			}
		}
		void Shot(string name)
		{
			Directory.CreateDirectory(Shots);
			window.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
		}

		// the New Project dialog offers it between the starter and the empty project (plugins' templates come after)
		vm.NewProjectCommand.Execute(null);
		await Settle();
		var dialog = vm.Dialogs.OfType<NewProjectDialogViewModel>().Single();
		Assert.Equal(["starter", "showcase", "empty"], dialog.Templates.Select(t => t.Template.Id).Take(3));
		dialog.Select("showcase");
		await Settle();
		Shot("300_showcase_new_project");
		vm.CancelDialog();

		await vm.CreateProjectAsync(await Workspace.CreateNewAsync(parent, null, "Showcase"), "Showcase", "showcase");
		await Settle(20);
		var s = vm.Session!;
		Assert.Equal("maps/village.tsmap", vm.ActiveTab!.Path);
		Assert.Equal(["maps/village.tsmap", "maps/woodland.tsmap", "maps/wyrmlair.tsmap"], vm.Maps.Select(m => m.Path));
		Assert.Single(vm.WorldEntries);
		Assert.Equal(["Dungeon", "Overworld"], s.Project.TerrainSets.Select(t => t.Name).Order());
		Assert.Single(s.Project.Surfaces);
		Assert.Contains(s.Project.TerrainSets.SelectMany(t => t.Terrains), t => t.SurfaceLook != null);
		Assert.Equal(2, s.Project.Templates.Count);
		Assert.Equal(2, StructureLibrary.For(s.Project).Structures.Count);
		Assert.Equal(2, vm.LibraryEntries.Count);
		Shot("301_showcase_village");

		await vm.OpenMapAsync("maps/woodland.tsmap");
		await Settle(20);
		Assert.Contains(vm.ActiveTab!.Map.Layers, l => l is ImageLayer { HasParallax: true });
		Shot("302_showcase_woodland");

		await vm.OpenMapAsync("maps/wyrmlair.tsmap");
		await Settle(20);
		Assert.Equal(TerrainSetKind.Edges, s.Project.TerrainSet(vm.ActiveTab!.Map.LayersOf<TerrainLayer>().First().TerrainSetId)!.Kind);
		Shot("303_showcase_lair");

		var world = await vm.OpenWorldAsync(vm.WorldEntries[0].Path);
		await Settle(20);
		Assert.Equal(3, world!.Maps.Count);
		Shot("304_showcase_world");
		// headless input redraws every open window: a big one left open would slow the tests after this one
		window.Close();
	}
}
