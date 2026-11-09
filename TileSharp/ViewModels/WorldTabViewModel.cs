using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Export;
using TileSharp.Core.Model;
using TileSharp.Core.Rendering;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>A map in the world view: where it is, how big, and a picture of it.</summary>
public sealed class WorldMapItem(WorldMap entry, string name, int width, int height, int cellSize, Bitmap? picture)
{
	public WorldMap Entry => entry;
	public string Path => entry.Path;
	public string Name => name;
	public int X { get => entry.X; set => entry.X = value; }
	public int Y { get => entry.Y; set => entry.Y = value; }
	public int Width => width;
	public int Height => height;
	public int CellSize => cellSize;
	public Bitmap? Picture => picture;
	public string SizeText => $"{width} × {height} px";
}

/// <summary>A project map not in the world yet, for adding.</summary>
public sealed partial class WorldCandidate(WorldTabViewModel owner, string path) : ViewModelBase
{
	public string Path => path;
	public string Name => System.IO.Path.GetFileNameWithoutExtension(path);

	[RelayCommand]
	Task Add() => owner.AddMapAsync(path);
}

/// <summary>
/// A world: maps laid out together (rooms of a level, regions of an overworld). Drag maps into place; they snap to
/// their cells, so edges line up. Double-click opens a map. Saved to the world's own file; exports a Tiled world.
/// </summary>
public sealed partial class WorldTabViewModel : DocumentViewModel
{
	readonly UndoStack _undo = new();

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }
	public World World { get; }
	readonly string _path;

	public WorldTabViewModel(MainViewModel main, ProjectSession session, string path, World world)
	{
		Main = main;
		Session = session;
		_path = path;
		World = world;
		_undo.Changed += () =>
		{
			OnPropertyChanged(nameof(IsDirty));
			Revision++;
			OnPropertyChanged(nameof(SelectedText));
			OnPropertyChanged(nameof(SelectedX));
			OnPropertyChanged(nameof(SelectedY));
			main.OnTabChanged(this);
		};
	}

	public override string Path => _path;
	public override string Title => World.Name;
	public override bool IsDirty => _undo.IsDirty;
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.World");

	public override async Task SaveAsync()
	{
		await Session.Workspace.WriteAsync(_path, WorldFile.Write(World));
		_undo.MarkSaved();
		OnPropertyChanged(nameof(IsDirty));
		Main.OnTabChanged(this);
	}

	public override void Close()
	{
	}

	public ObservableCollection<WorldMapItem> Maps { get; } = new();
	public ObservableCollection<WorldCandidate> Candidates { get; } = new();
	[ObservableProperty] private WorldMapItem? _selected;
	/// <summary>Bumped when maps move (the canvas redraws).</summary>
	[ObservableProperty] private int _revision;

	public bool HasSelected => Selected != null;
	public string SelectedText => Selected?.SizeText ?? "";
	public bool HasCandidates => Candidates.Count > 0;

	/// <summary>The selected map's place in the world (pixels); typing one moves it there, one undo step.</summary>
	public int SelectedX
	{
		get => Selected?.X ?? 0;
		set => MoveSelected(value, SelectedY);
	}

	public int SelectedY
	{
		get => Selected?.Y ?? 0;
		set => MoveSelected(SelectedX, value);
	}

	void MoveSelected(int x, int y)
	{
		if (Selected is not { } item || (item.X, item.Y) == (x, y))
			return;
		var from = (item.X, item.Y);
		_undo.Execute(new ActionCommand($"Move {item.Name}", () => (item.X, item.Y) = (x, y), () => (item.X, item.Y) = from));
	}

	/// <summary>Draws the maps with their sprites and props (maps too big to draw cell by cell show only the ground).</summary>
	[ObservableProperty] private bool _showProps = true;

	partial void OnShowPropsChanged(bool value) => _ = LoadAsync();

	partial void OnSelectedChanged(WorldMapItem? value)
	{
		OnPropertyChanged(nameof(HasSelected));
		OnPropertyChanged(nameof(SelectedText));
		OnPropertyChanged(nameof(SelectedX));
		OnPropertyChanged(nameof(SelectedY));
	}

	/// <summary>Reads the world's maps (open ones as they are now) and draws their pictures.</summary>
	public async Task LoadAsync()
	{
		var selected = Selected?.Path;
		Maps.Clear();
		foreach (var entry in World.Maps)
			if (await ItemAsync(entry) is { } item)
				Maps.Add(item);
		Selected = Maps.FirstOrDefault(m => m.Path == selected);
		RefreshCandidates();
		Revision++;
	}

	/// <summary>Lists the project's maps not in the world yet (again after maps are added, renamed or deleted).</summary>
	public void RefreshCandidates()
	{
		Candidates.Clear();
		foreach (var path in Session.Maps.Where(p => World.Maps.All(m => m.Path != p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
			Candidates.Add(new WorldCandidate(this, path));
		OnPropertyChanged(nameof(HasCandidates));
	}

	async Task<WorldMapItem?> ItemAsync(WorldMap entry)
	{
		MapDocument doc;
		try
		{
			doc = Main.Documents.OfType<MapTabViewModel>().FirstOrDefault(t => t.Path == entry.Path)?.Map ?? await Session.ReadMapAsync(entry.Path);
		}
		catch (Exception)
		{
			return null; // a map that's gone: left out of the view, kept in the file
		}
		await Session.Assets.EnsureAsync(AssetStore.PathsFor(doc, Session.Project));
		var renderer = new MapRenderer(doc, Session.Project, Session.Assets);
		// small maps are drawn as they are, big ones one pixel per cell
		var image = (long)doc.PixelWidth * doc.PixelHeight <= 2048L * 2048
			? renderer.RenderMap(new Core.Rendering.RenderOptions { IncludeObjects = ShowProps })
			: renderer.RenderOverview();
		return new WorldMapItem(entry, doc.Name, doc.PixelWidth, doc.PixelHeight, doc.TileSize, AssetStore.ToBitmap(image));
	}

	/// <summary>Adds a map to the right of the others, top-aligned.</summary>
	public async Task AddMapAsync(string path)
	{
		int x = Maps.Count == 0 ? 0 : Maps.Max(m => m.X + m.Width), y = Maps.Count == 0 ? 0 : Maps.Min(m => m.Y);
		var entry = new WorldMap { Path = path, X = x, Y = y };
		_undo.Execute(new ActionCommand($"Add {System.IO.Path.GetFileNameWithoutExtension(path)}", () => World.Maps.Add(entry), () => World.Maps.Remove(entry)));
		await LoadAsync();
		Selected = Maps.FirstOrDefault(m => m.Entry == entry);
	}

	/// <summary>Takes the selected map out of the world (the map itself stays).</summary>
	[RelayCommand]
	async Task RemoveSelected()
	{
		if (Selected is not { } item)
			return;
		int index = World.Maps.IndexOf(item.Entry);
		_undo.Execute(new ActionCommand($"Remove {item.Name}", () => World.Maps.Remove(item.Entry), () => World.Maps.Insert(Math.Min(index, World.Maps.Count), item.Entry)));
		await LoadAsync();
	}

	[RelayCommand]
	async Task OpenSelected()
	{
		if (Selected is { } item)
			await Main.OpenMapAsync(item.Path);
	}

	/// <summary>A map was dragged on the canvas (already moved): one undo step.</summary>
	public void Moved(WorldMapItem item, (int x, int y) from, (int x, int y) to) =>
		_undo.Record(new ActionCommand($"Move {item.Name}", () => (item.X, item.Y) = to, () => (item.X, item.Y) = from));

	/// <summary>
	/// Writes a Tiled world next to the maps' Tiled exports (the selected export profile's Tiled step), so Tiled and games
	/// that read Tiled worlds find the maps in place.
	/// </summary>
	[RelayCommand]
	async Task ExportTiled()
	{
		var step = Main.SelectedProfile?.Steps.FirstOrDefault(s => s.Kind == ExportKind.Tiled)
		           ?? Session.Project.ExportProfiles.SelectMany(p => p.Steps).FirstOrDefault(s => s.Kind == ExportKind.Tiled);
		if (step == null)
		{
			Main.Status = "No export profile has a Tiled step: add one in Project Settings › Export profiles.";
			return;
		}
		var docs = new Dictionary<string, MapDocument>();
		foreach (var m in World.Maps)
			try
			{
				docs[m.Path] = Main.Documents.OfType<MapTabViewModel>().FirstOrDefault(t => t.Path == m.Path)?.Map ?? await Session.ReadMapAsync(m.Path);
			}
			catch (Exception)
			{
			}
		var first = docs.Values.FirstOrDefault();
		var mapPath = first != null ? Exporter.ResolvePath(step.Path, first) : "export/map.tmj";
		var dir = mapPath.Contains('/') ? mapPath[..mapPath.LastIndexOf('/')] : "";
		var worldPath = (dir.Length > 0 ? dir + "/" : "") + Project.MakeId(World.Name, []) + ".world";
		var bytes = WorldFile.WriteTiled(World, worldPath, m => docs.TryGetValue(m.Path, out var d)
			? (Exporter.ResolvePath(step.Path, d), d.PixelWidth, d.PixelHeight)
			: null);
		await Session.Workspace.WriteAsync(worldPath, bytes);
		Main.Status = $"Wrote {worldPath}. Export the maps with the Tiled step too (Export All Maps) so it finds them.";
	}
}
