using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Files changed by other programs while the project is open: images redraw, maps reload.</summary>
public sealed partial class MainViewModel
{
	void OnChangedOutside(string path) => _ = ChangedOutsideAsync(path);

	async Task ChangedOutsideAsync(string path)
	{
		if (Session is not { } s)
			return;
		try
		{
			if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
			{
				// maps, palettes and tilesets using it redraw when it's read again
				s.Assets.Reload(path);
				Status = $"{path} changed on disk: reloaded.";
				return;
			}
			if (path.EndsWith(MapFile.Extension, StringComparison.OrdinalIgnoreCase))
			{
				await MapChangedOutsideAsync(path);
				return;
			}
			if (path.EndsWith(WorldFile.Extension, StringComparison.OrdinalIgnoreCase))
				await RefreshWorldListAsync();
		}
		catch (Exception ex)
		{
			Status = $"{path} changed on disk, but couldn't be read again: {ex.Message}";
		}
	}

	/// <summary>An open map without unsaved edits is opened again from its file; one with edits keeps them.</summary>
	async Task MapChangedOutsideAsync(string path)
	{
		if (Session is not { } s)
			return;
		if (Documents.OfType<MapTabViewModel>().FirstOrDefault(t => t.Path == path) is not { } tab)
		{
			RebuildMapList();
			return;
		}
		var bytes = await s.Workspace.ReadAsync(path);
		if (bytes == null || bytes.AsSpan().SequenceEqual(MapFile.Write(tab.Map)))
			return; // the same as open: nothing to do
		if (tab.IsDirty)
		{
			Status = $"{path} changed on disk, but it has unsaved edits here: saving will overwrite the other version.";
			return;
		}
		var active = ActiveDocument;
		int index = Documents.IndexOf(tab);
		await CloseTabCommand.ExecuteAsync(tab); // nothing unsaved: closes without asking
		await OpenMapAsync(path);
		if (Documents.OfType<MapTabViewModel>().FirstOrDefault(t => t.Path == path) is { } reopened)
		{
			// back in its place among the tabs, and the tab you were in stays in front
			Documents.Move(Documents.IndexOf(reopened), Math.Clamp(index, 0, Documents.Count - 1));
			ActiveDocument = active == tab ? reopened : active;
		}
		Status = $"{path} changed on disk: reloaded.";
	}
}
