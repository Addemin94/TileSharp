using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>Something shown in the overlay above the editor (a modal dialog).</summary>
public abstract class DialogViewModel(MainViewModel main) : ViewModelBase
{
	protected MainViewModel Main => main;
	public abstract string Title { get; }
	public virtual double DialogWidth => 440;

	public void Close() => main.CloseDialog(this);
}

public sealed partial class NewMapDialogViewModel(MainViewModel main) : DialogViewModel(main)
{
	public override string Title => "New map";

	[ObservableProperty] private string _name = "New map";
	[ObservableProperty] private int _width = 64;
	[ObservableProperty] private int _height = 64;
	[ObservableProperty] private int _tileSize = 16;
	[ObservableProperty] private bool _wrapX;
	[ObservableProperty] private bool _wrapY;
	[ObservableProperty] private TerrainSet? _terrainSet = main.Session?.Project.TerrainSets.FirstOrDefault();
	[ObservableProperty] private bool _addObjectLayer = true;

	public IReadOnlyList<TerrainSet> TerrainSets => Main.Session?.Project.TerrainSets ?? (IReadOnlyList<TerrainSet>)[];
	public string PathPreview => Main.Session?.NewMapPath(Name) ?? "";
	public string SizePreview => $"{Width * TileSize} × {Height * TileSize} px";

	partial void OnNameChanged(string value) => OnPropertyChanged(nameof(PathPreview));
	partial void OnWidthChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnHeightChanged(int value) => OnPropertyChanged(nameof(SizePreview));
	partial void OnTileSizeChanged(int value) => OnPropertyChanged(nameof(SizePreview));

	[RelayCommand]
	async Task Create()
	{
		if (Width <= 0 || Height <= 0 || TileSize <= 0 || Width > 4096 || Height > 4096)
			return;
		Close();
		await Main.CreateMapAsync(this);
	}

	[RelayCommand]
	void Cancel() => Close();
}

/// <summary>Search-as-you-type list of project images (works the same on desktop and in the browser).</summary>
public sealed partial class AssetPickerViewModel : DialogViewModel
{
	readonly string _title;
	readonly Action<string> _picked;
	readonly AssetStore _assets;
	List<string> _all = new();

	public AssetPickerViewModel(MainViewModel main, string title, string? current, Action<string> picked) : base(main)
	{
		_title = title;
		_picked = picked;
		_assets = main.Session!.Assets;
		_current = current;
		_ = LoadAsync();
	}

	readonly string? _current;
	public override string Title => _title;
	public override double DialogWidth => 640;

	public ObservableCollection<string> Items { get; } = new();
	[ObservableProperty] private string _filter = "";
	[ObservableProperty] private string? _selected;
	[ObservableProperty] private bool _loading = true;
	[ObservableProperty] private Bitmap? _preview;
	public string PreviewText => Selected != null && _assets.Image(Selected) is { } img ? $"{img.Width} × {img.Height} px" : "";

	async Task LoadAsync()
	{
		_all = await Main.Session!.Workspace.FindFilesAsync(".png");
		Loading = false;
		ApplyFilter();
		Selected = _current != null && Items.Contains(_current) ? _current : Items.FirstOrDefault();
	}

	partial void OnFilterChanged(string value) => ApplyFilter();

	partial void OnSelectedChanged(string? value) => _ = LoadPreviewAsync(value);

	async Task LoadPreviewAsync(string? path)
	{
		if (path == null)
		{
			Preview = null;
			return;
		}
		await _assets.EnsureAsync([path]);
		if (Selected == path)
		{
			Preview = _assets.Bitmap(path);
			OnPropertyChanged(nameof(PreviewText));
		}
	}

	void ApplyFilter()
	{
		Items.Clear();
		var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		foreach (var p in _all)
			if (words.All(w => p.Contains(w, StringComparison.OrdinalIgnoreCase)))
			{
				Items.Add(p);
				if (Items.Count >= 400)
					break;
			}
		if (Selected == null || !Items.Contains(Selected))
			Selected = Items.FirstOrDefault();
	}

	[RelayCommand]
	void Choose()
	{
		if (Selected == null)
			return;
		Close();
		_picked(Selected);
	}

	/// <summary>Raised when closed without choosing.</summary>
	public event Action? Cancelled;

	[RelayCommand]
	void Cancel()
	{
		Close();
		Cancelled?.Invoke();
	}
}

/// <summary>A question with up to three answers; the task completes with the chosen button index (-1 = cancelled).</summary>
public sealed partial class ConfirmDialogViewModel : DialogViewModel
{
	readonly TaskCompletionSource<int> _result = new();
	readonly string _title;

	public ConfirmDialogViewModel(MainViewModel main, string title, string message, string primary, string? secondary, string cancel = "Cancel") : base(main)
	{
		_title = title;
		Message = message;
		Primary = primary;
		Secondary = secondary;
		CancelText = cancel;
	}

	public override string Title => _title;
	public string Message { get; }
	public string Primary { get; }
	public string? Secondary { get; }
	public bool HasSecondary => Secondary != null;
	public string CancelText { get; }
	public Task<int> Result => _result.Task;

	[RelayCommand]
	void Answer(string index)
	{
		Close();
		_result.TrySetResult(int.Parse(index));
	}
}
