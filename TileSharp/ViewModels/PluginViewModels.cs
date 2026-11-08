using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;
using TileSharp.Core.Plugins;
using TileSharp.Plugins;

namespace TileSharp.ViewModels;

/// <summary>A button in the map tool palette (built-in or plugin tool).</summary>
public sealed partial class ToolItemViewModel(MainViewModel main, MapTool tool, bool startsGroup) : ViewModelBase
{
	public MapTool Tool => tool;
	public Geometry? Icon => Plugins.Icons.Resolve(tool.Icon);
	public string Tip => tool.Shortcut is { } k ? $"{tool.DisplayName} ({k})" : tool.DisplayName;
	public bool StartsGroup => startsGroup;
	public bool IsActive => main.Tool == tool;

	[RelayCommand]
	void Select() => main.SetToolCommand.Execute(tool.Id);

	public void Refresh() => OnPropertyChanged(nameof(IsActive));
}

/// <summary>A mode in the tool palette's mode switcher.</summary>
public sealed partial class ToolGroupViewModel(MainViewModel main, ToolGroup group, int? number) : ViewModelBase
{
	public ToolGroup Group => group;
	public string Id => group.Id;
	public string Title => group.Title;
	public Geometry? Icon => Plugins.Icons.Resolve(group.Icon);
	public string Tip => (number is { } n ? $"{group.Title} ({n})" : group.Title) + (group.Description.Length > 0 ? $"\n{group.Description}" : "");
	public bool IsActive => main.ActiveToolGroup == group.Id;

	/// <summary>Whether the open map has a layer any of the mode's tools works on.</summary>
	public bool IsAvailable => main.ActiveTab is not { } tab
		|| EditorRegistry.ToolsIn(group.Id).Any(t => tab.Layers.Any(l => t.WorksOn(l.Layer)));

	[RelayCommand]
	void Select() => main.SelectToolGroup(group.Id);

	public void Refresh()
	{
		OnPropertyChanged(nameof(IsActive));
		OnPropertyChanged(nameof(IsAvailable));
	}
}

/// <summary>
/// One editable <see cref="Setting"/> (tool options, plugin layer settings, plugin exporter options).
/// <paramref name="commit"/> wraps a change, so callers can route it through undo.
/// </summary>
public sealed partial class SettingViewModel(Setting setting, Action<Action>? commit = null, MainViewModel? main = null) : ViewModelBase
{
	static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

	public Setting Setting => setting;
	public string Label => setting.Label;
	public string? Tooltip => setting.Tooltip;
	public Geometry? Icon => Plugins.Icons.Resolve(setting.Icon);
	public bool HasIcon => setting.Icon != null;
	public bool HasLabel => setting.Label.Length > 0;
	public double Min => setting.Min;
	public double Max => setting.Max;
	public IReadOnlyList<string> Choices => setting.Choices ?? [];

	public bool IsText => setting.Kind is SettingKind.Text or SettingKind.Float || (setting.Kind == SettingKind.Int && Max <= Min);
	public bool IsSlider => setting.Kind == SettingKind.Int && Max > Min;
	public bool IsBool => setting.Kind == SettingKind.Bool && setting.Icon == null;
	public bool IsToggle => setting.Kind == SettingKind.Bool && setting.Icon != null;
	public bool IsColor => setting.Kind == SettingKind.Color;
	public bool IsImage => setting.Kind == SettingKind.Image;
	public bool IsChoice => setting.Kind == SettingKind.Choice;
	public bool IsLabel => setting.Kind == SettingKind.Label;
	public bool IsButton => setting.Kind == SettingKind.Button;

	void Apply(object? value)
	{
		if (commit != null)
			commit(() => setting.Set(value));
		else
			setting.Set(value);
		Refresh();
		if (setting.Refreshes && main != null)
			Avalonia.Threading.Dispatcher.UIThread.Post(main.RefreshToolUi);
	}

	public string Text
	{
		get => Convert.ToString(setting.Get(), Inv) ?? "";
		set
		{
			object? v = setting.Kind switch
			{
				SettingKind.Int => int.TryParse(value, NumberStyles.Integer, Inv, out var i) ? i : null,
				SettingKind.Float => double.TryParse(value, NumberStyles.Float, Inv, out var f) ? f : null,
				SettingKind.Color => TryColor(value),
				_ => value,
			};
			if (v != null && !Equals(v, setting.Get()))
				Apply(v);
			else
				Refresh();
		}
	}

	public double Number
	{
		get => Convert.ToDouble(setting.Get() ?? 0, Inv);
		set
		{
			int v = (int)Math.Round(value);
			if (!Equals(v, setting.Get()))
				Apply(v);
		}
	}

	public bool Bool
	{
		get => setting.Get() is true;
		set
		{
			if (value != Bool)
				Apply(value);
		}
	}

	public string? Choice
	{
		get => setting.Get() as string;
		set
		{
			if (value != null && value != Choice)
				Apply(value);
		}
	}

	public IBrush Swatch => TryColor(Text) is { } hex && Rgba.Parse(hex) is var c ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)) : Brushes.Transparent;

	static string? TryColor(string? text)
	{
		try
		{
			return text == null ? null : Rgba.Parse(text.Trim()).ToHex();
		}
		catch (Exception)
		{
			return null;
		}
	}

	[RelayCommand]
	void Click() => setting.Set(null);

	[RelayCommand]
	void BrowseImage() => main?.PickAsset(setting.Label, Text, path => Text = path);

	public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>A plugin command in the Tools menu.</summary>
public sealed partial class CommandItemViewModel(MainViewModel main, PluginCommand command) : ViewModelBase
{
	public string Title => command.Title;
	public string? Gesture => command.Gesture;
	public PluginCommand Command => command;

	[RelayCommand]
	async Task Run()
	{
		var ctx = new EditorContext(main);
		if (command.CanRun?.Invoke(ctx) == false)
		{
			main.Status = $"{command.Title} isn't available right now.";
			return;
		}
		try
		{
			await command.Run(ctx);
		}
		catch (Exception ex)
		{
			main.Status = $"{command.Title} failed: {ex.Message}";
		}
	}
}

/// <summary>A plugin tool window on the right-hand stripe.</summary>
public sealed partial class ToolWindowViewModel(MainViewModel main, ToolWindow window) : ViewModelBase
{
	Control? _content;

	public ToolWindow Window => window;
	public string Title => window.Title;
	public Geometry? Icon => Plugins.Icons.Resolve(window.Icon);

	public bool IsOpen
	{
		get => main.ActiveToolWindow == this;
		set
		{
			if (value)
				main.ActiveToolWindow = this;
			else if (main.ActiveToolWindow == this)
				main.ActiveToolWindow = null;
		}
	}

	/// <summary>Created on first use; a plugin error shows as text instead of breaking the window.</summary>
	public Control Content
	{
		get
		{
			if (_content != null)
				return _content;
			try
			{
				_content = window.CreateContent(new EditorContext(main));
			}
			catch (Exception ex)
			{
				_content = new TextBlock { Text = $"{window.Title} failed to open: {ex.Message}", TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(12) };
			}
			return _content;
		}
	}

	public void Refresh() => OnPropertyChanged(nameof(IsOpen));
}
