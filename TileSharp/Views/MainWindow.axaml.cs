using Avalonia.Controls;
using TileSharp.ViewModels;

namespace TileSharp.Views;

public partial class MainWindow : Window
{
	bool _confirmed;

	public MainWindow()
	{
		InitializeComponent();
	}

	/// <summary>Asks about unsaved maps and project settings before the window closes.</summary>
	protected override async void OnClosing(WindowClosingEventArgs e)
	{
		base.OnClosing(e);
		if (_confirmed || DataContext is not MainViewModel { HasUnsavedChanges: true } vm)
			return;
		e.Cancel = true;
		if (await vm.ConfirmCloseAllAsync())
		{
			_confirmed = true;
			Close();
		}
	}
}
