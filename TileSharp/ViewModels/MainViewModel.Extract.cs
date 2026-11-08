using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using TileSharp.Core.Imaging;

namespace TileSharp.ViewModels;

/// <summary>The Extract view side of the shell: opening sheets to cut sprites, animations, textures and tiles from.</summary>
public partial class MainViewModel
{
	public ExtractTabViewModel? ActiveExtract => ActiveDocument as ExtractTabViewModel;
	public bool HasExtract => ActiveExtract != null;
	/// <summary>The palette tool window shows the current map's palette, except in the pixel editor (its colours).</summary>
	public bool ShowMapPalette => !HasImage;
	public bool HasNonMapDocument => HasDocument && !HasTab;

	public GeneratorTabViewModel? ActiveGenerator => ActiveDocument as GeneratorTabViewModel;
	public bool HasGenerator => ActiveGenerator != null;

	/// <summary>Opens the Generate view (one per window).</summary>
	[RelayCommand]
	async Task OpenGenerator()
	{
		if (Session is not { } s)
			return;
		if (Documents.OfType<GeneratorTabViewModel>().FirstOrDefault() is { } open)
		{
			ActiveDocument = open;
			return;
		}
		var tab = new GeneratorTabViewModel(this, s);
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = "Generate a map: shape the terrain, then add rules (structures, roads, sprites, detail tiles). They run top to bottom.";
		await tab.InitAsync();
	}

	/// <summary>The Generate view wrote a map: list it, save the project (the rules are kept in it) and open the map.</summary>
	internal async Task OnMapGeneratedAsync(string path)
	{
		await SaveProjectAsync();
		await RefreshMapsAsync();
		await OpenMapAsync(path);
		FitRequested?.Invoke();
	}

	/// <summary>Opens a project image in the Extract view.</summary>
	public async Task<ExtractTabViewModel?> OpenExtractAsync(string path)
	{
		if (Session is not { } s)
			return null;
		if (Documents.OfType<ExtractTabViewModel>().FirstOrDefault(t => t.Path == path && !t.IsExternal) is { } open)
		{
			ActiveDocument = open;
			return open;
		}
		try
		{
			var bytes = await s.Workspace.ReadAsync(path) ?? throw new FileNotFoundException("file not found");
			return OpenExtract(path, DecodeImage(bytes), external: false);
		}
		catch (Exception ex)
		{
			Status = $"Could not open {path}: {ex.Message}";
			return null;
		}
	}

	/// <summary>Opens an image that isn't part of the project (it isn't copied in; only what you extract is).</summary>
	public ExtractTabViewModel? OpenExtract(string name, Image32 image, bool external)
	{
		if (Session is not { } s)
			return null;
		var tab = new ExtractTabViewModel(this, s, name, image, external);
		tab.Changed += () => Redraw?.Invoke();
		Documents.Add(tab);
		ActiveDocument = tab;
		Status = $"Extract from {name}: select cells or Detect sprites, pick what to make on the right, then Extract.";
		return tab;
	}

	[RelayCommand]
	async Task ExtractItem(ProjectItem? item)
	{
		if (item is { IsImage: true })
			await OpenExtractAsync(item.Path);
	}

	/// <summary>Picks a project image to extract from.</summary>
	[RelayCommand]
	async Task ExtractFromProject()
	{
		if (await PickAssetAsync("Extract from which image?") is { } path)
			await OpenExtractAsync(path);
	}

	/// <summary>Picks any image on disk (a downloaded sheet...) to extract from.</summary>
	[RelayCommand]
	async Task ExtractFromFile()
	{
		if (Session == null || StorageProvider?.Invoke() is not { } sp)
			return;
		var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Extract from an image",
			AllowMultiple = false,
			FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.gif", "*.bmp", "*.jpg", "*.jpeg", "*.webp"] }],
		});
		if (files.Count == 0)
			return;
		try
		{
			await using var stream = await files[0].OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			OpenExtract(files[0].Name, DecodeImage(ms.ToArray()), external: true);
		}
		catch (Exception ex)
		{
			Status = $"Could not open {files[0].Name}: {ex.Message}";
		}
	}

	/// <summary>PNGs go through the editor's own decoder; other formats (GIF, JPEG, BMP, WebP) through Skia.</summary>
	public static Image32 DecodeImage(byte[] bytes)
	{
		if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P')
			return Png.Decode(bytes);
		using var bmp = new Bitmap(new MemoryStream(bytes));
		var size = bmp.PixelSize;
		using var wb = new WriteableBitmap(size, bmp.Dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul);
		using var fb = wb.Lock();
		bmp.CopyPixels(fb, AlphaFormat.Unpremul);
		var pixels = new byte[size.Width * size.Height * 4];
		for (int y = 0; y < size.Height; y++)
			Marshal.Copy(fb.Address + y * fb.RowBytes, pixels, y * size.Width * 4, size.Width * 4);
		return new Image32(size.Width, size.Height, pixels);
	}

	/// <summary>The Extract view wrote files (and maybe changed the project): refresh what shows them.</summary>
	internal async Task OnExtractedAsync(IReadOnlyList<string> paths, bool projectChanged)
	{
		if (Session is not { } s)
			return;
		s.ForgetSpriteLists();
		await s.Assets.EnsureAsync(paths);
		if (projectChanged)
		{
			s.MarkChanged();
			await SaveProjectAsync();
		}
		await RefreshImageTreeAsync();
		Palette.Rebuild();
	}
}
