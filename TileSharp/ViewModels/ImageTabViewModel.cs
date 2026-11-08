using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>
/// An image open in the pixel editor: a sprite, a tileset or a terrain texture. Every finished
/// stroke is shown live in open maps and palettes; closing without saving goes back to the file.
/// </summary>
public sealed partial class ImageTabViewModel : DocumentViewModel
{
	string _path;
	readonly UndoStack _undo = new();

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }
	public ImageDocument Doc { get; }
	/// <summary>The project tileset this image belongs to, if any (its tile grid is shown and edited here).</summary>
	public Tileset? Tileset { get; }

	public WriteableBitmap Bitmap { get; private set; }
	/// <summary>Bumped whenever the pixels change, so previews re-render.</summary>
	[ObservableProperty] private int _revision;
	[ObservableProperty] private bool _seamless;
	[ObservableProperty] private bool _showPixelGrid = true;
	[ObservableProperty] private int _focusColumn;
	[ObservableProperty] private int _focusRow;

	// selection (pixel editor Select tool): a rectangle, optionally with lifted pixels floating above the image
	public PixelArea? Selection { get; set; }
	public Image32? Floating { get; set; }
	public int FloatingX { get; set; }
	public int FloatingY { get; set; }

	/// <summary>Camera, kept per tab.</summary>
	public Point Center { get; set; }
	public double Zoom { get; set; } = 8;
	public bool CameraInitialised { get; set; }

	/// <summary>Redraw the canvas.</summary>
	public event Action? Changed;
	/// <summary>The focused tile or frame moved (the canvas follows it in frame view).</summary>
	public event Action<PixelArea, PixelArea>? FocusAreaMoved;
	PixelArea? _lastFocusArea;

	public ImageTabViewModel(MainViewModel main, ProjectSession session, string path, Image32 image)
	{
		Main = main;
		Session = session;
		_path = path;
		Doc = new ImageDocument(image);
		Tileset = session.Project.Tilesets.FirstOrDefault(t => t.Image == path);
		if (Tileset != null)
		{
			Doc.TileWidth = Tileset.TileWidth;
			Doc.TileHeight = Tileset.TileHeight;
			Doc.Margin = Tileset.Margin;
			Doc.Spacing = Tileset.Spacing;
		}
		Seamless = IsTexture || IsRepeatedLayer; // terrain textures and repeated surface layers must tile, so show them that way
		Bitmap = CreateBitmap();
		InitAnimation();
		_lastFocusArea = FocusArea;
		_undo.Applied += _ =>
		{
			RebuildFrames();
			// undo/redo may swap the whole image (resizes) or change any pixel
			RefreshBitmap();
			Publish();
		};
		_undo.Changed += () =>
		{
			OnPropertyChanged(nameof(IsDirty));
			OnPropertyChanged(nameof(Title));
			Main.OnTabChanged(this);
		};
	}

	public override string Path => _path;

	/// <summary>The file was renamed or moved in the Project window.</summary>
	public void Rename(string path)
	{
		_path = path;
		foreach (var n in new[] { nameof(Path), nameof(FileName), nameof(Title), nameof(Breadcrumb) })
			OnPropertyChanged(n);
		Main.OnTabChanged(this);
	}
	public override string Title => System.IO.Path.GetFileNameWithoutExtension(_path);
	public override bool IsDirty => _undo.IsDirty;
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource(Tileset != null ? "I.Tiles" : "I.Image");

	public bool IsTileset => Tileset != null;
	public bool IsTexture => Session.Project.TerrainSets.Any(s => s.Terrains.Any(t => t.Texture == _path));
	/// <summary>A surface layer's image (repeated ones tile, like textures).</summary>
	public bool IsSurfaceLayer => Session.Project.Surfaces.Any(s => s.Layers.Any(l => l.Image == _path));
	bool IsRepeatedLayer => Session.Project.Surfaces.Any(s => s.Layers.Any(l => l.Image == _path && l.Layout == SurfaceLayout.Repeat));
	public string Kind => Tileset != null ? "Tileset" : IsTexture ? "Terrain texture" : IsSurfaceLayer ? "Surface layer" : "Sprite";
	public int Width => Doc.Image.Width;
	public int Height => Doc.Image.Height;
	public string SizeText => $"{Width} × {Height} px";
	public string TileText => Doc.HasTiles ? $"{Doc.Columns} × {Doc.Rows} tiles of {Doc.TileWidth} × {Doc.TileHeight}" : "";
	public int FocusTileId => FocusRow * Doc.Columns + FocusColumn;
	public string FocusText => IsSheet ? $"Frame {FocusTileId + 1}" : Doc.HasTiles ? $"Tile {FocusTileId} (column {FocusColumn}, row {FocusRow})" : "Whole image";
	public string StatusText => Doc.HasTiles ? $"{SizeText} · tile {FocusTileId}" : SizeText;
	public override string Breadcrumb => Doc.HasTiles ? $"{_path}  ›  tile {FocusTileId}" : _path;

	/// <summary>Where tools wrap and where tile operations apply: the focused tile, or the whole image.</summary>
	public PixelArea FocusArea => Doc.TileRect(FocusColumn, FocusRow);

	/// <summary>The area operations (flip, rotate, clear) work on: the selection, else the focused tile, else the image.</summary>
	public PixelArea OperationArea => Selection is { IsEmpty: false } s ? s : FocusArea;
	public string OperationTarget => Selection is { IsEmpty: false } ? "selection" : Doc.HasTiles ? "tile" : "image";

	partial void OnFocusColumnChanged(int value) => FocusMoved();
	partial void OnFocusRowChanged(int value) => FocusMoved();
	partial void OnSeamlessChanged(bool value) => Changed?.Invoke();
	partial void OnShowPixelGridChanged(bool value) => Changed?.Invoke();

	void FocusMoved()
	{
		var area = FocusArea;
		if (_lastFocusArea is { } old && old != area)
			FocusAreaMoved?.Invoke(old, area);
		_lastFocusArea = area;
		foreach (var n in new[] { nameof(FocusTileId), nameof(FocusText), nameof(StatusText), nameof(Breadcrumb), nameof(PreviewArea) })
			OnPropertyChanged(n);
		FocusMovedForAnimation();
		Main.OnTabChanged(this);
		Changed?.Invoke();
	}

	/// <summary>The focused tile (or the whole image) as a rectangle, for the tiled preview.</summary>
	public Rect PreviewArea => new(FocusArea.X, FocusArea.Y, FocusArea.Width, FocusArea.Height);

	// ---------------- pixels ----------------

	WriteableBitmap CreateBitmap()
	{
		var img = Doc.Image;
		return AssetStore.ToBitmap(img.Width, img.Height, AssetStore.ToPremultipliedBgra(img));
	}

	/// <summary>Copies changed pixels into the on-screen bitmap (the whole image when no area is given).</summary>
	public void RefreshBitmap(PixelArea? area = null)
	{
		var img = Doc.Image;
		if (Bitmap.PixelSize.Width != img.Width || Bitmap.PixelSize.Height != img.Height)
		{
			Bitmap = CreateBitmap();
			OnPropertyChanged(nameof(Bitmap));
			foreach (var n in new[] { nameof(Width), nameof(Height), nameof(SizeText), nameof(TileText), nameof(StatusText) })
				OnPropertyChanged(n);
		}
		else
		{
			var a = (area ?? new PixelArea(0, 0, img.Width, img.Height)).Intersect(new PixelArea(0, 0, img.Width, img.Height));
			if (!a.IsEmpty)
				using (var fb = Bitmap.Lock())
				{
					var row = new byte[a.Width * 4];
					for (int y = a.Y; y < a.Bottom; y++)
					{
						for (int x = 0; x < a.Width; x++)
						{
							int s = (y * img.Width + a.X + x) * 4, d = x * 4;
							int al = img.Pixels[s + 3];
							row[d] = (byte)(img.Pixels[s + 2] * al / 255);
							row[d + 1] = (byte)(img.Pixels[s + 1] * al / 255);
							row[d + 2] = (byte)(img.Pixels[s] * al / 255);
							row[d + 3] = (byte)al;
						}
						System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes + a.X * 4, row.Length);
					}
				}
		}
		Revision++;
		Changed?.Invoke();
	}

	/// <summary>Records a finished stroke and shows the result in maps and palettes.</summary>
	public void Commit(IEditCommand command)
	{
		_undo.Record(command);
		Publish();
		Main.Pixel.RefreshImageColors();
	}

	/// <summary>Runs an operation (flip, resize...) through undo.</summary>
	public void Execute(IEditCommand command)
	{
		_undo.Execute(command);
		Main.Pixel.RefreshImageColors();
	}

	void Publish() => Session.Assets.SetLive(_path, Doc.Image);

	public override async Task SaveAsync()
	{
		await Session.Workspace.WriteAsync(_path, Png.Encode(Doc.Image));
		_undo.MarkSaved();
		Publish();
	}

	public override void Close()
	{
		// unsaved changes were shown live: put the file's version back
		if (IsDirty)
			Session.Assets.Reload(_path);
	}

	// ---------------- operations ----------------

	[RelayCommand]
	void FlipHorizontal() => Operate("Flip horizontally", (s, a) => PixelEditing.Flip(s, a, horizontal: true));

	[RelayCommand]
	void FlipVertical() => Operate("Flip vertically", (s, a) => PixelEditing.Flip(s, a, horizontal: false));

	[RelayCommand]
	void Rotate()
	{
		if (OperationArea.Width != OperationArea.Height)
		{
			Main.Status = "Only square areas can be rotated.";
			return;
		}
		Operate("Rotate", PixelEditing.RotateClockwise);
	}

	[RelayCommand]
	void Clear() => Operate("Clear", (s, a) =>
	{
		foreach (var (x, y) in PixelEditing.Rect(a, filled: true))
			s.Set(x, y, Rgba.Transparent);
	});

	void Operate(string name, Action<PixelStroke, PixelArea> op)
	{
		CommitFloating();
		var stroke = new PixelStroke(Doc.Image, $"{name} {OperationTarget}");
		op(stroke, OperationArea);
		if (stroke.Count == 0)
			return;
		RefreshBitmap(stroke.Bounds);
		Commit(stroke);
	}

	/// <summary>Changes the canvas size; content stays anchored top-left.</summary>
	public void Resize(int width, int height, string name = "Resize canvas")
	{
		if (width < 1 || height < 1 || width > 8192 || height > 8192 || (width == Width && height == Height))
			return;
		CommitFloating();
		Selection = null;
		Execute(new ReplaceImageCommand(Doc, PixelEditing.Resized(Doc.Image, width, height), name));
	}

	public int CanvasWidth
	{
		get => Width;
		set => Resize(value, Height);
	}

	public int CanvasHeight
	{
		get => Height;
		set => Resize(Width, value);
	}

	[RelayCommand]
	void AddColumn() => Resize(Width + Doc.TileWidth + (Doc.Columns > 0 ? Doc.Spacing : 0), Height, "Add tile column");

	[RelayCommand]
	void AddRow() => Resize(Width, Height + Doc.TileHeight + (Doc.Rows > 0 ? Doc.Spacing : 0), "Add tile row");

	// ---------------- selection ----------------

	/// <summary>Lifts the selected pixels so they can be moved (the hole becomes transparent).</summary>
	public PixelStroke? LiftSelection()
	{
		if (Selection is not { IsEmpty: false } sel || Floating != null)
			return null;
		Floating = PixelEditing.Copy(Doc.Image, sel);
		FloatingX = sel.X;
		FloatingY = sel.Y;
		var stroke = new PixelStroke(Doc.Image, "Move selection");
		foreach (var (x, y) in PixelEditing.Rect(sel, filled: true))
			stroke.Set(x, y, Rgba.Transparent);
		RefreshBitmap(sel);
		return stroke;
	}

	PixelStroke? _floatingStroke;

	/// <summary>Starts moving the selection (one undo step from lift to drop).</summary>
	public void BeginMove() => _floatingStroke ??= LiftSelection();

	/// <summary>Drops floating pixels into the image.</summary>
	public void CommitFloating()
	{
		if (Floating is not { } f)
			return;
		var stroke = _floatingStroke ?? new PixelStroke(Doc.Image, "Paste");
		PixelEditing.Paste(stroke, f, FloatingX, FloatingY, skipTransparent: true);
		Selection = new PixelArea(FloatingX, FloatingY, f.Width, f.Height).Intersect(new PixelArea(0, 0, Width, Height));
		Floating = null;
		_floatingStroke = null;
		if (stroke.Count > 0)
		{
			RefreshBitmap();
			Commit(stroke);
		}
		Changed?.Invoke();
	}

	static Image32? _clipboard;

	public void Copy(bool cut)
	{
		CommitFloating();
		var area = OperationArea;
		_clipboard = PixelEditing.Copy(Doc.Image, area);
		Main.Status = $"Copied {area.Width} × {area.Height} px";
		if (cut)
			Clear();
	}

	/// <summary>Pastes at the selection, else the focused tile, as a floating selection you can move.</summary>
	public void Paste()
	{
		if (_clipboard is not { } clip)
			return;
		CommitFloating();
		var at = OperationArea;
		Floating = PixelEditing.Copy(clip, new PixelArea(0, 0, clip.Width, clip.Height));
		FloatingX = at.X;
		FloatingY = at.Y;
		Selection = new PixelArea(at.X, at.Y, clip.Width, clip.Height);
		_floatingStroke = new PixelStroke(Doc.Image, "Paste");
		Changed?.Invoke();
	}

	public void Deselect()
	{
		CommitFloating();
		Selection = null;
		Changed?.Invoke();
	}

	public void NotifyChanged() => Changed?.Invoke();
}
