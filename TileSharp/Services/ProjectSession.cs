using TileSharp.Core.Model;

namespace TileSharp.Services;

/// <summary>
/// An open project folder: the workspace, its tilesharp.project (created in memory when the
/// folder has none yet), the images it uses and the list of map documents.
/// </summary>
public sealed class ProjectSession
{
	public Workspace Workspace { get; }
	public Project Project { get; }
	public AssetStore Assets { get; }
	/// <summary>Project-relative paths of the map documents, sorted.</summary>
	public List<string> Maps { get; } = new();
	/// <summary>Unsaved changes to the project file or to any terrain set.</summary>
	public bool IsDirty => _dirty || _dirtySets.Count > 0 || _dirtySurfaces.Count > 0;
	/// <summary>False until the project file exists on disk.</summary>
	public bool HasProjectFile { get; private set; }

	readonly Dictionary<string, List<string>> _sprites = new();
	bool _dirty;
	/// <summary>Terrain sets whose files are out of date.</summary>
	readonly HashSet<TerrainSet> _dirtySets = new();
	/// <summary>Files of removed terrain sets, deleted with the next save.</summary>
	readonly HashSet<string> _removedSetFiles = new();

	/// <summary>Terrain sets, tilesets or other shared settings changed: views should re-render.</summary>
	public event Action? ProjectChanged;
	/// <summary>Collision shapes changed (nothing to re-render, but the collision overlay is out of date).</summary>
	public event Action? CollisionChanged;

	ProjectSession(Workspace ws, Project project, bool hasFile)
	{
		Workspace = ws;
		Project = project;
		HasProjectFile = hasFile;
		Assets = new AssetStore(ws) { Animations = project.SpriteSheet };
	}

	public string Name => Project.Name;

	public static async Task<ProjectSession> OpenAsync(Workspace ws)
	{
		var bytes = await ws.ReadAsync(Project.FileName);
		var project = bytes != null ? ProjectFile.Read(bytes) : Project.CreateDefault(ws.Name);
		var session = new ProjectSession(ws, project, bytes != null);
		await session.LoadTerrainSetsAsync();
		await session.LoadSurfacesAsync();
		await session.LoadAnimationsAsync();
		await session.RefreshMapsAsync();
		return session;
	}

	/// <summary>
	/// Adds every terrain set file in the project folder. Sets still kept in the project file (from before sets
	/// had their own files) move out to files with the next save.
	/// </summary>
	async Task LoadTerrainSetsAsync()
	{
		foreach (var set in Project.TerrainSets)
			_dirtySets.Add(set);
		_dirty |= Project.TerrainSets.Count > 0;
		foreach (var path in await Workspace.FindFilesAsync(TerrainSetFile.Extension))
		{
			if (await Workspace.ReadAsync(path) is not { } bytes)
				continue;
			TerrainSet set;
			try
			{
				set = TerrainSetFile.Read(bytes, path);
			}
			catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
			{
				LoadErrors.Add($"{path}: {ex.Message}");
				continue;
			}
			if (Project.TerrainSet(set.Id) != null)
			{
				// a copied file: it gets an id of its own (maps keep using the original)
				set.Id = Project.MakeId(set.Id, Project.TerrainSets.Select(s => s.Id));
				_dirtySets.Add(set);
			}
			Project.TerrainSets.Add(set);
		}
	}

	// ------------------------------------------------------------------ surfaces

	readonly HashSet<Surface> _dirtySurfaces = new();
	readonly HashSet<string> _removedSurfaceFiles = new();

	/// <summary>Reads every surface file, then connects terrains to their surfaces.</summary>
	async Task LoadSurfacesAsync()
	{
		foreach (var path in await Workspace.FindFilesAsync(SurfaceFile.Extension))
		{
			if (await Workspace.ReadAsync(path) is not { } bytes)
				continue;
			try
			{
				var surface = SurfaceFile.Read(bytes, path);
				if (Project.Surface(surface.Id) != null)
				{
					surface.Id = Project.MakeId(surface.Id, Project.Surfaces.Select(x => x.Id));
					_dirtySurfaces.Add(surface);
				}
				Project.Surfaces.Add(surface);
			}
			catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
			{
				LoadErrors.Add($"{path}: {ex.Message}");
			}
		}
		Project.ApplySurfaces();
	}

	public bool IsSurfaceDirty(Surface surface) => _dirtySurfaces.Contains(surface);

	/// <summary>A surface changed: views re-render; saved with the next save.</summary>
	public void MarkSurfaceChanged(Surface surface)
	{
		_dirtySurfaces.Add(surface);
		Project.ApplySurfaces();
		ProjectChanged?.Invoke();
	}

	/// <summary>A surface is back to what its file holds.</summary>
	public void ForgetSurfaceChange(Surface surface)
	{
		_dirtySurfaces.Remove(surface);
		ProjectChanged?.Invoke();
	}

	/// <summary>A surface's file was written.</summary>
	public event Action<Surface>? SurfaceSaved;

	public void AddSurface(Surface surface)
	{
		Project.Surfaces.Add(surface);
		MarkSurfaceChanged(surface);
	}

	/// <summary>Removes a surface; terrains using it go back to their own look. Its file goes with the next save.</summary>
	public void RemoveSurface(Surface surface)
	{
		foreach (var (set, terrain) in Project.UsesOf(surface).ToList())
		{
			terrain.Surface = null;
			_dirtySets.Add(set);
		}
		Project.Surfaces.Remove(surface);
		Project.ApplySurfaces();
		_dirtySurfaces.Remove(surface);
		if (surface.Path != null)
			_removedSurfaceFiles.Add(surface.Path);
		_dirty = true;
		ProjectChanged?.Invoke();
	}

	/// <summary>Renames a surface and its file (the id, which terrains use, stays).</summary>
	public async Task RenameSurfaceAsync(Surface surface, string name)
	{
		surface.Name = name;
		if (surface.Path != null)
		{
			var to = SurfaceFile.DefaultPath(surface, Project.Surfaces.Where(x => x != surface).Select(x => x.Path).OfType<string>().Concat(_removedSurfaceFiles));
			if (!string.Equals(to, surface.Path, StringComparison.OrdinalIgnoreCase) && !await Workspace.ExistsAsync(to))
			{
				if (await Workspace.ExistsAsync(surface.Path))
					await Workspace.MoveAsync(surface.Path, to);
				surface.Path = to;
			}
		}
		MarkSurfaceChanged(surface);
	}

	public async Task SaveSurfaceAsync(Surface surface)
	{
		surface.Path ??= SurfaceFile.DefaultPath(surface, Project.Surfaces.Select(x => x.Path).OfType<string>());
		_removedSurfaceFiles.Remove(surface.Path);
		await Workspace.WriteAsync(surface.Path, SurfaceFile.Write(surface));
		_dirtySurfaces.Remove(surface);
		SurfaceSaved?.Invoke(surface);
	}

	/// <summary>Sidecar files as last read or written (by image path), to know which to write or delete on save.</summary>
	readonly Dictionary<string, byte[]> _sidecars = new();

	/// <summary>
	/// Reads every animation sidecar (<see cref="AnimationFile"/>). Animations still kept in the project file move
	/// to sidecars with the next save, and so do texture frames that terrain sets kept for a while.
	/// </summary>
	async Task LoadAnimationsAsync()
	{
		foreach (var path in await Workspace.FindFilesAsync(AnimationFile.Extension))
		{
			if (await Workspace.ReadAsync(path) is not { } bytes)
				continue;
			try
			{
				var sheet = AnimationFile.Read(bytes, AnimationFile.ImageFor(path));
				Project.SpriteSheets.RemoveAll(s => s.Path == sheet.Path); // the sidecar wins over an old project entry
				Project.SpriteSheets.Add(sheet);
				_sidecars[sheet.Path] = bytes;
			}
			catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
			{
				LoadErrors.Add($"{path}: {ex.Message}");
			}
		}
		_dirty |= Project.SpriteSheets.Any(s => !s.InOwnFile);
		foreach (var set in Project.TerrainSets)
			foreach (var def in set.Terrains.Where(d => d.LegacyFrames != null))
			{
				if (def.Texture != null && Project.SpriteSheet(def.Texture) == null)
				{
					var sheet = def.LegacyFrames!.Clone();
					sheet.Path = def.Texture;
					Project.SpriteSheets.Add(sheet);
				}
				def.LegacyFrames = null;
				_dirtySets.Add(set);
				_dirty = true;
			}
	}

	/// <summary>Writes the sidecars of new or changed animations and deletes those of animations that are gone.</summary>
	async Task SaveAnimationsAsync()
	{
		foreach (var sheet in Project.SpriteSheets)
		{
			var bytes = AnimationFile.Write(sheet);
			if (!_sidecars.TryGetValue(sheet.Path, out var old) || !old.AsSpan().SequenceEqual(bytes))
			{
				await Workspace.WriteAsync(AnimationFile.PathFor(sheet.Path), bytes);
				_sidecars[sheet.Path] = bytes;
			}
			sheet.InOwnFile = true;
		}
		foreach (var path in _sidecars.Keys.Where(p => Project.SpriteSheet(p) == null).ToList())
		{
			await Workspace.DeleteAsync(AnimationFile.PathFor(path));
			_sidecars.Remove(path);
		}
	}

	/// <summary>Files that couldn't be read when the project was opened.</summary>
	public List<string> LoadErrors { get; } = new();

	public async Task RefreshMapsAsync()
	{
		Maps.Clear();
		var folder = Project.MapsFolder.Trim('/');
		foreach (var name in await Workspace.ListAsync(folder, MapFile.Extension))
			Maps.Add(folder.Length > 0 ? $"{folder}/{name}" : name);
	}

	/// <summary>Records a change to the project settings (saved with the next save).</summary>
	public void MarkChanged()
	{
		_dirty = true;
		_sprites.Clear();
		ProjectChanged?.Invoke();
	}

	/// <summary>Records a change to collision shapes: saved with the project, shown in the overlay, nothing re-rendered.</summary>
	public void MarkCollisionChanged()
	{
		_dirty = true;
		CollisionChanged?.Invoke();
	}

	/// <summary>Records a change to a terrain set (saved to its file with the next save); views re-render.</summary>
	public void MarkSetChanged(TerrainSet set, bool rerender = true)
	{
		_dirtySets.Add(set);
		if (rerender)
			ProjectChanged?.Invoke();
	}

	public bool IsSetDirty(TerrainSet set) => _dirtySets.Contains(set);

	/// <summary>A terrain set is back to what its file holds (its editor undid everything, or threw it away).</summary>
	public void ForgetSetChange(TerrainSet set)
	{
		_dirtySets.Remove(set);
		ProjectChanged?.Invoke();
	}

	/// <summary>A terrain set's file was written.</summary>
	public event Action<TerrainSet>? SetSaved;

	/// <summary>Adds a new terrain set; its file is written with the next save.</summary>
	public void AddSet(TerrainSet set)
	{
		Project.TerrainSets.Add(set);
		MarkSetChanged(set);
	}

	/// <summary>Removes a terrain set; its file is deleted with the next save.</summary>
	public void RemoveSet(TerrainSet set)
	{
		Project.TerrainSets.Remove(set);
		_dirtySets.Remove(set);
		if (set.Path != null)
			_removedSetFiles.Add(set.Path);
		_dirty = true;
		ProjectChanged?.Invoke();
	}

	/// <summary>Renames a terrain set and its file (the id, which maps use, stays).</summary>
	public async Task RenameSetAsync(TerrainSet set, string name)
	{
		set.Name = name;
		if (set.Path != null)
		{
			var to = TerrainSetFile.DefaultPath(set, Project.TerrainSets.Where(s => s != set).Select(s => s.Path).OfType<string>()
				.Concat(_removedSetFiles));
			if (!string.Equals(to, set.Path, StringComparison.OrdinalIgnoreCase) && !await Workspace.ExistsAsync(to))
			{
				if (await Workspace.ExistsAsync(set.Path))
					await Workspace.MoveAsync(set.Path, to);
				set.Path = to;
			}
		}
		MarkSetChanged(set);
	}

	/// <summary>Writes one terrain set's file (giving it one when it has none).</summary>
	public async Task SaveSetAsync(TerrainSet set)
	{
		if (set.Path == null)
		{
			set.Path = TerrainSetFile.DefaultPath(set, Project.TerrainSets.Select(s => s.Path).OfType<string>());
			_dirty = true; // the project file stops carrying it
		}
		_removedSetFiles.Remove(set.Path);
		await Workspace.WriteAsync(set.Path, TerrainSetFile.Write(set));
		_dirtySets.Remove(set);
		SetSaved?.Invoke(set);
	}

	/// <summary>Saves the project file and every changed terrain set.</summary>
	public async Task SaveAsync()
	{
		foreach (var set in Project.TerrainSets.Where(s => s.Path == null || _dirtySets.Contains(s)).ToList())
			await SaveSetAsync(set);
		foreach (var path in _removedSetFiles.ToList())
		{
			if (Project.TerrainSets.All(s => s.Path != path))
				await Workspace.DeleteAsync(path);
			_removedSetFiles.Remove(path);
		}
		await SaveAnimationsAsync();
		foreach (var surface in Project.Surfaces.Where(x => x.Path == null || _dirtySurfaces.Contains(x)).ToList())
			await SaveSurfaceAsync(surface);
		foreach (var path in _removedSurfaceFiles.ToList())
		{
			if (Project.Surfaces.All(x => x.Path != path))
				await Workspace.DeleteAsync(path);
			_removedSurfaceFiles.Remove(path);
		}
		await Workspace.WriteAsync(Project.FileName, ProjectFile.Write(Project));
		_dirty = false;
		HasProjectFile = true;
	}

	/// <summary>Size of a sprite as placed on a map: one frame of a sprite sheet, else the whole image.</summary>
	public (int w, int h) SpriteSize(string path) => Project.SpriteSize(path, Assets.Size);

	/// <summary>What to show for a sprite in lists: its first frame for sheets.</summary>
	public Avalonia.Media.IImage? SpriteThumbnail(string path)
	{
		if (Assets.Bitmap(path) is not { } bmp)
			return null;
		if (Project.SpriteSheet(path) is not { } sheet)
			return bmp;
		var (x, y, w, h) = sheet.FrameRect(0, bmp.PixelSize.Width);
		return new Avalonia.Media.Imaging.CroppedBitmap(bmp, new Avalonia.PixelRect(x, y, Math.Min(w, bmp.PixelSize.Width), Math.Min(h, bmp.PixelSize.Height)));
	}

	/// <summary>Forgets the cached sprite lists (a sprite was added).</summary>
	public void ForgetSpriteLists() => _sprites.Clear();

	/// <summary>Sprite image paths of a library (cached until the project changes).</summary>
	public async Task<List<string>> SpritesAsync(SpriteLibrary library)
	{
		if (_sprites.TryGetValue(library.Id, out var list))
			return list;
		var folder = library.Folder.Trim('/');
		list = (await Workspace.ListAsync(folder, ".png")).Select(n => $"{folder}/{n}").ToList();
		_sprites[library.Id] = list;
		return list;
	}

	public async Task<MapDocument> ReadMapAsync(string path)
	{
		var bytes = await Workspace.ReadAsync(path) ?? throw new FileNotFoundException(path);
		var doc = MapFile.Read(bytes, Project, out bool projectChanged);
		if (projectChanged)
			MarkChanged(); // a version-1 map brought its terrains into the project
		// templates may have changed since the map was saved
		Core.Editing.ObjectTemplates.Sync(doc, Project);
		return doc;
	}

	/// <summary>A free map path for a new map name ("Forest" -> maps/forest.tsmap).</summary>
	public string NewMapPath(string name)
	{
		var id = Project.MakeId(name, Maps.Select(p => Path.GetFileNameWithoutExtension(p)));
		var folder = Project.MapsFolder.Trim('/');
		return folder.Length > 0 ? $"{folder}/{id}{MapFile.Extension}" : id + MapFile.Extension;
	}
}
