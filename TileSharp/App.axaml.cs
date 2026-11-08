using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TileSharp.Services;
using TileSharp.ViewModels;
using TileSharp.Views;

namespace TileSharp;

public partial class App : Application
{
	public override void Initialize()
	{
		AvaloniaXamlLoader.Load(this);
	}

	[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026",
		Justification = "Only removes the data-annotation validator plugin; no reflection over user types.")]
	public override void OnFrameworkInitializationCompleted()
	{
		// Avoid duplicate validations from both Avalonia and the CommunityToolkit.
		foreach (var plugin in BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray())
			BindingPlugins.DataValidators.Remove(plugin);

		// installed plugins first, so their tools and layer types are there from the start
		TileSharp.Plugins.PluginManager.LoadUserPlugins();
		var vm = new MainViewModel();
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			desktop.MainWindow = new MainWindow { DataContext = vm };
			// TileSharp.Desktop <folder> [map.tsmap]  opens a folder straight away
			if (desktop.Args is { Length: > 0 } args && Directory.Exists(args[0]))
				Dispatcher.UIThread.Post(async () => await vm.OpenWorkspaceAsync(Workspace.FromPath(args[0]), args.Length > 1 ? args[1] : null));
		}
		else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
		{
			singleView.MainView = new MainView { DataContext = vm };
		}

		base.OnFrameworkInitializationCompleted();
	}
}
