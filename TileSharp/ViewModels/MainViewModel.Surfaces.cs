using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Model;

namespace TileSharp.ViewModels;

/// <summary>Surfaces: looks you build from your own drawn layers, each in its own file, edited in the surface editor.</summary>
public partial class MainViewModel
{
	public ObservableCollection<SurfaceEntry> SurfaceEntries { get; } = new();
	public SurfaceTabViewModel? ActiveSurface => ActiveDocument as SurfaceTabViewModel;
	public bool HasSurface => ActiveSurface != null;

	public Task RefreshSurfaceListAsync()
	{
		SurfaceEntries.Clear();
		if (Session is { } s)
			foreach (var surface in s.Project.Surfaces.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
				SurfaceEntries.Add(new SurfaceEntry(this, surface));
		if (ActiveDocument != null && ProjectItems.FirstOrDefault(i => i.Path == ActiveDocument.Path) is { } item)
			SelectProjectItem(item);
		return Task.CompletedTask;
	}

	public Task<SurfaceTabViewModel?> OpenSurfaceAsync(Surface surface)
	{
		if (Session is not { } s)
			return Task.FromResult<SurfaceTabViewModel?>(null);
		if (Documents.OfType<SurfaceTabViewModel>().FirstOrDefault(t => t.Surface == surface) is { } open)
		{
			ActiveDocument = open;
			return Task.FromResult<SurfaceTabViewModel?>(open);
		}
		var tab = new SurfaceTabViewModel(this, s, surface);
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = surface.Layers.Count == 0
			? $"{surface.Name}: add layers (+), then Draw each one in the pixel editor. Nothing here is made for you."
			: $"{surface.Name}: select a layer to change where and how it's drawn; Draw opens its image.";
		return Task.FromResult<SurfaceTabViewModel?>(tab);
	}

	[RelayCommand]
	async Task NewSurface() => await NewSurfaceAsync("New surface", null);

	/// <summary>
	/// A new, empty surface (or one whose first layer is <paramref name="image"/>, repeated), saved to surfaces/ and
	/// opened in the surface editor.
	/// </summary>
	public async Task<Surface?> NewSurfaceAsync(string name, string? image)
	{
		if (Session is not { } s)
			return null;
		var surface = new Surface { Id = Project.MakeId(name, s.Project.Surfaces.Select(x => x.Id)), Name = name };
		for (int i = 2; s.Project.Surfaces.Any(x => x != surface && x.Name == surface.Name); i++)
			surface.Name = $"{name} {i}";
		if (image != null)
			surface.Layers.Add(new SurfaceLayer { Name = "Body", Image = image, From = 0, To = SurfaceLayer.Far });
		s.AddSurface(surface);
		await s.SaveSurfaceAsync(surface);
		await RefreshSurfaceListAsync();
		await OpenSurfaceAsync(surface);
		return surface;
	}

	async Task DuplicateSurfaceAsync(Surface surface)
	{
		var s = Session!;
		var copy = surface.Clone();
		copy.Id = Project.MakeId(surface.Id + "_copy", s.Project.Surfaces.Select(x => x.Id));
		copy.Name = surface.Name + " copy";
		s.AddSurface(copy);
		await s.SaveSurfaceAsync(copy);
		await RefreshSurfaceListAsync();
		SelectByPath(copy.Path!);
		Status = $"Created {copy.Path} (its layers use the same images)";
	}

	async Task RenameSurfaceAsync(Surface surface, string name)
	{
		if (Documents.OfType<SurfaceTabViewModel>().FirstOrDefault(t => t.Surface == surface) is { } tab)
		{
			tab.Name = name;
			return;
		}
		var s = Session!;
		bool wasDirty = s.IsSurfaceDirty(surface);
		await s.RenameSurfaceAsync(surface, name);
		if (!wasDirty)
			await s.SaveSurfaceAsync(surface);
		await RefreshSurfaceListAsync();
	}

	/// <summary>Asks, then deletes a surface (its images stay). Terrains using it go back to their own look.</summary>
	public async Task<bool> DeleteSurfaceAsync(Surface surface)
	{
		if (Session is not { } s)
			return false;
		int uses = s.Project.UsesOf(surface).Count();
		if (await Ask("Delete surface", $"Delete {surface.Name}{(surface.Path != null ? $" ({surface.Path})" : "")}? Its images stay."
		                                + (uses > 0 ? $" {uses} terrain{(uses == 1 ? "" : "s")} use it; they go back to their own look." : "") + " This can't be undone.",
			    "Delete", null) != 0)
			return false;
		if (Documents.OfType<SurfaceTabViewModel>().FirstOrDefault(t => t.Surface == surface) is { } tab)
			CloseWithoutSaving(tab);
		s.RemoveSurface(surface);
		await SaveProjectAsync();
		await RefreshSurfaceListAsync();
		Status = $"Deleted surface {surface.Name}";
		return true;
	}
}
