using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>A layer of the surface being edited: its image and where and how it's drawn.</summary>
public sealed partial class SurfaceLayerViewModel(SurfaceTabViewModel owner, SurfaceLayer layer) : ViewModelBase
{
	public SurfaceLayer Layer => layer;
	public SurfaceTabViewModel Owner => owner;
	[ObservableProperty] private bool _isSelected;

	void Changed(string what)
	{
		owner.LayerChanged(this, what);
		OnPropertyChanged(string.Empty);
	}

	public string Name
	{
		get => layer.Name;
		set
		{
			if (value.Trim().Length == 0)
				return;
			layer.Name = value.Trim();
			Changed("Rename layer");
		}
	}

	public string Image
	{
		get => layer.Image ?? "";
		set
		{
			layer.Image = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
			Changed("Layer image");
			owner.LoadImages();
		}
	}

	public bool HasImage => layer.Image != null;
	public IImage? Thumbnail => layer.Image is { } p ? owner.Session.SpriteThumbnail(p) : null;
	public bool IsAnimated => layer.Image is { } p && owner.Session.Project.SpriteSheet(p) is { FrameCount: > 1 };
	public string FramesText => layer.Image is not { } p ? "No image yet: Draw makes one."
		: owner.Session.Project.SpriteSheet(p) is { FrameCount: > 1 } s ? $"{s.FrameCount} frames, {s.Durations.Sum()} ms a loop"
		: "Still. Make it animated in the pixel editor (Animation › Make animated) to give it frames.";

	public bool IsRepeat => layer.Layout == SurfaceLayout.Repeat;
	public bool IsScatter => layer.Layout == SurfaceLayout.Scatter;

	[RelayCommand]
	void SetLayout(string layout)
	{
		if (Enum.TryParse<SurfaceLayout>(layout, out var l) && l != layer.Layout)
		{
			layer.Layout = l;
			Changed("Layout");
		}
	}

	/// <summary>Distance from the terrain's edge where the layer starts (px; 0 at the edge, negative outside).</summary>
	public int From
	{
		get => layer.From;
		set
		{
			layer.From = Math.Clamp(value, -SurfaceLayer.Far, SurfaceLayer.Far);
			Changed("Where");
		}
	}

	public int To
	{
		get => layer.To;
		set
		{
			layer.To = Math.Clamp(value, -SurfaceLayer.Far, SurfaceLayer.Far);
			Changed("Where");
		}
	}

	public float SpeedX
	{
		get => layer.SpeedX;
		set
		{
			layer.SpeedX = Math.Clamp(value, -200, 200);
			Changed("Speed");
		}
	}

	public float SpeedY
	{
		get => layer.SpeedY;
		set
		{
			layer.SpeedY = Math.Clamp(value, -200, 200);
			Changed("Speed");
		}
	}

	/// <summary>Scatter: how many spots hold a copy, in percent.</summary>
	public int Density
	{
		get => (int)MathF.Round(layer.Density * 100);
		set
		{
			layer.Density = Math.Clamp(value, 0, 100) / 100f;
			Changed("Density");
		}
	}

	public int Opacity
	{
		get => (int)MathF.Round(layer.Opacity * 100);
		set
		{
			layer.Opacity = Math.Clamp(value, 0, 100) / 100f;
			Changed("Opacity");
		}
	}

	public bool Visible
	{
		get => layer.Visible;
		set
		{
			layer.Visible = value;
			Changed("Show layer");
		}
	}

	/// <summary>"Repeated · from the edge in · drifting → 8 px/s" for the layer list.</summary>
	public string Summary
	{
		get
		{
			string Where()
			{
				string D(int d) => d >= SurfaceLayer.Far ? "all the way in" : d <= -SurfaceLayer.Far ? "all the way out"
					: d == 0 ? "the edge" : d > 0 ? $"{d} px in" : $"{-d} px out";
				return layer.From <= 0 && layer.From >= 0 && layer.To >= SurfaceLayer.Far ? "everywhere inside" : $"{D(layer.From)} → {D(layer.To)}";
			}
			var parts = new List<string> { IsScatter ? $"scattered {Density}%" : "repeated", Where() };
			if (IsRepeat && (layer.SpeedX != 0 || layer.SpeedY != 0))
				parts.Add($"drifting {layer.SpeedX:0.#}, {layer.SpeedY:0.#} px/s");
			if (layer.Opacity < 1)
				parts.Add($"{Opacity}%");
			return string.Join(" · ", parts);
		}
	}

	[RelayCommand]
	void Select() => owner.SelectedLayer = this;

	[RelayCommand]
	void ToggleVisible() => Visible = !Visible;

	[RelayCommand]
	void Remove() => owner.RemoveLayer(this);

	[RelayCommand]
	void Move(string direction) => owner.MoveLayer(this, direction == "up" ? 1 : -1);

	/// <summary>Opens the image in the pixel editor (making a blank one first when there's none).</summary>
	[RelayCommand]
	async Task Draw() => await owner.DrawAsync(this);

	[RelayCommand]
	void BrowseImage() => owner.Main.PickAsset("Choose the layer's image", layer.Image, path => Image = path);

	internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>What the surface preview shows it over: nothing, or one of the project's terrains.</summary>
public sealed record BackdropChoice(TerrainDef? Terrain, string Name);

/// <summary>
/// The surface editor: a look you build yourself from layers you draw (water, lava, swaying grass...). Each layer is
/// an image (animated ones play), shown at some distance from the terrain's edge, repeated or scattered, still or
/// drifting. A live preview shows it in a small map. Terrains in terrain sets use it; it's saved to its own file.
/// </summary>
public sealed partial class SurfaceTabViewModel : DocumentViewModel
{
	readonly UndoStack _undo = new();
	byte[] _current, _saved;
	bool _dirtyAtSave, _restoring;

	public MainViewModel Main { get; }
	public ProjectSession Session { get; }
	public Surface Surface { get; }

	public SurfaceTabViewModel(MainViewModel main, ProjectSession session, Surface surface)
	{
		Main = main;
		Session = session;
		Surface = surface;
		_current = _saved = SurfaceFile.Write(surface);
		_dirtyAtSave = session.IsSurfaceDirty(surface) || surface.Path == null;
		_undo.Changed += () =>
		{
			if (!_undo.IsDirty && !_dirtyAtSave)
				Session.ForgetSurfaceChange(Surface);
			OnPropertyChanged(nameof(IsDirty));
			Main.OnTabChanged(this);
		};
		session.SurfaceSaved += OnSaved;
		session.ProjectChanged += OnProjectChanged;
		session.Assets.Loaded += OnAssetsLoaded;
		RebuildLayers();
		SelectedLayer = Layers.FirstOrDefault();
		RebuildBackdrops();
		LoadImages();
	}

	public override string Path => Surface.Path ?? $"{SurfaceFile.Folder}/{Surface.Id}{SurfaceFile.Extension}";
	public override string Title => Surface.Name;
	public override bool IsDirty => Session.IsSurfaceDirty(Surface);
	public override UndoStack Undo => _undo;
	public override Geometry? Icon => LayerItemViewModel.Resource("I.Surface");
	public override string Breadcrumb => SelectedLayer is { } l ? $"{Path} › {l.Name}" : Path;

	public override async Task SaveAsync() => await Session.SaveSurfaceAsync(Surface);

	void OnSaved(Surface s)
	{
		if (s != Surface)
			return;
		_saved = _current = SurfaceFile.Write(Surface);
		_dirtyAtSave = false;
		_undo.MarkSaved();
		OnPropertyChanged(nameof(File));
	}

	public override void Close()
	{
		Session.SurfaceSaved -= OnSaved;
		Session.ProjectChanged -= OnProjectChanged;
		Session.Assets.Loaded -= OnAssetsLoaded;
		if (_undo.IsDirty && Session.Project.Surfaces.Contains(Surface))
		{
			Surface.CopyFrom(SurfaceFile.Read(_saved));
			if (_dirtyAtSave)
				Session.MarkSurfaceChanged(Surface);
			else
				Session.ForgetSurfaceChange(Surface);
		}
	}

	// ------------------------------------------------------------------ undo: snapshots of the surface

	sealed class Edit(SurfaceTabViewModel tab, string name, byte[] before, byte[] after) : IEditCommand
	{
		public string Name => name;
		public byte[] After { get; set; } = after;
		public DateTime At { get; set; } = DateTime.UtcNow;
		public void Do() => tab.Restore(After);
		public void Undo() => tab.Restore(before);
	}

	void Record(string name)
	{
		if (_restoring)
			return;
		UpdateColor();
		var now = SurfaceFile.Write(Surface);
		if (!now.AsSpan().SequenceEqual(_current))
		{
			var before = _current;
			_current = now;
			if (_undo.Last is Edit last && last.Name == name && _undo.IsDirty && DateTime.UtcNow - last.At < TimeSpan.FromSeconds(1.5))
			{
				last.After = now;
				last.At = DateTime.UtcNow;
			}
			else
				_undo.Record(new Edit(this, name, before, now));
		}
		Session.MarkSurfaceChanged(Surface);
		Changed();
	}

	void Restore(byte[] state)
	{
		_restoring = true;
		try
		{
			int selected = SelectedLayer != null ? Layers.IndexOf(SelectedLayer) : -1;
			Surface.CopyFrom(SurfaceFile.Read(state));
			_current = state;
			RebuildLayers();
			SelectedLayer = Layers.ElementAtOrDefault(selected) ?? Layers.FirstOrDefault();
			Session.MarkSurfaceChanged(Surface);
			OnPropertyChanged(nameof(Name));
			OnPropertyChanged(nameof(Title));
			Changed();
		}
		finally
		{
			_restoring = false;
		}
	}

	void Changed()
	{
		PreviewRevision++;
		OnPropertyChanged(nameof(UsedBy));
		OnPropertyChanged(nameof(UsedByText));
		OnPropertyChanged(nameof(HasLayers));
		Main.OnTabChanged(this);
	}

	void OnProjectChanged()
	{
		if (_restoring)
			return;
		foreach (var l in Layers)
			l.Refresh();
		RebuildBackdrops();
		Changed();
	}

	void OnAssetsLoaded()
	{
		foreach (var l in Layers)
			l.Refresh();
		PreviewRevision++;
	}

	internal void LoadImages() =>
		_ = Session.Assets.EnsureAsync(Surface.Images).ContinueWith(_ => OnAssetsLoaded(), TaskScheduler.FromCurrentSynchronizationContext());

	/// <summary>The swatch (palettes, overviews): the average colour of the bottom repeated layer.</summary>
	void UpdateColor()
	{
		var bottom = Surface.Layers.FirstOrDefault(l => l is { Visible: true, Layout: SurfaceLayout.Repeat, Image: not null });
		if (bottom?.Image is { } path && Session.Assets.Image(path) is { } img)
		{
			var sheet = Session.Project.SpriteSheet(path);
			Surface.Color = (sheet != null ? PixelEditing.Copy(img, Area(sheet.FrameRect(0, img.Width))) : img).AverageColor();
		}
	}

	static PixelArea Area((int x, int y, int w, int h) r) => new(r.x, r.y, r.w, r.h);

	// ------------------------------------------------------------------ name, file, uses

	public string Name
	{
		get => Surface.Name;
		set
		{
			if (value.Trim().Length == 0 || value.Trim() == Surface.Name)
				return;
			_ = RenameAsync(value.Trim());
		}
	}

	async Task RenameAsync(string name)
	{
		Surface.Name = name;
		Record("Rename surface");
		await Session.RenameSurfaceAsync(Surface, name); // moves its file along
		OnPropertyChanged(nameof(Title));
		OnPropertyChanged(nameof(File));
		await Main.RefreshSurfaceListAsync();
	}

	public string File => Surface.Path ?? $"{Path} (not saved yet)";

	public IReadOnlyList<string> UsedBy => Session.Project.UsesOf(Surface).Select(u => $"{u.set.Name} › {u.terrain.Name}").ToList();
	public string UsedByText => UsedBy.Count switch
	{
		0 => "No terrain uses it yet. Pick it as a terrain's surface in the terrain set editor.",
		1 => "Used by 1 terrain.",
		var n => $"Used by {n} terrains.",
	};

	// ------------------------------------------------------------------ layers

	/// <summary>Top layer first, like a layers panel (the surface draws them bottom to top).</summary>
	public ObservableCollection<SurfaceLayerViewModel> Layers { get; } = new();
	[ObservableProperty] private SurfaceLayerViewModel? _selectedLayer;
	public bool HasLayers => Surface.Layers.Count > 0;
	public bool HasSelectedLayer => SelectedLayer != null;

	/// <summary>Size of blank images made for layers (px).</summary>
	[ObservableProperty] private int _newImageSize = 16;

	void RebuildLayers()
	{
		Layers.Clear();
		for (int i = Surface.Layers.Count - 1; i >= 0; i--)
			Layers.Add(new SurfaceLayerViewModel(this, Surface.Layers[i]));
		OnPropertyChanged(nameof(HasLayers));
	}

	partial void OnSelectedLayerChanged(SurfaceLayerViewModel? value)
	{
		foreach (var l in Layers)
			l.IsSelected = l == value;
		OnPropertyChanged(nameof(HasSelectedLayer));
		OnPropertyChanged(nameof(Breadcrumb));
		Main.OnTabChanged(this);
	}

	internal void LayerChanged(SurfaceLayerViewModel layer, string what) => Record(what);

	/// <summary>Kinds of layer to add; they only differ in where they start out (all of it can be changed).</summary>
	public static IReadOnlyList<string> LayerKinds { get; } = ["Body", "Edge", "Beach", "Moving", "Scattered"];

	[RelayCommand]
	void AddLayer(string kind)
	{
		var layer = kind switch
		{
			"Edge" => new SurfaceLayer { Name = "Edge", From = 0, To = 2 },
			"Beach" => new SurfaceLayer { Name = "Beach", From = -3, To = -1 },
			"Moving" => new SurfaceLayer { Name = "Moving", From = 3, To = SurfaceLayer.Far, SpeedX = 6 },
			"Scattered" => new SurfaceLayer { Name = "Scattered", Layout = SurfaceLayout.Scatter, From = 3, To = SurfaceLayer.Far, Density = 0.12f },
			_ => new SurfaceLayer { Name = "Body", From = 0, To = SurfaceLayer.Far },
		};
		layer.Name = UniqueLayerName(layer.Name);
		// above the selected layer, else on top
		int at = SelectedLayer != null ? Surface.Layers.IndexOf(SelectedLayer.Layer) + 1 : Surface.Layers.Count;
		Surface.Layers.Insert(at, layer);
		RebuildLayers();
		SelectedLayer = Layers.First(l => l.Layer == layer);
		Record($"Add {kind.ToLowerInvariant()} layer");
	}

	string UniqueLayerName(string name)
	{
		var result = name;
		for (int i = 2; Surface.Layers.Any(l => l.Name == result); i++)
			result = $"{name} {i}";
		return result;
	}

	internal void RemoveLayer(SurfaceLayerViewModel layer)
	{
		int i = Layers.IndexOf(layer);
		Surface.Layers.Remove(layer.Layer);
		RebuildLayers();
		SelectedLayer = Layers.ElementAtOrDefault(Math.Min(i, Layers.Count - 1));
		Record("Remove layer");
	}

	/// <summary>Up (+1) draws it later, over more layers.</summary>
	internal void MoveLayer(SurfaceLayerViewModel layer, int by)
	{
		int i = Surface.Layers.IndexOf(layer.Layer), j = i + by;
		if (i < 0 || j < 0 || j >= Surface.Layers.Count)
			return;
		(Surface.Layers[i], Surface.Layers[j]) = (Surface.Layers[j], Surface.Layers[i]);
		RebuildLayers();
		SelectedLayer = Layers.First(l => l.Layer == layer.Layer);
		Record("Move layer");
	}

	/// <summary>
	/// Opens a layer's image in the pixel editor; a layer without one gets a blank image of its own first
	/// (surfaces/{surface}_{layer}.png), so you can start drawing straight away.
	/// </summary>
	internal async Task DrawAsync(SurfaceLayerViewModel layer)
	{
		if (layer.Layer.Image == null)
		{
			int size = Math.Clamp(NewImageSize, 2, 256);
			if (layer.IsScatter)
				size = Math.Max(2, size / 2);
			var path = await Session.Workspace.UniquePathAsync(SurfaceFile.Folder, $"{Project.MakeId(Surface.Name, [])}_{Project.MakeId(layer.Name, [])}", ".png");
			var img = new Image32(size, size);
			await Session.Workspace.WriteAsync(path, Png.Encode(img));
			Session.Assets.SetLive(path, img);
			layer.Image = path;
		}
		if (await Main.OpenImageAsync(layer.Layer.Image!) is { } tab)
			Main.Status = $"Drawing {layer.Name} of {Surface.Name}. What you draw shows in the surface and on maps right away; Animation › Make animated gives it frames.";
	}

	// ------------------------------------------------------------------ preview

	[ObservableProperty] private int _previewRevision;
	public ObservableCollection<BackdropChoice> Backdrops { get; } = new();
	[ObservableProperty] private BackdropChoice? _backdrop;
	/// <summary>The preview's edge shape (each terrain using the surface has its own).</summary>
	[ObservableProperty] private EdgeShape _previewShape = EdgeShape.Organic;
	[ObservableProperty] private TerrainSet _previewSet = new();
	public byte PreviewTerrain => (byte)(Backdrop?.Terrain != null ? 2 : 1);
	public byte PreviewBackground => (byte)(Backdrop?.Terrain != null ? 1 : 0);
	public bool IsOrganic => PreviewShape == EdgeShape.Organic;
	public bool IsSmooth => PreviewShape == EdgeShape.Smooth;
	public bool IsBlocky => PreviewShape == EdgeShape.Blocky;

	[RelayCommand]
	void SetPreviewShape(string shape)
	{
		if (Enum.TryParse<EdgeShape>(shape, out var s))
			PreviewShape = s;
	}

	partial void OnPreviewShapeChanged(EdgeShape value)
	{
		foreach (var n in new[] { nameof(IsOrganic), nameof(IsSmooth), nameof(IsBlocky) })
			OnPropertyChanged(n);
		RebuildPreview();
	}

	void RebuildBackdrops()
	{
		var keep = Backdrop?.Name;
		Backdrops.Clear();
		Backdrops.Add(new BackdropChoice(null, "Nothing"));
		foreach (var set in Session.Project.TerrainSets)
			foreach (var t in set.Terrains.Where(t => t.Surface != Surface.Id))
				Backdrops.Add(new BackdropChoice(t, $"{set.Name} › {t.Name}"));
		Backdrop = Backdrops.FirstOrDefault(b => b.Name == keep)
		           ?? Backdrops.FirstOrDefault(b => b.Terrain is { Style: TerrainStyle.Texture, SurfaceLook: null }) ?? Backdrops[0];
	}

	partial void OnBackdropChanged(BackdropChoice? value) => RebuildPreview();

	void RebuildPreview()
	{
		var set = new TerrainSet { Id = "preview", Name = "Preview" };
		if (Backdrop?.Terrain is { } backdrop)
			set.Terrains.Add(backdrop);
		set.Terrains.Add(new TerrainDef { Name = Surface.Name, Surface = Surface.Id, SurfaceLook = Surface, Edge = TerrainEdge.Default with { Shape = PreviewShape } });
		PreviewSet = set;
		OnPropertyChanged(nameof(PreviewTerrain));
		OnPropertyChanged(nameof(PreviewBackground));
		PreviewRevision++;
	}
}
