using TileSharp.Core.Editing;
using TileSharp.Core.Model;
using TileSharp.Services;

namespace TileSharp.ViewModels;

/// <summary>
/// A terrain's (or material's) texture: choosing it, editing it in the pixel editor and animating it. The
/// animation is the image's own (its sidecar), so these changes go in the editor's undo as they are and are saved
/// with the project.
/// </summary>
public sealed class TextureActions(MainViewModel main, ProjectSession session, UndoStack undo, Action changed)
{
	public void Pick(TerrainEditViewModel t) => main.PickAsset("Choose a tileable texture", t.Texture, path => t.Texture = path);

	public async Task EditAsync(TerrainEditViewModel t)
	{
		if (t.Def.Texture is { } path)
			await main.OpenImageAsync(path);
	}

	public SpriteSheet? FramesOf(TerrainEditViewModel t) => t.Def.Texture is { } path ? session.Project.SpriteSheet(path) : null;

	/// <summary>Makes the texture an animation and opens it in the pixel editor to draw its frames.</summary>
	public async Task AnimateAsync(TerrainEditViewModel t)
	{
		if (t.Def.Texture is not { } path)
			return;
		await session.Assets.EnsureAsync([path]);
		if (session.Assets.Image(path) is not { } img)
		{
			main.Status = $"Can't read {path}.";
			return;
		}
		// a strip like 64 x 16 is probably 4 frames of 16 x 16; otherwise the image is the first frame
		int fw = img.Width > img.Height && img.Width % img.Height == 0 ? img.Height : img.Width;
		int fh = img.Height > img.Width && img.Height % img.Width == 0 ? img.Width : img.Height;
		int count = img.Width / fw * (img.Height / fh);
		var sheet = new SpriteSheet { Path = path, FrameWidth = fw, FrameHeight = fh, Durations = Enumerable.Repeat(150, count).ToList() };
		Edit($"{t.Name}: animate texture", () => session.Project.SpriteSheets.Add(sheet), () => session.Project.SpriteSheets.Remove(sheet));
		await EditAsync(t);
		main.Status = count > 1
			? $"{path} is {count} frames now. Draw them in the pixel editor's timeline; maps play them right away."
			: $"{path} is the first frame now: add frames in the pixel editor's timeline (+), and maps play them right away.";
	}

	public void SetDurations(TerrainEditViewModel t, int ms)
	{
		if (FramesOf(t) is not { } sheet)
			return;
		var old = sheet.Durations;
		var now = old.Select(_ => ms).ToList();
		Edit($"{t.Name}: frame time", () => sheet.Durations = now, () => sheet.Durations = old);
	}

	public void Stop(TerrainEditViewModel t)
	{
		if (FramesOf(t) is not { } sheet)
			return;
		Edit($"{t.Name}: still texture", () => session.Project.SpriteSheets.Remove(sheet), () => session.Project.SpriteSheets.Add(sheet));
	}

	void Edit(string name, Action apply, Action revert)
	{
		void Changed()
		{
			session.MarkChanged();
			changed();
		}
		undo.Execute(new ActionCommand(name, () =>
		{
			apply();
			Changed();
		}, () =>
		{
			revert();
			Changed();
		}));
	}
}
