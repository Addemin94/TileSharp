using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

public enum ProjectItemKind { Map, TerrainSet, Surface, Tileset, Sprite, World }

/// <summary>
/// A row in the Project window. Holds the shell so its context menu (which lives in a popup,
/// outside the window's visual tree) can reach the commands through its own DataContext.
/// </summary>
public abstract partial class ProjectItem(MainViewModel main) : ViewModelBase
{
	public MainViewModel Main => main;
	public abstract ProjectItemKind Kind { get; }
	/// <summary>Project-relative path of the file.</summary>
	public abstract string Path { get; }
	public abstract string Name { get; }

	/// <summary>The keyboard target in the Project window (Del, F2, Ctrl+C...).</summary>
	[ObservableProperty] private bool _isSelected;

	public bool CanCut => Kind == ProjectItemKind.Sprite;
	public bool IsImage => Kind is ProjectItemKind.Tileset or ProjectItemKind.Sprite;
	public bool CanReveal => !OperatingSystem.IsBrowser();
	public string OpenText => IsImage ? "Open in Pixel Editor" : "Open";
}

public sealed class MapEntry(MainViewModel main, string path) : ProjectItem(main)
{
	public override ProjectItemKind Kind => ProjectItemKind.Map;
	public override string Path => path;
	public override string Name => System.IO.Path.GetFileNameWithoutExtension(path);
	public string Folder => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
}

public sealed class TerrainSetEntry(MainViewModel main, TerrainSet set) : ProjectItem(main)
{
	public TerrainSet Set => set;
	public override ProjectItemKind Kind => ProjectItemKind.TerrainSet;
	public override string Path => set.Path ?? $"{TerrainSetFile.Folder}/{set.Id}{TerrainSetFile.Extension}";
	public override string Name => set.Name;
	public string Tip => set.Path ?? "not saved yet";
}

public sealed class WorldEntry(MainViewModel main, string path, string name) : ProjectItem(main)
{
	public override ProjectItemKind Kind => ProjectItemKind.World;
	public override string Path => path;
	public override string Name => name;
	public string Tip => path;
}

public sealed class SurfaceEntry(MainViewModel main, Surface surface) : ProjectItem(main)
{
	public Surface Surface => surface;
	public override ProjectItemKind Kind => ProjectItemKind.Surface;
	public override string Path => surface.Path ?? $"{SurfaceFile.Folder}/{surface.Id}{SurfaceFile.Extension}";
	public override string Name => surface.Name;
	public string Tip => surface.Path ?? "not saved yet";
	public Avalonia.Media.IBrush Swatch => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(surface.Color.R, surface.Color.G, surface.Color.B));
}

public sealed class TilesetEntry(MainViewModel main, Tileset tileset) : ProjectItem(main)
{
	public Tileset Tileset => tileset;
	public override ProjectItemKind Kind => ProjectItemKind.Tileset;
	public override string Path => tileset.Image;
	public override string Name => tileset.Name;
}

public sealed class SpriteEntry(MainViewModel main, string path, ProjectSession session, LibraryEntry library) : ProjectItem(main)
{
	public LibraryEntry Library => library;
	public override ProjectItemKind Kind => ProjectItemKind.Sprite;
	public override string Path => path;
	public override string Name => System.IO.Path.GetFileNameWithoutExtension(path);
	public Avalonia.Media.IImage? Bitmap => session.SpriteThumbnail(path);
	public bool IsAnimated => session.Project.SpriteSheet(path) is { FrameCount: > 1 };
	public void Refresh() => OnPropertyChanged(nameof(Bitmap));
}

/// <summary>A sprite library in the Project window, with its sprites.</summary>
public sealed partial class LibraryEntry(MainViewModel main, SpriteLibrary library) : ViewModelBase
{
	/// <summary>Remembered across tree rebuilds (renames, pastes...).</summary>
	[ObservableProperty] private bool _isExpanded;

	public MainViewModel Main => main;
	public SpriteLibrary Library => library;
	public string Name => $"Images · {library.Name}";
	public ObservableCollection<SpriteEntry> Sprites { get; } = new();
}
