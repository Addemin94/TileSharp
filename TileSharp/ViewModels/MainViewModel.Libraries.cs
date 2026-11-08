using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Editing;
using TileSharp.Core.Imaging;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Image libraries: sprites and tiles alike, still or animated (each image's sidecar).</summary>
public partial class MainViewModel
{
	/// <summary>Where extracted animated tiles go.</summary>
	public const string AnimatedTilesFolder = "tiles/animated";

	[RelayCommand]
	async Task ExtractAnimatedTiles(ProjectItem? item)
	{
		if (item is TilesetEntry t)
			await ExtractAnimatedTilesAsync(t.Tileset);
	}

	/// <summary>
	/// Moves a grid tileset's animated tiles into images of their own (frames side by side, timing in a sidecar) in
	/// the "Animated tiles" image library. Maps using them can switch to the new tiles (undoable in open maps),
	/// and the tileset's animations go. Collision shapes come along.
	/// </summary>
	public async Task<int> ExtractAnimatedTilesAsync(Tileset set, bool? switchMaps = null)
	{
		if (Session is not { } s || set.IsCollection)
			return 0;
		if (set.Animations.Count == 0)
		{
			Status = $"{set.Name} has no animated tiles. Animate a tile in the pixel editor first.";
			return 0;
		}
		if (switchMaps == null)
		{
			var answer = await Ask("Extract animated tiles",
				$"Make each of the {set.Animations.Count} animated tiles of {set.Name} an image of its own (frames side by side, timing in its .anim.json) in the image library \"Animated tiles\" ({AnimatedTilesFolder})? "
				+ "Maps that use them switch to the new tiles, and the tileset's animations are removed.",
				"Extract and switch maps", "Extract, leave maps as they are");
			if (answer < 0)
				return 0;
			switchMaps = answer == 0;
		}
		await s.Assets.EnsureAsync([set.Image]);
		if (s.Assets.Image(set.Image) is not { } image)
		{
			Status = $"Can't read {set.Image}.";
			return 0;
		}
		var library = s.Project.SpriteLibraries.FirstOrDefault(l => l.Folder.Trim('/') == AnimatedTilesFolder);
		if (library == null)
		{
			library = new SpriteLibrary { Id = Project.MakeId("animated_tiles", s.Project.SpriteLibraries.Select(l => l.Id)), Name = "Animated tiles", Folder = AnimatedTilesFolder };
			s.Project.SpriteLibraries.Add(library);
		}
		var ids = new Dictionary<int, int>();
		foreach (var (baseId, animation) in set.Animations.OrderBy(kv => kv.Key))
		{
			var path = await s.Workspace.UniquePathAsync(AnimatedTilesFolder, $"{Project.MakeId(set.Name, [])}_{baseId}", ".png");
			var (strip, sheet) = AnimatedTiles.Strip(set, image, animation, path);
			await s.Workspace.WriteAsync(path, Png.Encode(strip));
			s.Assets.SetLive(path, strip);
			s.Project.SpriteSheets.RemoveAll(x => x.Path == path);
			s.Project.SpriteSheets.Add(sheet);
			// it blocks like the tile did
			if (set.CollisionOf(baseId) is { Kind: not CollisionKind.None } collision)
				s.Project.SpriteCollisions[path] = collision;
			ids[baseId] = library.TileId(path, add: true);
		}
		int maps = 0;
		if (switchMaps == true)
		{
			var libraryTileset = Tileset.LibraryPrefix + library.Id;
			foreach (var (path, doc, tab) in await AllMapsAsync())
			{
				var command = new RetargetTilesCommand(doc, set.Id, libraryTileset, ids);
				if (tab != null)
				{
					tab.Execute(command);
					if (command.Changed == 0)
						tab.Undo.Undo(); // nothing to switch here: keep the map's history clean
				}
				else
				{
					command.Do();
					if (command.Changed > 0)
						await s.Workspace.WriteAsync(path, MapFile.Write(doc));
				}
				if (command.Changed > 0)
					maps++;
			}
			set.Animations.Clear();
		}
		s.MarkChanged();
		await SaveProjectAsync();
		s.ForgetSpriteLists();
		await AfterFilesChangedAsync();
		Status = $"Extracted {ids.Count} animated tile{(ids.Count == 1 ? "" : "s")} from {set.Name} into {AnimatedTilesFolder}"
		         + (switchMaps == true ? $"; {maps} map{(maps == 1 ? "" : "s")} switched to them." : ".");
		return ids.Count;
	}

	/// <summary>Makes a terrain from the palette's tiles, image library tile or sprite.</summary>
	[RelayCommand]
	void MakeTerrain(string? imagePath)
	{
		if (Session == null)
			return;
		TerrainSource? source = imagePath != null ? new TerrainSource.Image(imagePath)
			: Palette.IsTiles && Palette.IsCollection && Palette.SelectedLibraryTile is { } tile ? new TerrainSource.Image(tile.Path)
			: Palette.IsTiles && Palette.SelectedTileset is { IsCollection: false } set
				? new TerrainSource.Tiles(set, Palette.TileSelection.X, Palette.TileSelection.Y, Math.Max(1, Palette.TileSelection.Width), Math.Max(1, Palette.TileSelection.Height))
			: Palette.IsObjects && Palette.SelectedSprite is { } sprite ? new TerrainSource.Image(sprite.Path)
			: null;
		if (source == null)
		{
			Status = "Select tiles, an image library tile or a sprite in the palette first.";
			return;
		}
		if (Session.Project.TerrainSets.Count == 0)
		{
			Status = "Make a terrain set first (Project window › Terrain sets).";
			return;
		}
		ShowDialog(new MakeTerrainDialogViewModel(this, source));
	}
}
