using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TileSharp.ViewModels;

namespace TileSharp.Views;

public partial class MainView : UserControl
{
	public MainView()
	{
		InitializeComponent();
		// right-clicking a Project row makes it the keyboard target too
		ProjectPanel.AddHandler(ContextRequestedEvent, (_, e) =>
		{
			if ((e.Source as Control)?.DataContext is ProjectItem item)
				Vm?.SelectProjectItem(item);
		}, RoutingStrategies.Tunnel);
		// clicking a layer while another tab is open goes back to its map (the lock and eye buttons don't)
		LayerList.AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (Vm is not { IsAwayFromMap: true } vm || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) != null)
				return;
			Dispatcher.UIThread.Post(() => vm.GoToCurrentMapCommand.Execute(null));
		}, RoutingStrategies.Tunnel);
		// a collision shape drawn in the palette's editor applies to every selected tile or sprite
		CollisionEditor.Drawn += shape => _ = Vm?.Palette.ApplyDrawnCollision(shape);
		// several sprites can be selected (Ctrl/Shift+click): the scatter tools mix them
		SpriteList.SelectionChanged += (_, _) =>
		{
			if (Vm is { } vm && SpriteList.SelectedItems is { } items)
				vm.Palette.SetSpriteSelection(items.OfType<SpriteItem>());
		};
		MapFlyoutList.SelectionChanged += (_, _) =>
		{
			if (MapFlyoutList.SelectedItem is MapEntry m && Vm is { } vm)
			{
				MapFlyoutList.SelectedItem = null;
				MapWidget.Flyout?.Hide();
				_ = vm.OpenMapAsync(m.Path);
			}
		};
	}

	/// <summary>A recent project's folder name; the full path shows under it.</summary>
	public static readonly IValueConverter FolderName = new FuncValueConverter<string?, string?>(path =>
		path == null ? null : Path.GetFileName(path.TrimEnd('/', '\\')) is { Length: > 0 } name ? name : path);

	MainViewModel? Vm => DataContext as MainViewModel;
	MainViewModel? _subscribed;

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_subscribed != null)
			_subscribed.PropertyChanged -= OnVmChanged;
		_subscribed = Vm;
		if (Vm is { } vm)
		{
			vm.StorageProvider = () => TopLevel.GetTopLevel(this)?.StorageProvider;
			vm.Clipboard = () => TopLevel.GetTopLevel(this)?.Clipboard;
			vm.Launcher = () => TopLevel.GetTopLevel(this)?.Launcher;
			vm.PropertyChanged += OnVmChanged;
			vm.Dialogs.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(FocusDialog, DispatcherPriority.Loaded);
			Canvas.ViewModel = vm;
			PixelCanvas.ViewModel = vm;
			UpdateLeftRows();
		}
	}

	void OnVmChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(MainViewModel.ShowProject) or nameof(MainViewModel.ShowLayers) or nameof(MainViewModel.ShowPalette)
		    or nameof(MainViewModel.HasCurrentMap) or nameof(MainViewModel.HasImage))
			UpdateLeftRows();
	}

	/// <summary>
	/// The left tool window area: top slot (Project or Layers) above the Palette, either can be hidden.
	/// With no map and no image there's nothing to pick from, so the Palette gives its room to the top slot.
	/// </summary>
	void UpdateLeftRows()
	{
		if (Vm is not { } vm)
			return;
		bool top = vm.ShowProject || vm.ShowLayers, bottom = vm.ShowPalette && (vm.HasCurrentMap || vm.HasImage || !top);
		LeftGrid.RowDefinitions[0].Height = top ? new GridLength(bottom ? 2 : 1, GridUnitType.Star) : new GridLength(0);
		LeftGrid.RowDefinitions[2].Height = bottom ? new GridLength(top ? 3 : 1, GridUnitType.Star) : new GridLength(0);
		LeftSplitter.IsVisible = top && bottom;
	}

	/// <summary>Puts the keyboard in the newest dialog's first text box (or the dialog itself).</summary>
	void FocusDialog()
	{
		var box = this.GetVisualDescendants().OfType<TextBox>()
			.LastOrDefault(t => t.Name is "NewMapName" or "NewImageName" or "NewProjectName" or "AssetFilter" or "InputText" or "SearchBox" && t.IsEffectivelyVisible);
		if (box != null)
		{
			box.Focus();
			box.SelectAll();
		}
	}

	void OnDialogClose(object? sender, RoutedEventArgs e) => Vm?.CancelDialog();

	/// <summary>Double-clicking a terrain in the palette opens its set in the terrain set editor, at that terrain.</summary>
	void OnTerrainDoubleTapped(object? sender, TappedEventArgs e)
	{
		if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>() != null)
			Vm?.EditTerrainSetCommand.Execute(null);
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		// shortcuts work wherever focus is, except while typing in a text box
		if (TopLevel.GetTopLevel(this) is { } top)
		{
			top.AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
			top.AddHandler(KeyUpEvent, OnShortcutUp, RoutingStrategies.Tunnel);
		}
	}

	/// <summary>File shortcuts while the keyboard is in the Project window.</summary>
	static bool ProjectShortcut(MainViewModel vm, ProjectItem item, Key key, bool ctrl)
	{
		switch (key)
		{
			case Key.Delete:
				vm.DeleteItemCommand.Execute(item);
				break;
			case Key.F2:
				vm.RenameItemCommand.Execute(item);
				break;
			case Key.Enter:
				vm.OpenItemCommand.Execute(item);
				break;
			case Key.C when ctrl:
				vm.CopyItemCommand.Execute(item);
				break;
			case Key.X when ctrl:
				vm.CutItemCommand.Execute(item);
				break;
			case Key.V when ctrl:
				vm.PasteItemCommand.Execute(item);
				break;
			case Key.D when ctrl:
				vm.DuplicateItemCommand.Execute(item);
				break;
			default:
				return false;
		}
		return true;
	}

	/// <summary>Keys in the Extract view.</summary>
	bool ExtractShortcut(ExtractTabViewModel extract, Key key, bool ctrl)
	{
		switch (key)
		{
			case Key.Delete or Key.Back when !ctrl:
				extract.RemoveSelectedAreaCommand.Execute(null);
				return true;
			case Key.Escape:
				extract.ClearSelectionCommand.Execute(null);
				return true;
			case Key.A when ctrl:
				extract.SelectAllCellsCommand.Execute(null);
				return true;
			case Key.Home:
				ExtractPanel.Sheet.Fit();
				return true;
			case Key.Enter when ctrl:
				extract.ExtractCommand.Execute(null);
				return true;
			default:
				return false;
		}
	}

	/// <summary>Single-key shortcuts while an image is open in the pixel editor.</summary>
	static bool PixelShortcut(MainViewModel vm, ImageTabViewModel image, Key key, bool shift)
	{
		var tools = vm.Pixel;
		switch (key)
		{
			case Key.H when shift:
				image.FlipHorizontalCommand.Execute(null);
				break;
			case Key.V when shift:
				image.FlipVerticalCommand.Execute(null);
				break;
			case Key.V:
				tools.Tool = PixelTool.Pointer;
				break;
			case Key.R when shift:
				image.RotateCommand.Execute(null);
				break;
			case Key.B:
				tools.Tool = PixelTool.Pencil;
				break;
			case Key.E:
				tools.Tool = PixelTool.Eraser;
				break;
			case Key.G:
				tools.Tool = PixelTool.Fill;
				break;
			case Key.I:
				tools.Tool = PixelTool.Picker;
				break;
			case Key.L:
				tools.Tool = PixelTool.Line;
				break;
			case Key.U:
				tools.Tool = PixelTool.Rect;
				break;
			case Key.O:
				tools.Tool = PixelTool.Ellipse;
				break;
			case Key.M:
				tools.Tool = PixelTool.Select;
				break;
			case Key.X:
				tools.SwapColorsCommand.Execute(null);
				break;
			case Key.N when shift:
				tools.MirrorY = !tools.MirrorY;
				break;
			case Key.N:
				tools.MirrorX = !tools.MirrorX;
				break;
			case Key.W:
				image.Seamless = !image.Seamless;
				break;
			case Key.OemOpenBrackets:
				tools.ChangeBrush(-1);
				break;
			case Key.OemCloseBrackets:
				tools.ChangeBrush(1);
				break;
			case Key.Delete:
			case Key.Back:
				image.ClearCommand.Execute(null);
				break;
			// Esc drops the selection first; with none, it puts the paint tools down (back to the pointer)
			case Key.Escape when image.Selection != null || image.Floating != null:
				image.Deselect();
				break;
			case Key.Escape:
				tools.Tool = PixelTool.Pointer;
				break;
			case Key.OemComma:
				image.PreviousFrameCommand.Execute(null);
				break;
			case Key.OemPeriod:
				image.NextFrameCommand.Execute(null);
				break;
			case Key.Enter:
				image.CommitFloating();
				break;
			case Key.Home:
				vm.FitCommand.Execute(null);
				break;
			default:
				return false;
		}
		return true;
	}

	// when Shift was last let go after a tap on its own; the next press within 400 ms counts as Shift twice
	long _lastShift;
	bool _shiftTap;

	void OnShortcutUp(object? sender, KeyEventArgs e)
	{
		if (e.Key is not (Key.LeftShift or Key.RightShift))
			return;
		_lastShift = _shiftTap ? Environment.TickCount64 : 0;
		_shiftTap = false;
	}

	void OnShortcut(object? sender, KeyEventArgs e)
	{
		if (Vm is not { } vm)
			return;
		bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
		bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
		bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

		if (e.Key == Key.Escape && vm.HasDialog)
		{
			vm.CancelDialog();
			e.Handled = true;
			return;
		}
		// Search Everywhere: arrows move through the results, Enter runs one
		if (vm.Dialogs.LastOrDefault() is SearchViewModel search)
		{
			switch (e.Key)
			{
				case Key.Down:
					search.Move(1);
					e.Handled = true;
					return;
				case Key.Up:
					search.Move(-1);
					e.Handled = true;
					return;
				case Key.Enter:
					search.RunCommand.Execute(null);
					e.Handled = true;
					return;
			}
		}
		// Shift twice (like Rider), or Ctrl+Shift+P: Search Everywhere
		if (e.Key is Key.LeftShift or Key.RightShift && e.KeyModifiers == KeyModifiers.Shift)
		{
			if (_lastShift != 0 && Environment.TickCount64 - _lastShift < 400 && !vm.HasDialog)
			{
				_lastShift = 0;
				_shiftTap = false;
				vm.SearchEverywhereCommand.Execute(null);
				e.Handled = true;
				return;
			}
			_shiftTap = true;
		}
		else
		{
			_lastShift = 0;
			_shiftTap = false;
		}
		if (e.Key == Key.P && ctrl && shift && !vm.HasDialog)
		{
			vm.SearchEverywhereCommand.Execute(null);
			e.Handled = true;
			return;
		}
		if (e.Source is TextBox box)
		{
			// Enter commits a field (bindings update when the box loses focus)
			if (e.Key == Key.Enter && !box.AcceptsReturn && !vm.HasDialog)
			{
				Canvas.Focus();
				e.Handled = true;
			}
			if (!(ctrl && e.Key is Key.S or Key.E))
				return;
		}
		if (vm.HasDialog)
			return;
		if (vm.SelectedProjectItem is { } item && e.Source is Visual source && ProjectPanel.IsVisualAncestorOf(source))
		{
			if (ProjectShortcut(vm, item, e.Key, ctrl))
			{
				e.Handled = true;
				return;
			}
		}
		if (vm.ActiveExtract is { } extract && ExtractShortcut(extract, e.Key, ctrl))
		{
			e.Handled = true;
			return;
		}
		if (vm.ActiveImage is { } image && !ctrl && !alt && PixelShortcut(vm, image, e.Key, shift))
		{
			e.Handled = true;
			return;
		}

		// the active tool gets keys first (Enter finishes a polygon, Esc cancels a drag...)
		if (vm.HasTab && Canvas.ToolKey(e.Key, e.KeyModifiers))
		{
			e.Handled = true;
			return;
		}

		// plugin commands with a gesture
		foreach (var command in vm.CommandItems)
			if (command.Gesture is { } g && KeyGesture.Parse(g).Matches(e))
			{
				command.RunCommand.Execute(null);
				e.Handled = true;
				return;
			}
		// a tool's single-key shortcut (built-in or plugin)
		if (!ctrl && !alt && !shift && vm.HasTab && vm.ToolForKey(e.Key) is { } tool)
		{
			vm.SetToolCommand.Execute(tool.Id);
			e.Handled = true;
			return;
		}
		// 1-9 switch tool modes (Draw, Sprites, Shapes, Structures...)
		if (!ctrl && !alt && !shift && vm.HasTab && e.Key is >= Key.D1 and <= Key.D9 && (int)(e.Key - Key.D1) < vm.ToolGroups.Count)
		{
			vm.SelectToolGroup(vm.ToolGroups[e.Key - Key.D1].Id);
			e.Handled = true;
			return;
		}

		bool handled = true;
		switch (e.Key)
		{
			// getting around: back / forward through the tabs visited, cycling tabs, back to the map
			case Key.Left when alt && !ctrl:
				vm.GoBackCommand.Execute(null);
				break;
			case Key.Right when alt && !ctrl:
				vm.GoForwardCommand.Execute(null);
				break;
			case Key.Tab when ctrl:
				vm.CycleTabCommand.Execute(shift ? "previous" : "next");
				break;
			case Key.M when alt && !ctrl:
				vm.GoToCurrentMapCommand.Execute(null);
				break;
			case Key.Z when ctrl && shift:
			case Key.Y when ctrl:
				vm.RedoCommand.Execute(null);
				break;
			case Key.Z when ctrl:
				vm.UndoCommand.Execute(null);
				break;
			case Key.S when ctrl && shift:
				vm.SaveAllCommand.Execute(null);
				break;
			case Key.S when ctrl && alt:
				vm.ShowSettingsCommand.Execute(null);
				break;
			case Key.S when ctrl:
				vm.SaveCommand.Execute(null);
				break;
			case Key.E when ctrl:
				vm.ExportCommand.Execute(null);
				break;
			case Key.N when ctrl && shift:
				vm.NewProjectCommand.Execute(null);
				break;
			case Key.N when ctrl:
				vm.NewMapCommand.Execute(null);
				break;
			case Key.O when ctrl:
				vm.OpenFolderCommand.Execute(null);
				break;
			case Key.W when ctrl:
				vm.CloseTabCommand.Execute(null);
				break;
			case Key.A when ctrl && shift:
				vm.RunAutomapCommand.Execute(null);
				break;
			case Key.M when ctrl && !shift:
				vm.ToggleMinimapCommand.Execute(null);
				break;
			case Key.H when ctrl && !shift:
				vm.ToggleHighlightLayerCommand.Execute(null);
				break;
			case Key.G when ctrl:
				vm.ToggleGridCommand.Execute(null);
				break;
			case Key.C when ctrl && vm.ActiveImage is { } img:
				img.Copy(cut: false);
				break;
			case Key.X when ctrl && vm.ActiveImage is { } img:
				img.Copy(cut: true);
				break;
			case Key.V when ctrl && vm.ActiveImage is { } img:
				vm.Pixel.Tool = PixelTool.Select;
				img.Paste();
				break;
			case Key.A when ctrl && vm.ActiveImage is { } img:
				img.CommitFloating();
				img.Selection = new Core.Editing.PixelArea(0, 0, img.Width, img.Height);
				vm.Pixel.Tool = PixelTool.Select;
				img.NotifyChanged();
				break;
			case Key.D1 when alt:
				vm.TogglePanelCommand.Execute("project");
				break;
			case Key.D2 when alt:
				vm.TogglePanelCommand.Execute("layers");
				break;
			case Key.D3 when alt:
				vm.TogglePanelCommand.Execute("palette");
				break;
			case Key.D4 when alt:
				vm.TogglePanelCommand.Execute("properties");
				break;
			case Key.C when alt:
				vm.ShowCollision = !vm.ShowCollision;
				break;
			case Key.P when !ctrl && shift:
				vm.ToggleAnimationsCommand.Execute(null);
				break;
			case Key.X when !ctrl:
				vm.Palette.FlipStampCommand.Execute("x");
				break;
			case Key.Y when !ctrl:
				vm.Palette.FlipStampCommand.Execute("y");
				break;
			case Key.Z when !ctrl:
				vm.Palette.TurnStampCommand.Execute(shift ? "ccw" : "cw");
				break;
			case Key.OemOpenBrackets:
				vm.ChangeBrush(-1);
				break;
			case Key.OemCloseBrackets:
				vm.ChangeBrush(1);
				break;
			case Key.Delete:
			case Key.Back:
				vm.DeleteSelectionCommand.Execute(null);
				break;
			case Key.F when !ctrl:
				vm.FlipSelectionCommand.Execute(null);
				break;
			case Key.W when !ctrl:
				vm.ToggleSeamlessCommand.Execute(null);
				break;
			case Key.Home:
				vm.FitCommand.Execute(null);
				break;
			// Esc puts the paint tools down: back to Select, which doesn't paint
			case Key.Escape when vm.HasTab && vm.Tool is { Group: TileSharp.Plugins.ToolGroups.Draw } t && t.Id != TileSharp.Plugins.SelectCellsTool.ToolId:
				vm.SetToolCommand.Execute(TileSharp.Plugins.SelectCellsTool.ToolId);
				break;
			default:
				handled = false;
				break;
		}
		e.Handled = handled;
	}
}
