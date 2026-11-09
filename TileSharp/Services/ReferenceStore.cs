using TileSharp.Core.Model;

namespace TileSharp.Services;

/// <summary>Reads and writes the pixel editor's reference pictures (<see cref="PixelReferenceFile"/>) in a project.</summary>
public static class ReferenceStore
{
	public static async Task<Dictionary<string, PixelReference>> LoadAsync(Workspace workspace)
	{
		try
		{
			return await workspace.ReadAsync(PixelReferenceFile.IndexPath) is { } bytes ? PixelReferenceFile.Read(bytes) : new();
		}
		catch (Exception)
		{
			return new(); // unreadable: start over rather than block the editor
		}
	}

	public static Task SaveAsync(Workspace workspace, Dictionary<string, PixelReference> references) =>
		workspace.WriteAsync(PixelReferenceFile.IndexPath, PixelReferenceFile.Write(references));

	/// <summary>An image was renamed or moved: its reference goes with it.</summary>
	public static async Task MoveAsync(Workspace workspace, string from, string to)
	{
		var references = await LoadAsync(workspace);
		if (!references.Remove(from, out var r))
			return;
		references[to] = r;
		await SaveAsync(workspace, references);
	}
}
